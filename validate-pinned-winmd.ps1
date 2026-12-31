# SPDX-FileCopyrightText: 2026 HAIRS contributors
# SPDX-License-Identifier: Apache-2.0

[CmdletBinding()]
param(
    [string] $SnapshotRoot,
    [ValidatePattern('^sha256:[0-9a-f]{64}$')]
    [string] $VerifierFingerprint,
    [ValidateSet('x86', 'x64', 'ARM64')]
    [string[]] $Platform = @('x86', 'x64', 'ARM64'),
    [string] $OutputRoot = (Join-Path $PSScriptRoot 'artifacts/pinned-winmd')
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

function Get-Sha256([string] $Path) {
    return 'sha256:' + (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Assert-Pin([string] $Path, [string] $Expected) {
    $observed = Get-Sha256 $Path
    if ($observed -cne $Expected) {
        throw "SHA-256 mismatch for '$Path'. Expected $Expected, observed $observed."
    }
}

$fixture = Join-Path $PSScriptRoot 'tests/fixtures/pinned-winmd'
$runRoot = (New-Item -ItemType Directory -Path (Join-Path $OutputRoot ([guid]::NewGuid().ToString('N'))) -Force).FullName
$component = (New-Item -ItemType Directory -Path (Join-Path $runRoot 'fixture')).FullName
Copy-Item -Path (Join-Path $fixture '*') -Destination $component -Recurse
$catalogPath = Join-Path $component 'reference.json'

# Recreate the reviewed catalog's original CRLF bytes on any checkout.
$catalogText = [IO.File]::ReadAllText($catalogPath) -replace '\r?\n', "`r`n"
[IO.File]::WriteAllText($catalogPath, $catalogText)
$catalogPin = 'sha256:940da82adc460b256107826fe7a3b577d530ae04e180029791e25994e720816d'
Assert-Pin $catalogPath $catalogPin
$catalog = Get-Content -LiteralPath $catalogPath -Raw | ConvertFrom-Json
$metadata = $catalog.entries[0].win32.metadata
$winmd = Join-Path $component $metadata.file

if ($SnapshotRoot) {
    Copy-Item -LiteralPath (Join-Path $SnapshotRoot $metadata.file) -Destination $winmd
} else {
    $package = $catalog.reference.ToLowerInvariant()
    $version = $metadata.version
    $archive = Join-Path $runRoot "$package.$version.nupkg"
    Invoke-WebRequest -UseBasicParsing -Uri "https://api.nuget.org/v3-flatcontainer/$package/$version/$package.$version.nupkg" -OutFile $archive
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        $entry = $zip.GetEntry($metadata.file)
        if ($null -eq $entry) { throw "Package does not contain '$($metadata.file)'." }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $winmd)
    } finally {
        $zip.Dispose()
    }
}
Assert-Pin $winmd $metadata.fingerprint

$docPaths = @{
    CloseHandle = 'handleapi/nf-handleapi-closehandle.md'
    CreateFileW = 'fileapi/nf-fileapi-createfilew.md'
    ReadFile = 'fileapi/nf-fileapi-readfile.md'
    EnumWindows = 'winuser/nf-winuser-enumwindows.md'
    WriteFile = 'fileapi/nf-fileapi-writefile.md'
    FindFirstChangeNotificationW = 'fileapi/nf-fileapi-findfirstchangenotificationw.md'
    FindCloseChangeNotification = 'fileapi/nf-fileapi-findclosechangenotification.md'
}
foreach ($entry in $catalog.entries) {
    $doc = $entry.win32.documentation
    $destination = Join-Path $component $doc.file
    if ($SnapshotRoot) {
        Copy-Item -LiteralPath (Join-Path $SnapshotRoot $doc.file) -Destination $destination
    } else {
        $relative = $docPaths[$entry.win32.entryPoint]
        Invoke-WebRequest -UseBasicParsing -Uri "https://raw.githubusercontent.com/MicrosoftDocs/sdk-api/$($doc.version)/sdk-api-src/content/$relative" -OutFile $destination
    }
    Assert-Pin $destination $doc.fingerprint
}

$cliOutput = Join-Path $runRoot 'cli'
dotnet build (Join-Path $PSScriptRoot 'src/Hairs.Cli/Hairs.Cli.csproj') --configuration Debug --output $cliOutput -m:1 -nr:false -p:UseSharedCompilation=false
if ($LASTEXITCODE -ne 0) { throw "The HAIRS CLI build failed with exit code $LASTEXITCODE." }
$cli = Join-Path $cliOutput 'Hairs.Cli.dll'

@{
    schema = 1
    reviewer = 'Local verifier validation fixture'
    rulesetVersion = '1.3.0'
    referenceFile = 'reference.json'
    referenceFingerprint = $catalogPin
    verifierFingerprint = $VerifierFingerprint
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $component 'verification.json') -Encoding UTF8

dotnet $cli assurance generate --root $component --adopt
if ($LASTEXITCODE -ne 0) { throw "Fixture generation failed with exit code $LASTEXITCODE." }

foreach ($targetPlatform in $Platform) {
    $reportPath = Join-Path $runRoot "report-$targetPlatform.json"
    dotnet $cli assurance check --root $component --release --configuration Release --platform $targetPlatform --target-framework net10.0 --json $reportPath
    $gateExit = $LASTEXITCODE
    if ($gateExit -notin 0, 1 -or !(Test-Path -LiteralPath $reportPath -PathType Leaf)) {
        throw "Assurance check failed with exit code $gateExit."
    }
    Write-Host "Validation report written to $reportPath"
    $report = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
    $verification = $report.deterministicVerification
    if (!$VerifierFingerprint -or $verification.verifierFingerprint -cne $VerifierFingerprint) {
        throw "Review the verifier build and rerun with -VerifierFingerprint '$($verification.verifierFingerprint)'. The script does not approve observed fingerprints."
    }
    if ($verification.problem) { throw $verification.problem }
    foreach ($entry in $catalog.entries) {
        $result = @($verification.results | Where-Object locator -CEQ $entry.locator)
        if ($result.Count -ne 1 -or $result[0].result -cne 'passed') {
            throw "Pinned check failed or was missing for $($entry.win32.entryPoint). See $reportPath."
        }
        Write-Host "$($entry.win32.entryPoint) passed for $targetPlatform."
    }
    $unexpected = @($report.violations | Where-Object rule -CNE 'J11')
    if ($unexpected.Count) { throw "Unexpected assurance violations. See $reportPath." }
    if ($gateExit -eq 1) {
        Write-Host "The release gate has $(@($report.violations).Count) pending human-review findings (J11)."
    }
}
exit 0
