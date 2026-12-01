param(
    [ValidatePattern('^v\.(0|[1-9][0-9]*)$')][string]$Version,
    [string]$Notes = '更新软件。'
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$current = (Get-Content -LiteralPath (Join-Path $root 'version.txt') -Raw).Trim()
if ($current -notmatch '^v\.(0|[1-9][0-9]*)$') { throw 'version.txt 中的版本号无效。' }
$next = [int]$current.Substring(2) + 1
if (-not $Version) { $Version = 'v.' + $next }
if ([int]$Version.Substring(2) -ne $next) { throw ('下一版本必须为 v.' + $next + '；已发布的编号不重复使用。') }
$release = Join-Path $root ('dist\' + $Version)
$archivePath = Join-Path $root ('面试小柯基-' + $Version + '-Windows.zip')
if ((Test-Path -LiteralPath $release) -or (Test-Path -LiteralPath $archivePath)) { throw ('版本已存在，请勿覆盖：' + $Version) }
$stageRelative = 'dist\build\' + $Version
$stage = Join-Path $root $stageRelative
& (Join-Path $root 'build.ps1') -OutputDirectory $stageRelative -Version $Version | Out-Null

$binary = Join-Path $stage '面试小柯基.exe'
$info = [Diagnostics.FileVersionInfo]::GetVersionInfo($binary)
if ($info.ProductVersion -ne $Version) { throw '程序内版本与发布编号不一致。' }
$binaryHash = (Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash
New-Item -ItemType Directory -Path $release | Out-Null
$releaseName = '面试小柯基-' + $Version + '.exe'
Copy-Item -LiteralPath $binary -Destination (Join-Path $release $releaseName)
Copy-Item -LiteralPath (Join-Path $stage '面试小柯基.exe.config') -Destination (Join-Path $release ($releaseName + '.config'))
Copy-Item -LiteralPath (Join-Path $root 'README.md') -Destination (Join-Path $release '使用说明.md')
@"
面试小柯基 $Version
版本说明：$Notes
程序：$releaseName
SHA256：$binaryHash
"@ | Set-Content -LiteralPath (Join-Path $release '版本说明.txt') -Encoding UTF8
Compress-Archive -LiteralPath @(
    (Join-Path $release $releaseName),
    (Join-Path $release ($releaseName + '.config')),
    (Join-Path $release '使用说明.md'),
    (Join-Path $release '版本说明.txt')
) -DestinationPath $archivePath

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($archivePath)
try {
    $entry = $zip.Entries | Where-Object { $_.FullName -eq $releaseName }
    if ($zip.Entries.Count -ne 4 -or -not $entry) { throw '压缩包内容不完整。' }
    $stream = $entry.Open()
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $packedHash = [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
    finally { $stream.Dispose(); $sha.Dispose() }
    if ($packedHash -ne $binaryHash) { throw '压缩包内的程序校验失败。' }
} finally { $zip.Dispose() }

# The numbered release is authoritative. Compatibility launch paths remain available.
$Version | Set-Content -LiteralPath (Join-Path $root 'version.txt') -Encoding UTF8
('- **' + $Version + '**：' + ($Notes -replace '[\r\n]+', ' ')) | Add-Content -LiteralPath (Join-Path $root 'VERSIONS.md') -Encoding UTF8
foreach ($aliasDirectory in @('dist', 'dist\更新版')) {
    $alias = Join-Path $root $aliasDirectory
    New-Item -ItemType Directory -Force -Path $alias | Out-Null
    try {
        Copy-Item -LiteralPath $binary -Destination (Join-Path $alias '面试小柯基.exe') -Force
        Copy-Item -LiteralPath (Join-Path $stage '面试小柯基.exe.config') -Destination (Join-Path $alias '面试小柯基.exe.config') -Force
        Copy-Item -LiteralPath (Join-Path $release '使用说明.md') -Destination (Join-Path $alias '使用说明.md') -Force
        Copy-Item -LiteralPath (Join-Path $release '版本说明.txt') -Destination (Join-Path $alias '版本说明.txt') -Force
    } catch { Write-Warning ('新版已生成，但原启动路径未能更新：' + $alias + '。请退出旧程序后使用带版本号的新程序。') }
}
Copy-Item -LiteralPath $archivePath -Destination (Join-Path $root '面试小柯基-Windows.zip') -Force
Write-Output (Join-Path $release $releaseName)
Write-Output $archivePath
