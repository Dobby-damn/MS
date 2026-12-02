param([switch]$Clean)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$tools = Join-Path $root '.tools/android'
$jdk = Get-ChildItem -LiteralPath (Join-Path $tools 'jdk') -Directory -Filter 'jdk-17*' | Select-Object -First 1
if (-not $jdk) { throw '未找到本项目的 Java 17。' }
$sdk = Join-Path $tools 'sdk'
$gradle = Join-Path $tools 'gradle-8.9/bin/gradle.bat'
if (-not (Test-Path -LiteralPath $gradle)) { throw '未找到本项目的 Gradle 8.9。' }
if (-not (Test-Path -LiteralPath (Join-Path $sdk 'platforms/android-35/android.jar'))) { throw '未找到 Android 35 SDK。' }
$env:JAVA_HOME = $jdk.FullName
$env:ANDROID_HOME = $sdk
$env:ANDROID_SDK_ROOT = $sdk
$env:GRADLE_USER_HOME = Join-Path $tools 'gradle-home'
$task = if ($Clean) { 'clean' } else { 'assembleDebug' }
& $gradle -p $PSScriptRoot $task --no-daemon --console plain
if ($LASTEXITCODE -ne 0) { throw "Android $task 构建失败。" }
if (-not $Clean) {
    $version = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'version.txt') -Raw).Trim()
    if ($version -notmatch '^v\.(0|[1-9][0-9]*)$') { throw 'Android 版本号格式无效。' }
    $releaseDir = Join-Path $PSScriptRoot 'releases'
    New-Item -ItemType Directory -Force -Path $releaseDir | Out-Null
    $releaseApk = Join-Path $releaseDir "面试小柯基-Android-$version-debug.apk"
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'app/build/outputs/apk/debug/app-debug.apk') -Destination $releaseApk -Force
    Write-Output $releaseApk
}
