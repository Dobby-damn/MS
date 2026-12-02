param(
    [ValidatePattern('^v\.[1-9][0-9]*\.[1-9][0-9]*$')][string]$Version = 'v.3.2',
    [string]$Notes = '保留 v.3.1 置顶检测，增加输入和截图分阶段诊断；截图失败时在悬浮窗显示原因。'
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$release = Join-Path $root ('dist\' + $Version)
$archive = Join-Path $root ('面试小柯基-' + $Version + '-Windows-测试版.zip')
if ((Test-Path -LiteralPath $release) -or (Test-Path -LiteralPath $archive)) { throw ('测试版已经存在：' + $Version) }
& (Join-Path $root 'build.ps1') -OutputDirectory ('dist\' + $Version) -Version $Version | Out-Null
$binary = Join-Path $release '面试小柯基.exe'
$info = [Diagnostics.FileVersionInfo]::GetVersionInfo($binary)
if ($info.ProductVersion -ne $Version) { throw '程序内版本号不匹配。' }
$name = '面试小柯基-' + $Version + '.exe'
Rename-Item -LiteralPath $binary -NewName $name
Rename-Item -LiteralPath (Join-Path $release '面试小柯基.exe.config') -NewName ($name + '.config')
Copy-Item -LiteralPath (Join-Path $root 'README.md') -Destination (Join-Path $release '使用说明.md')
$hash = (Get-FileHash -LiteralPath (Join-Path $release $name) -Algorithm SHA256).Hash
@"
面试小柯基 $Version 测试版
版本说明：$Notes
程序：$name
SHA256：$hash
本测试版不覆盖 v.3，也不更新最新版兼容入口。
"@ | Set-Content -LiteralPath (Join-Path $release '版本说明.txt') -Encoding UTF8
Compress-Archive -LiteralPath @(
    (Join-Path $release $name),
    (Join-Path $release ($name + '.config')),
    (Join-Path $release '使用说明.md'),
    (Join-Path $release '版本说明.txt')
) -DestinationPath $archive
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    $entry = $zip.Entries | Where-Object { $_.FullName -eq $name }
    if ($zip.Entries.Count -ne 4 -or -not $entry) { throw '测试版压缩包不完整。' }
    $stream = $entry.Open()
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $packedHash = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
    finally { $stream.Dispose(); $sha.Dispose() }
    if ($packedHash -ne $hash) { throw '压缩包内程序校验失败。' }
} finally { $zip.Dispose() }
Write-Output (Join-Path $release $name)
Write-Output $archive
