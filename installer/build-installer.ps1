#Requires -Version 5.1
<#
.SYNOPSIS
    Builds the DevServer per-user installer (CR-8, answered 2026-08-02).

.DESCRIPTION
    Two halves, and only the second needs a prerequisite this machine may lack:

      1. PUBLISH (always runnable here). Runs every test first and stops when one
         fails, so that nothing broken is built, signed and shipped. Reads the SemVer from Directory.Build.props
         — the single source — publishes DevServer.App self-contained for win-x64 via
         the committed win-x64.pubxml profile, and verifies by inspection that the
         published folder actually contains the three-executable layout the app
         resolves by path at runtime: DevServer.exe, DevServer.Elevation.exe,
         ServiceHost\DevServer.ServiceHost.exe (with its runtime), and Content\. A
         missing piece fails HERE, loudly, rather than on a user's machine.

      2. COMPILE (gated). Invokes Inno Setup's ISCC.exe on installer\DevServer.iss,
         passing the version and the publish path as defines. ISCC.exe is the ONE
         prerequisite; if it is absent this script stops with an explanation and a
         download pointer, having already produced a verified publish folder.

.PARAMETER Configuration
    Build configuration. Release by default; there is no reason to ship Debug.

.PARAMETER SkipPublish
    Reuse an existing publish folder and go straight to the ISCC compile. For
    iterating on the .iss without republishing ~200 MB each time. The tests are left
    out too: they would say nothing about a folder that was published earlier.

.PARAMETER SkipTests
    Publish without running the tests. For trying the installer out, not for a release.

.EXAMPLE
    pwsh installer\build-installer.ps1
    Publishes, verifies the layout, then compiles the installer if ISCC.exe is found.
#>
[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',

    [switch]$SkipPublish,

    [switch]$SkipTests
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# --- Paths (all derived from this script's location; nothing machine-specific) ----
$InstallerDir = $PSScriptRoot
$RepoRoot     = (Resolve-Path (Join-Path $InstallerDir '..')).Path
$PropsFile    = Join-Path $RepoRoot 'Directory.Build.props'
$AppProject   = Join-Path $RepoRoot 'src\DevServer.App\DevServer.App.csproj'
$TestProject  = Join-Path $RepoRoot 'tests\DevServer.Tests\DevServer.Tests.csproj'
$IssFile      = Join-Path $InstallerDir 'DevServer.iss'
$ArtifactsDir = Join-Path $RepoRoot 'artifacts'
$PublishDir   = Join-Path $ArtifactsDir 'publish'

$Rid = 'win-x64'

function Write-Step  ([string]$m) { Write-Host "==> $m" -ForegroundColor Cyan }
function Write-Ok    ([string]$m) { Write-Host "    $m" -ForegroundColor Green }
function Fail        ([string]$m) { Write-Host ''; Write-Host "ERROR: $m" -ForegroundColor Red; exit 1 }

# --- 1. Version: the single source of truth -------------------------------------
Write-Step 'Reading version from Directory.Build.props'
if (-not (Test-Path $PropsFile)) { Fail "Directory.Build.props not found at $PropsFile." }

[xml]$props = Get-Content -LiteralPath $PropsFile -Raw
$version = ($props.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)
if ([string]::IsNullOrWhiteSpace($version)) {
    Fail "No <Version> element found in $PropsFile. It is the single source for the installer version."
}
$version = $version.Trim()
Write-Ok "Version $version"

# --- 2. Test, then publish, self-contained, via the committed profile -----------
if ($SkipPublish) {
    Write-Step 'Skipping publish (-SkipPublish); reusing existing publish folder'
    if (-not (Test-Path (Join-Path $PublishDir 'DevServer.exe'))) {
        Fail "No existing publish at $PublishDir (DevServer.exe missing). Run without -SkipPublish first."
    }
}
else {
    if ($SkipTests) {
        Write-Host '    The tests are skipped (-SkipTests). Do not release what this builds.' -ForegroundColor Yellow
    }
    else {
        Write-Step "Running every test ($Configuration)"
        & dotnet test $TestProject -c $Configuration --nologo
        if ($LASTEXITCODE -ne 0) { Fail "The tests failed (exit code $LASTEXITCODE). Nothing was published." }
        Write-Ok 'Every test passed'
    }

    Write-Step "Publishing DevServer.App ($Configuration, $Rid, self-contained)"

    if (Test-Path $PublishDir) { Remove-Item $PublishDir -Recurse -Force }
    New-Item -ItemType Directory -Path $PublishDir -Force | Out-Null

    # The profile carries SelfContained / RID / no-single-file / no-trim / R2R. The
    # csproj's PublishServiceHost target then publishes the host into ServiceHost\.
    & dotnet publish $AppProject `
        -c $Configuration `
        -r $Rid `
        --self-contained true `
        -p:PublishProfile=$Rid `
        -o $PublishDir
    if ($LASTEXITCODE -ne 0) { Fail "dotnet publish failed with exit code $LASTEXITCODE." }
    Write-Ok 'Publish completed'
}

# --- 3. Verify the layout the app resolves by path ------------------------------
# This is the check the whole task exists for: an app that builds and runs from bin
# can still ship a publish folder missing ServiceHost\. Confirm the anchors are here
# before we hand the folder to the installer compiler.
Write-Step 'Verifying published layout'
$required = @(
    'DevServer.exe',
    'DevServer.Elevation.exe',
    'ServiceHost\DevServer.ServiceHost.exe',
    'ServiceHost\DevServer.ServiceHost.runtimeconfig.json',
    'ServiceHost\DevServer.ServiceHost.deps.json',
    'Mcp\DevServer.Mcp.exe',
    'Mcp\coreclr.dll',
    'Content'
)
$missing = @()
foreach ($rel in $required) {
    if (-not (Test-Path (Join-Path $PublishDir $rel))) { $missing += $rel }
}
if ($missing.Count -gt 0) {
    Fail ("The publish folder is missing required item(s): " + ($missing -join ', ') + `
          "`n       The app resolves these by path at runtime; shipping without them breaks it on the user's machine.")
}
# The self-contained host must carry its own runtime — it runs as a process of its own and
# nothing sets DOTNET_ROOT for it, so a framework-dependent host could not find one.
if (-not (Test-Path (Join-Path $PublishDir 'ServiceHost\coreclr.dll'))) {
    Fail "ServiceHost\coreclr.dll is missing: the service host was not published self-contained and would fail to start on a clean machine."
}
Write-Ok 'Layout verified: DevServer.exe, DevServer.Elevation.exe, ServiceHost\ (self-contained), Content\'

# ================================================================================
#  OPTIONAL: sign the three payload executables BEFORE they are bundled (CR-8).
#
#  Disabled now; one uncomment away from live. The bytes signed here are the bytes
#  ISCC compresses into the installer and the user runs, so signing must happen
#  before the ISCC step below. SHA-256 digest and an RFC-3161 timestamp on each, so
#  a signature outlives the certificate. Supply a real thumbprint and uncomment.
#
#  $signtool   = 'signtool.exe'                       # or a full path to it
#  $thumbprint = '<YOUR-CERT-SHA1-THUMBPRINT>'
#  $tsaUrl     = 'http://timestamp.digicert.com'      # any RFC-3161 TSA
#  $toSign = @(
#      'DevServer.exe',
#      'DevServer.Elevation.exe',
#      'ServiceHost\DevServer.ServiceHost.exe',
#      'Mcp\DevServer.Mcp.exe'
#  )
#  foreach ($rel in $toSign) {
#      & $signtool sign /sha1 $thumbprint /fd sha256 /tr $tsaUrl /td sha256 `
#          (Join-Path $PublishDir $rel)
#      if ($LASTEXITCODE -ne 0) { Fail "signtool failed on $rel (exit $LASTEXITCODE)." }
#  }
# ================================================================================

# --- 4. Locate ISCC.exe — the one prerequisite, gated cleanly -------------------
Write-Step 'Locating Inno Setup compiler (ISCC.exe)'
$iscc = $null
$cmd = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
if ($cmd) { $iscc = $cmd.Source }
if (-not $iscc) {
    # The last one is where a per-user installation goes, which needs no administrator.
    foreach ($base in @($env:ProgramFiles, ${env:ProgramFiles(x86)}, (Join-Path $env:LOCALAPPDATA "Programs"))) {
        if ([string]::IsNullOrWhiteSpace($base)) { continue }
        $candidate = Join-Path $base 'Inno Setup 6\ISCC.exe'
        if (Test-Path $candidate) { $iscc = $candidate; break }
    }
}

if (-not $iscc) {
    Write-Host ''
    Write-Host 'Inno Setup 6 is not installed (ISCC.exe was not found).' -ForegroundColor Yellow
    Write-Host ''
    Write-Host 'It is the single prerequisite for compiling the installer. The publish folder' -ForegroundColor Yellow
    Write-Host "above is complete and verified at:" -ForegroundColor Yellow
    Write-Host "    $PublishDir" -ForegroundColor Yellow
    Write-Host ''
    Write-Host 'Install Inno Setup 6, then re-run this script:' -ForegroundColor Yellow
    Write-Host '    https://jrsoftware.org/isdl.php' -ForegroundColor Yellow
    Write-Host '    (or:  winget install --id JRSoftware.InnoSetup)' -ForegroundColor Yellow
    Write-Host ''
    Write-Host 'ISCC.exe usually lands at:' -ForegroundColor Yellow
    Write-Host '    %ProgramFiles(x86)%\Inno Setup 6\ISCC.exe' -ForegroundColor Yellow
    # Not a failure of the publish half: exit non-zero so CI notices the installer was
    # not produced, but say plainly why.
    exit 2
}
Write-Ok "Found $iscc"

# --- 5. Compile the installer ---------------------------------------------------
Write-Step 'Compiling installer'
if (-not (Test-Path $ArtifactsDir)) { New-Item -ItemType Directory -Path $ArtifactsDir -Force | Out-Null }

& $iscc `
    "/DAppVersion=$version" `
    "/DPublishDir=$PublishDir" `
    "/DOutputDir=$ArtifactsDir" `
    $IssFile
if ($LASTEXITCODE -ne 0) { Fail "ISCC.exe failed with exit code $LASTEXITCODE." }

$setup = Join-Path $ArtifactsDir "DevServer-$version-win-x64-setup.exe"
Write-Host ''
Write-Ok "Installer built: $setup"

# --- 6. Sign it for the application's own updater (CR-52) ------------------------
# Installed copies refuse an update without this signature. It is not a Windows code
# signature and does not change what SmartScreen says.
$updateKey = if ($env:DEVSERVER_UPDATE_KEY) { $env:DEVSERVER_UPDATE_KEY } else { Join-Path $env:USERPROFILE ".devserver\update-key.pem" }
$publicKey = Join-Path $RepoRoot "src\DevServer.App\Content\Update\publisher.pem"

if ((Test-Path $updateKey) -and (Test-Path $publicKey)) {
    Write-Step "Signing the installer for updates"
    & dotnet run (Join-Path $InstallerDir "update-key.cs") -- sign $updateKey $setup $version
    if ($LASTEXITCODE -ne 0) { Fail "The installer could not be signed." }
    Write-Host ""
    Write-Ok "Publish both files in a GitHub release tagged v$($version):"
    Write-Ok "    $setup"
    Write-Ok "    $setup.sig"
}
elseif (Test-Path $publicKey) {
    # The key exists somewhere else. A new one would lock out every copy already installed.
    Fail ("The installer is built but NOT signed: no private key at $updateKey.`n" +
          "       Set DEVSERVER_UPDATE_KEY to the file that matches publisher.pem. Do not create a new key.")
}
else {
    Write-Host "No update key, so installed copies will show this release and not install it themselves." -ForegroundColor Yellow
    Write-Host "Create one once, and keep a backup of the private file:" -ForegroundColor Yellow
    Write-Host "    dotnet run installer\update-key.cs -- new `"$updateKey`" `"$publicKey`"" -ForegroundColor Yellow
}
