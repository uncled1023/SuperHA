<#
.SYNOPSIS
    Builds the SuperHA tablet app: runs the tests, then publishes the APK to .\artifacts.

.DESCRIPTION
    Finds a JDK 17+ and the Android SDK on its own, so the build doesn't depend on
    whichever Java happens to be first on PATH. Override with -JavaHome / -AndroidSdk,
    or with the JAVA_HOME / ANDROID_HOME environment variables.

.EXAMPLE
    ./build.ps1                 # test + Release APK
    ./build.ps1 -SkipTests
    ./build.ps1 -Install        # ...then adb install -r onto the connected Supernote
#>
[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')]
    [string] $Configuration = 'Release',
    [switch] $SkipTests,
    [switch] $Install,
    [string] $JavaHome,
    [string] $AndroidSdk
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

function Get-JdkMajor([string] $dir) {
    $release = Join-Path $dir 'release'
    if (-not (Test-Path $release)) { return 0 }
    $line = Select-String -Path $release -Pattern '^JAVA_VERSION="(\d+)' | Select-Object -First 1
    if ($line) { [int]$line.Matches[0].Groups[1].Value } else { 0 }
}

function Find-Jdk {
    $candidates = @($JavaHome, $env:JAVA_HOME) | Where-Object { $_ }
    $roots = 'C:\Program Files\Microsoft', 'C:\Program Files\Eclipse Adoptium', 'C:\Program Files\Java',
             'C:\Program Files\Android\openjdk', "$env:LOCALAPPDATA\Programs"
    foreach ($root in $roots | Where-Object { Test-Path $_ }) {
        $candidates += Get-ChildItem $root -Directory -Filter 'jdk-*' | Sort-Object Name -Descending | ForEach-Object FullName
    }
    # .NET 10 Android supports JDK 17 and 21; prefer 17, the version Microsoft documents.
    $ok = $candidates | Where-Object { (Get-JdkMajor $_) -in 17, 21 }
    $preferred = $ok | Where-Object { (Get-JdkMajor $_) -eq 17 } | Select-Object -First 1
    if ($preferred) { return $preferred }
    if ($ok) { return @($ok)[0] }
    throw 'No JDK 17 or 21 found. Install Microsoft OpenJDK 17 or pass -JavaHome.'
}

function Find-AndroidSdk {
    $candidates = @($AndroidSdk, $env:ANDROID_HOME, $env:ANDROID_SDK_ROOT, "$env:LOCALAPPDATA\Android\Sdk",
                    'C:\Program Files (x86)\Android\android-sdk') | Where-Object { $_ }
    $sdk = $candidates | Where-Object { Test-Path (Join-Path $_ 'platforms') } | Select-Object -First 1
    if (-not $sdk) { throw 'Android SDK not found. Install it (platform 36) or pass -AndroidSdk.' }
    $sdk
}

$jdk = Find-Jdk
$sdk = Find-AndroidSdk
Write-Host "JDK:         $jdk"
Write-Host "Android SDK: $sdk"

if (-not $SkipTests) {
    foreach ($tests in 'tests/SuperHA.Core.Tests', 'tests/SuperHA.Render.Tests') {
        dotnet test $tests -c $Configuration
        if ($LASTEXITCODE) { throw "Tests failed: $tests" }
    }
}

dotnet publish src/SuperHA -c $Configuration -o artifacts "-p:JavaSdkDirectory=$jdk" "-p:AndroidSdkDirectory=$sdk"
if ($LASTEXITCODE) { throw 'Build failed.' }

$apk = Get-ChildItem artifacts -Filter '*-Signed.apk' | Select-Object -First 1
Write-Host "`nBuilt $($apk.FullName)" -ForegroundColor Green

if ($Install) {
    $adb = Join-Path $sdk 'platform-tools\adb.exe'
    if (-not (Test-Path $adb)) { $adb = 'adb' }
    & $adb install -r $apk.FullName
    if ($LASTEXITCODE) { throw 'adb install failed. Is the tablet connected with sideloading on?' }
}
