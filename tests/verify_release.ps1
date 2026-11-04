# 成品自检：只运行无界面参数，超时自动结束，避免残留进程。
$ErrorActionPreference = 'Stop'
$exe = Join-Path $PSScriptRoot '..\release\ThemeSwitcher.exe' | Resolve-Path | Select-Object -ExpandProperty Path
if (-not (Test-Path -LiteralPath $exe)) {
    throw "未找到成品：$exe"
}

# 单文件版首次运行会把内嵌运行库解压到临时目录。
# DSH 的默认临时目录有权限限制，因此自检显式把解压缓存放到项目内。
$env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = Join-Path $PSScriptRoot '..\.tmp\bundle-extract'
New-Item -ItemType Directory -Path $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR -Force | Out-Null

$outputFile = Join-Path $env:TEMP ('themeswitcher-verify-' + [guid]::NewGuid().ToString('N') + '.txt')
$process = Start-Process -FilePath $exe -ArgumentList '--verify-only' -PassThru -WindowStyle Hidden `
    -RedirectStandardOutput $outputFile

if (-not $process.WaitForExit(20000)) {
    Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $outputFile -Force -ErrorAction SilentlyContinue
    throw '自检超时：程序没有按无界面参数退出。'
}

$output = Get-Content -LiteralPath $outputFile -Encoding utf8 -Raw -ErrorAction SilentlyContinue
Remove-Item -LiteralPath $outputFile -Force -ErrorAction SilentlyContinue
Write-Output "退出码：$($process.ExitCode)"
Write-Output (($output ?? '').Trim())

# 控制台编码受系统区域设置影响，优先依据退出码判断成功。
if ($process.ExitCode -ne 0) {
    exit $process.ExitCode
}
