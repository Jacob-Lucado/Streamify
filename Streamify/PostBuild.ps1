param(
    [string]$PublishDir = ""
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($PublishDir)) {
    $candidates = @(
        "$PSScriptRoot\bin\Release\net10.0-windows10.0.19041.0\publish\win-x64",
        "$PSScriptRoot\bin\Release\net10.0-windows10.0.19041.0\publish\win-x86",
        "$PSScriptRoot\bin\Release\app.publish"
    )
    $PublishDir = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
}

if (-not [System.IO.Path]::IsPathRooted($PublishDir)) {
    $PublishDir = Join-Path $PSScriptRoot $PublishDir
}

$PublishDir = [System.IO.Path]::GetFullPath($PublishDir)
$zipFilePath = Join-Path $PublishDir "Streamify.zip"
$exeFilePath = Join-Path $PublishDir "Streamify.exe"

if (-not (Test-Path -Path $PublishDir)) {
    Write-Host "Publish directory not found, skipping package: $PublishDir"
    exit 0
}

if (-not (Test-Path -Path $exeFilePath)) {
    Write-Error "Executable not found: $exeFilePath"
    exit 1
}

# ClickOnce/app.publish used to omit NuGet runtimes. Copy WebView2Loader.dll for
# win-x86/x64/arm64 so patch notes work on AnyCPU zips (same as the old PostBuild).
$loaderName = "WebView2Loader.dll"
$rids = @("win-x86", "win-x64", "win-arm64")
$runtimeSources = @(
    (Join-Path $PSScriptRoot "bin\Release\net10.0-windows10.0.19041.0\runtimes"),
    (Join-Path $PSScriptRoot "bin\Release\runtimes")
)
$nugetWebView2 = Join-Path $env:USERPROFILE ".nuget\packages\microsoft.web.webview2"
if (Test-Path $nugetWebView2) {
    $pkg = Get-ChildItem $nugetWebView2 -Directory | Sort-Object Name -Descending | Select-Object -First 1
    if ($pkg) {
        $runtimeSources += (Join-Path $pkg.FullName "runtimes")
    }
}

foreach ($rid in $rids) {
    $destDir = Join-Path $PublishDir "runtimes\$rid\native"
    $destFile = Join-Path $destDir $loaderName
    if (Test-Path $destFile) {
        continue
    }

    $src = $runtimeSources |
        ForEach-Object { Join-Path $_ "$rid\native\$loaderName" } |
        Where-Object { Test-Path $_ } |
        Select-Object -First 1

    if (-not $src) {
        continue
    }

    New-Item -ItemType Directory -Force -Path $destDir | Out-Null
    Copy-Item -Path $src -Destination $destFile -Force
    Write-Host "Copied $rid $loaderName"
}

# A single-file build has everything inside Streamify.exe, so the zip (what the updater downloads) is just the exe.
# A normal multi-file build zips the whole folder like before.
$singleFile = -not (Test-Path (Join-Path $PublishDir "Streamify.dll"))
$itemsToZip = if ($singleFile) { Get-Item $exeFilePath } else { Get-ChildItem -Path $PublishDir -Force | Where-Object {
    $_.Name -ne "Streamify.zip" -and
    $_.Extension -ne ".zip" -and
    $_.Name -ne "checksums.txt" -and
    $_.Name -notlike "update*.xml"
} }

if (-not $itemsToZip) {
    Write-Error "Nothing to zip in $PublishDir"
    exit 1
}

if (Test-Path -Path $zipFilePath) {
    Remove-Item -Path $zipFilePath -Force
}

try {
    Compress-Archive -Path $itemsToZip.FullName -DestinationPath $zipFilePath -Force -ErrorAction Stop
}
catch {
    Write-Error "Failed to create zip archive: $zipFilePath. $($_.Exception.Message)"
    exit 1
}

if (-not (Test-Path -Path $zipFilePath)) {
    Write-Error "Zip file was not created: $zipFilePath"
    exit 1
}

# Hashes through .NET directly: when Windows PowerShell is started from PowerShell 7 (as on GitHub's runners),
# it can pick up the wrong module path and not find Get-FileHash.
function Get-Hash([string]$Path, [string]$Algorithm) {
    $hasher = [System.Security.Cryptography.HashAlgorithm]::Create($Algorithm)
    $stream = [System.IO.File]::OpenRead($Path)
    try { return ([System.BitConverter]::ToString($hasher.ComputeHash($stream))).Replace("-", "") }
    finally { $stream.Dispose(); $hasher.Dispose() }
}

$zipMD5 = Get-Hash $zipFilePath "MD5"
$zipSHA1 = Get-Hash $zipFilePath "SHA1"
$zipSHA256 = Get-Hash $zipFilePath "SHA256"

$exeMD5 = Get-Hash $exeFilePath "MD5"
$exeSHA1 = Get-Hash $exeFilePath "SHA1"
$exeSHA256 = Get-Hash $exeFilePath "SHA256"

$checksumFilePath = Join-Path $PublishDir "checksums.txt"
@"
Streamify.zip:
MD5:    $zipMD5
SHA1:   $zipSHA1
SHA256: $zipSHA256

Streamify.exe:
MD5:    $exeMD5
SHA1:   $exeSHA1
SHA256: $exeSHA256
"@ | Set-Content -Path $checksumFilePath -Encoding utf8

# FileVersion, not ProductVersion: the product version carries "+<commit>", which the updater can't read as a version.
$exeVersion = (Get-Item $exeFilePath).VersionInfo.FileVersion
# Streamify's updater reads this through steamvaluechecker.com/streamify/update.xml, which serves the copy attached to the
# latest GitHub release. The site swaps in that exact release's download address, so the checksum always matches.
$updateXmlPath = Join-Path $PublishDir "update.xml"
@"
<?xml version="1.0" encoding="UTF-8"?>
<item>
    <version>$exeVersion</version>
    <url>https://github.com/Jacob-Lucado/Streamify/releases/latest/download/Streamify.zip</url>
    <changelog>https://steamvaluechecker.com/streamify/notes</changelog>
    <checksum algorithm="MD5">$zipMD5</checksum>
    <mandatory>false</mandatory>
</item>
"@ | Set-Content -Path $updateXmlPath -Encoding utf8

Write-Host "Packaged $zipFilePath"
Write-Host "Wrote $checksumFilePath"
Write-Host "Wrote $updateXmlPath"
