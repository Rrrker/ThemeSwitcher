# 发布产物校验：生成清单与 SHA256，并做启动 smoke test。
#
# 为什么单独一步：`-Publish` 只负责把文件拷到 release/。
# 「这份产物是不是可交付的」还需要另外证明：
#   1. 必备文件齐全、没有缺失；
#   2. 记录 SHA256 与文件清单，供事后核对「用户装的是不是这一份」；
#   3. 真的能启动并正常退出（smoke test），而不是只看文件大小。
#
# 用法：pwsh -NoProfile -File tests/verify_release.ps1 [-ReleaseDir <路径>]

param(
    [string]$ReleaseDir = ''
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($ReleaseDir)) {
    $ReleaseDir = Join-Path $root 'release'
}
$ReleaseDir = [System.IO.Path]::GetFullPath($ReleaseDir)

if (-not (Test-Path -LiteralPath $ReleaseDir)) {
    Write-Host "未找到发布目录: $ReleaseDir" -ForegroundColor Red
    exit 1
}

$exe = Join-Path $ReleaseDir 'ThemeSwitcher.exe'
if (-not (Test-Path -LiteralPath $exe)) {
    Write-Host "未找到 exe: $exe" -ForegroundColor Red
    exit 1
}

# ---------- 1. 必备文件 ----------
$required = @(
    'ThemeSwitcher.exe',
    'ThemeSwitcher.dll',
    'ThemeSwitcher.runtimeconfig.json',
    'ThemeSwitcher.deps.json'
)

Write-Host ''
Write-Host '===== 必备文件 =====' -ForegroundColor Cyan
$missing = @()
foreach ($name in $required) {
    $p = Join-Path $ReleaseDir $name
    if (Test-Path -LiteralPath $p) {
        $size = (Get-Item -LiteralPath $p).Length
        if ($size -le 0) {
            Write-Host ("  空文件: {0}" -f $name) -ForegroundColor Red
            $missing += $name
        } else {
            Write-Host ("  OK  {0,-34} {1,8:N1} KB" -f $name, ($size / 1KB)) -ForegroundColor Green
        }
    } else {
        Write-Host ("  缺失: {0}" -f $name) -ForegroundColor Red
        $missing += $name
    }
}
if ($missing.Count -gt 0) {
    Write-Host '发布产物不完整' -ForegroundColor Red
    exit 1
}

# ---------- 2. 文件清单 + SHA256 ----------
Write-Host ''
Write-Host '===== SHA256 与清单 =====' -ForegroundColor Cyan

$manifestPath = Join-Path $ReleaseDir 'SHA256SUMS.txt'
$lines = New-Object System.Collections.Generic.List[string]
$files = Get-ChildItem -LiteralPath $ReleaseDir -File |
    Where-Object { $_.Name -ne 'SHA256SUMS.txt' } |
    Sort-Object Name

foreach ($f in $files) {
    $hash = (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    $lines.Add(("{0}  {1}" -f $hash, $f.Name))
    Write-Host ("  {0}  {1}" -f $hash.Substring(0, 16), $f.Name)
}
$lines | Set-Content -LiteralPath $manifestPath -Encoding utf8
Write-Host ''
Write-Host ("已写出清单: {0}（{1} 个文件）" -f $manifestPath, $files.Count) -ForegroundColor Green

# ---------- 3. 启动 smoke test ----------
#
# 只跑无界面参数：不创建托盘、不写配置、不改主题。
Write-Host ''
Write-Host '===== 启动 smoke test =====' -ForegroundColor Cyan

# 单文件版首次运行会把内嵌运行库解压到临时目录。
# 受限环境下默认临时目录可能不可写，显式指到项目内。
$env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = Join-Path $root '.tmp\bundle-extract'
New-Item -ItemType Directory -Path $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR -Force | Out-Null

$outFile = Join-Path $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR ('verify-' + [guid]::NewGuid().ToString('N') + '.txt')

# 用显式数据目录覆盖跑 smoke test。
#
# 为什么必须隔离：`--verify-only` 虽然不建托盘、不写配置，但 Program.Main
# 在参数解析之前就调用了 Logger.WriteStartupBanner()，会往**用户真实**
# %APPDATA%\ThemeSwitcher\app.log 追加一条启动记录。
# 门禁每次运行都污染用户日志，长期下来真正的「睡眠唤醒」记录会被淹没。
#
# 注意：不能靠改 APPDATA 环境变量——Environment.GetFolderPath 不读它。
# 必须用程序自己的 THEMESWITCHER_DATA_DIR 覆盖。
$sandboxAppData = Join-Path $root '.tmp\smoke-appdata'
New-Item -ItemType Directory -Path $sandboxAppData -Force | Out-Null
$savedDataDir = $env:THEMESWITCHER_DATA_DIR
$env:THEMESWITCHER_DATA_DIR = Join-Path $sandboxAppData 'ThemeSwitcher'

try {
    $proc = Start-Process -FilePath $exe -ArgumentList '--verify-only' -PassThru -WindowStyle Hidden `
        -RedirectStandardOutput $outFile -RedirectStandardError ($outFile + '.err')
}
finally {
    if ($null -eq $savedDataDir) { Remove-Item Env:\THEMESWITCHER_DATA_DIR -ErrorAction SilentlyContinue }
    else { $env:THEMESWITCHER_DATA_DIR = $savedDataDir }
}

if (-not $proc.WaitForExit(20000)) {
    Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $outFile -Force -ErrorAction SilentlyContinue
    Write-Host '自检超时：程序没有按无界面参数退出。' -ForegroundColor Red
    exit 1
}

$output = ''
if (Test-Path -LiteralPath $outFile) {
    $output = (Get-Content -LiteralPath $outFile -Encoding utf8 -Raw -ErrorAction SilentlyContinue) ?? ''
}
Remove-Item -LiteralPath $outFile -Force -ErrorAction SilentlyContinue
Remove-Item -LiteralPath ($outFile + '.err') -Force -ErrorAction SilentlyContinue

Write-Host ("  退出码: {0}" -f $proc.ExitCode)
if (-not [string]::IsNullOrWhiteSpace($output)) {
    Write-Host ("  输出: {0}" -f $output.Trim())
}

if ($proc.ExitCode -ne 0) {
    Write-Host '发布产物无法正常启动' -ForegroundColor Red
    exit $proc.ExitCode
}
Write-Host '  启动 smoke test 通过' -ForegroundColor Green

Write-Host ''
Write-Host '发布校验完成。' -ForegroundColor Green
exit 0
