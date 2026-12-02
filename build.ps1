param(
    [string]$OutputDirectory = 'dist',
    [ValidatePattern('^v\.(0|[1-9][0-9]*)(\.[1-9][0-9]*)?$')][string]$Version
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
if (-not $Version) { $Version = (Get-Content -LiteralPath (Join-Path $root 'version.txt') -Raw).Trim() }
if ($Version -notmatch '^v\.(0|[1-9][0-9]*)(\.[1-9][0-9]*)?$') { throw '版本号格式必须为 v.3 或 v.3.1 等。' }
$parts = $Version.Substring(2).Split('.')
$revision = [int]$parts[0]
$patch = if ($parts.Length -gt 1) { [int]$parts[1] } else { 0 }
if ($revision -gt 65534 -or $patch -gt 65534) { throw '版本编号超出 Windows 文件版本支持的范围。' }
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$wpf = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\WPF'
$out = Join-Path $root $OutputDirectory
New-Item -ItemType Directory -Force -Path $out | Out-Null
$versionSource = Join-Path $out 'AppVersion.g.cs'
@"
using System.Reflection;
[assembly: AssemblyTitle("面试小柯基 $Version")]
[assembly: AssemblyProduct("面试小柯基")]
[assembly: AssemblyVersion("0.$revision.$patch.0")]
[assembly: AssemblyFileVersion("0.$revision.$patch.0")]
[assembly: AssemblyInformationalVersion("$Version")]
"@ | Set-Content -LiteralPath $versionSource -Encoding UTF8
$refs = @('System.dll','System.Core.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.Security.dll','System.Drawing.dll','System.Windows.Forms.dll', "$wpf\WindowsBase.dll", "$wpf\PresentationCore.dll", "$wpf\PresentationFramework.dll", 'System.Xaml.dll')
$argsList = @('/nologo','/target:winexe','/platform:x64','/utf8output', ('/out:' + (Join-Path $out '面试小柯基.exe')))
foreach ($ref in $refs) { $argsList += '/reference:' + $ref }
$argsList += Get-ChildItem -LiteralPath $root -Filter '*.cs' | ForEach-Object { $_.FullName }
$argsList += $versionSource
& $compiler $argsList
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
Copy-Item -LiteralPath (Join-Path $root 'App.config') -Destination (Join-Path $out '面试小柯基.exe.config') -Force
Write-Output (Join-Path $out '面试小柯基.exe')
