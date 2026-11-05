# ThemeSwitcher 构建脚本
#
# 用途：
#   - 有 .NET SDK 的环境：直接用系统的 dotnet。
#   - 没有 SDK 的环境：退回项目内的 .tools/dotnet（若存在）。
#
# 用法：
#   pwsh -File build.ps1                # 编译
#   pwsh -File build.ps1 -Verify        # 编译 + 逻辑自检 + 渲染深浅两版面板
#   pwsh -File build.ps1 -Publish       # 编译 + 发布到 release/

param(
    [switch]$Verify,
    [switch]$Publish
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

# ---------- 选择 SDK ----------
$systemDotnet = Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -First 1
$localDotnet = Join-Path $root '.tools\dotnet\dotnet.exe'

$dotnet = $null
$hasSdk = $false

if ($systemDotnet) {
    $sdks = & $systemDotnet.Source --list-sdks 2>$null
    if ($LASTEXITCODE -eq 0 -and $sdks) {
        $dotnet = $systemDotnet.Source
        $hasSdk = $true
        Write-Host "使用系统 SDK: $dotnet" -ForegroundColor Cyan
    }
}

if (-not $hasSdk -and (Test-Path $localDotnet)) {
    $dotnet = $localDotnet
    $hasSdk = $true
    Write-Host "使用项目内 SDK: $dotnet" -ForegroundColor Cyan

    # 项目内 SDK 需要把缓存与用户目录隔离，避免污染系统环境。
    $env:DOTNET_CLI_HOME = Join-Path $root '.dotnet-home'
    $env:NUGET_PACKAGES = Join-Path $root '.nuget\packages'
    $env:NUGET_HTTP_CACHE_PATH = Join-Path $root '.nuget\http-cache'
    $env:NUGET_PLUGINS_CACHE_PATH = Join-Path $root '.nuget\plugins-cache'
    $env:USERPROFILE = Join-Path $root '.dotnet-home'
    $env:TEMP = Join-Path $root '.tmp'
    $env:TMP = $env:TEMP
}

if (-not $hasSdk) {
    Write-Host ''
    Write-Host '找不到 .NET SDK。' -ForegroundColor Red
    Write-Host '请安装 .NET 8 SDK 或更高版本：https://dotnet.microsoft.com/download'
    exit 1
}

$env:DOTNET_NOLOGO = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

$proj = Join-Path $root 'src\RecoveredNew\ThemeSwitcher.csproj'
$dll = Join-Path $root 'src\RecoveredNew\bin\Release\net8.0-windows\ThemeSwitcher.dll'

# 旧实例会占用输出 exe，导致生成失败。
#
# 安全边界：只结束**从本项目 bin 目录启动**的进程。
# 以前这里按进程名无差别 Stop-Process，会连用户正在用的正式安装版一起杀掉——
# 那不是我们的进程，我们没有权利终止它。
$binRoot = [System.IO.Path]::GetFullPath((Join-Path $root 'src\RecoveredNew\bin'))
Get-Process ThemeSwitcher -ErrorAction SilentlyContinue | ForEach-Object {
    $exePath = $null
    try { $exePath = $_.Path } catch { $exePath = $null }
    if (-not [string]::IsNullOrEmpty($exePath)) {
        $full = [System.IO.Path]::GetFullPath($exePath)
        if ($full.StartsWith($binRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
            Write-Host "结束本项目编译产物实例: $full" -ForegroundColor DarkYellow
            Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue
        } else {
            Write-Host "跳过非本项目的 ThemeSwitcher 进程（路径不匹配）: $full" -ForegroundColor DarkGray
        }
    }
}
Start-Sleep -Milliseconds 500

# 结束驻留的编译服务器。
#
# 踩过的坑：MSBuild 会启动常驻的 VBCSCompiler 复用编译进程。它一旦
# 抱着 obj 里的 ThemeSwitcher.dll 不放，下一次编译就会报
#   CS2012: 无法打开 ...obj\...\ThemeSwitcher.dll 进行写入 -- Access is denied
# 而且这个错误是间歇性的（取决于服务器是否还活着），非常难查。
# 编译前直接关掉服务器，代价只有几百毫秒。
Get-Process -Name VBCSCompiler -ErrorAction SilentlyContinue |
    Stop-Process -Force -ErrorAction SilentlyContinue

Write-Host ''
Write-Host '===== 编译 =====' -ForegroundColor Cyan

# 编译前先删掉产物 dll。
#
# 踩过的坑：MSBuild 的增量编译按「源码时间戳 vs 产物时间戳」判断。
# 如果用 git checkout / 还原备份等方式拿回一个**时间戳更旧**的源文件
# （内容已经改了，但 mtime 比 dll 早），MSBuild 会判定「不需要重编」，
# 于是门禁跑的是**旧 dll**——测试全绿，但你测的根本不是刚改的代码。
Remove-Item -LiteralPath $dll -Force -ErrorAction SilentlyContinue

# 必须用 Rebuild（全量），不能只删 bin 里的 dll。
#
# 又一个坑：MSBuild 判断「是否重新编译」看的是 **obj 中间产物**，
# 不是 bin 里的最终 dll。只删 bin\...\ThemeSwitcher.dll 时，它会把 obj 里
# 现成的 dll 直接复制过去，**不重新编译** —— 于是编译器一条 warning 都不输出，
# 门禁显示「0 个警告」，看起来比基线还干净。这是典型的「用错误的方式得到好结果」。
# 用 -t:Rebuild 才能真正重编并暴露全部警告。
$buildLog = & $dotnet build $proj --configuration Release --nologo `
    -t:Rebuild -p:UseSharedCompilation=false 2>&1
$buildExit = $LASTEXITCODE
$buildLog | Write-Output

if ($buildExit -ne 0) {
    Write-Host '编译失败' -ForegroundColor Red
    exit $buildExit
}

# 统计警告数并与基线比对。
#
# 方案要求「不引入未解释的新 warning」——那就必须有数字，不能靠人看输出。
# 新警告说明有人引入了可空/互操作问题，必须当轮解释或修复。
#
# 注意：MSBuild 会把每条警告重复输出两次（一次在编译过程中、一次在汇总里），
# 直接计数会翻倍。这里按「文件:行号: 代码」去重后再统计。
# 不用 Summary 行的「N 个警告」，因为那个数字不受 -t:Rebuild 影响时也要可信。
$warningCount = ($buildLog |
    Select-String -Pattern '([^\\/:]+\.cs)\((\d+),(\d+)\): warning ([A-Z]+\d+)' -AllMatches |
    ForEach-Object { $_.Matches } |
    ForEach-Object { "{0}:{1}:{2}" -f $_.Groups[1].Value, $_.Groups[2].Value, $_.Groups[4].Value } |
    Sort-Object -Unique).Count
$WarningBaseline = 9

Write-Host ''
Write-Host ("警告数: {0}（基线 {1}）" -f $warningCount, $WarningBaseline) -ForegroundColor Cyan
if ($warningCount -gt $WarningBaseline) {
    Write-Host ("新增了 {0} 个警告，必须解释或修复后重新提交。" -f ($warningCount - $WarningBaseline)) -ForegroundColor Red
    $buildLog | Select-String -Pattern ': warning [A-Z]+\d+' | Select-Object -Unique | Write-Host
    exit 1
}

# 确认产物确实是这一次生成的。缺失或过旧都说明编译没真正发生。
if (-not (Test-Path -LiteralPath $dll)) {
    Write-Host "编译声称成功，但没有产出 $dll" -ForegroundColor Red
    exit 1
}
$dllAge = (Get-Date) - (Get-Item -LiteralPath $dll).LastWriteTime
if ($dllAge.TotalMinutes -gt 10) {
    Write-Host ("产物时间戳异常（{0:N1} 分钟前），可能没有重新编译" -f $dllAge.TotalMinutes) -ForegroundColor Red
    exit 1
}

if ($Verify) {
    Write-Host ''
    Write-Host '===== 逻辑自检 =====' -ForegroundColor Cyan
    & $dotnet $dll --self-test
    if ($LASTEXITCODE -ne 0) {
        Write-Host '逻辑自检未通过' -ForegroundColor Red
        exit $LASTEXITCODE
    }

    # ---------- 深浅面板离屏渲染 ----------
    #
    # 门禁必须证明“本次确实生成了非空的深浅两张图”，而不是只看进程退出码。
    # 渲染入口自己也会校验产物；这里再独立核对一次文件大小和 PNG 头，
    # 避免渲染逻辑被改坏后门禁跟着一起失效。
    Write-Host ''
    Write-Host '===== 面板渲染 =====' -ForegroundColor Cyan

    $shotDir = Join-Path $root '.tmp\verify-shots'
    New-Item -ItemType Directory -Path $shotDir -Force | Out-Null

    foreach ($variant in @(
        @{ Name = 'light'; Flag = '--light' },
        @{ Name = 'dark';  Flag = '--dark'  }
    )) {
        $out = Join-Path $shotDir ("panel-{0}.png" -f $variant.Name)
        Remove-Item -LiteralPath $out -Force -ErrorAction SilentlyContinue

        & $dotnet $dll --render-panel $out $variant.Flag
        if ($LASTEXITCODE -ne 0) {
            Write-Host ("{0} 面板渲染失败（退出码 {1}）" -f $variant.Name, $LASTEXITCODE) -ForegroundColor Red
            exit $LASTEXITCODE
        }
        if (-not (Test-Path -LiteralPath $out)) {
            Write-Host ("{0} 面板渲染未产出文件" -f $variant.Name) -ForegroundColor Red
            exit 1
        }

        $length = (Get-Item -LiteralPath $out).Length
        if ($length -le 8) {
            Write-Host ("{0} 面板渲染产物为空（{1} 字节）" -f $variant.Name, $length) -ForegroundColor Red
            exit 1
        }

        $head = [System.IO.File]::ReadAllBytes($out)[0..7]
        $expect = [byte[]](0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A)
        for ($i = 0; $i -lt 8; $i++) {
            if ($head[$i] -ne $expect[$i]) {
                Write-Host ("{0} 面板产物不是有效 PNG" -f $variant.Name) -ForegroundColor Red
                exit 1
            }
        }

        Write-Host ("{0} 面板 OK：{1}（{2:N1} KB）" -f $variant.Name, $out, ($length / 1KB)) -ForegroundColor Green
    }
}

if ($Publish) {
    Write-Host ''
    Write-Host '===== 发布 =====' -ForegroundColor Cyan
    $out = Join-Path $root 'release'

    & $dotnet publish $proj --configuration Release -r win-x64 `
        --self-contained false -o $out --nologo -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) {
        Write-Host '发布失败' -ForegroundColor Red
        exit $LASTEXITCODE
    }

    Write-Host ''
    Write-Host "已输出到 $out" -ForegroundColor Green
    Get-ChildItem $out -File |
        Where-Object { $_.Name -ne 'SHA256SUMS.txt' } |
        Select-Object Name, @{ n = 'KB'; e = { [math]::Round($_.Length / 1KB, 1) } } |
        Sort-Object KB -Descending |
        Format-Table -AutoSize |
        Out-String -Width 80 |
        Write-Host

    # 发布完必须校验：文件齐全、写出 SHA256 清单、能启动并退出。
    # 只看「publish 退出码是 0」不足以证明产物可交付。
    Write-Host ''
    Write-Host '===== 发布校验 =====' -ForegroundColor Cyan
    $verifyRelease = Join-Path $root 'tests\verify_release.ps1'
    if (-not (Test-Path -LiteralPath $verifyRelease)) {
        Write-Host "未找到发布校验脚本: $verifyRelease" -ForegroundColor Red
        exit 1
    }
    & pwsh -NoProfile -File $verifyRelease -ReleaseDir $out
    if ($LASTEXITCODE -ne 0) {
        Write-Host '发布校验未通过' -ForegroundColor Red
        exit $LASTEXITCODE
    }
}

Write-Host ''
Write-Host '完成。' -ForegroundColor Green
