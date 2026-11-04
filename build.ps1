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

# 旧实例会占用 exe，导致生成失败。
Get-Process ThemeSwitcher -ErrorAction SilentlyContinue |
    Stop-Process -Force -ErrorAction SilentlyContinue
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
& $dotnet build $proj --configuration Release --nologo -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) {
    Write-Host '编译失败' -ForegroundColor Red
    exit $LASTEXITCODE
}

if ($Verify) {
    Write-Host ''
    Write-Host '===== 逻辑自检 =====' -ForegroundColor Cyan
    & $dotnet $dll --self-test
    if ($LASTEXITCODE -ne 0) {
        Write-Host '逻辑自检未通过' -ForegroundColor Red
        exit $LASTEXITCODE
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
        Select-Object Name, @{ n = 'KB'; e = { [math]::Round($_.Length / 1KB, 1) } } |
        Sort-Object KB -Descending |
        Format-Table -AutoSize |
        Out-String -Width 80 |
        Write-Host
}

Write-Host ''
Write-Host '完成。' -ForegroundColor Green
