#Requires -Version 5.1
<#
.SYNOPSIS
    Checks that every declared download address still serves its file.

.DESCRIPTION
    Sends a HEAD request to each `source` and `alternatives` address in
    Content\Declarations, in parallel, and compares the announced size with
    Content\Integrity\index.json. Nothing is downloaded, so a digest is not checked here.

    Exit code 0 when every installable version (one whose index entry is published) has at
    least one working address, 1 when any has none. A broken address beside a working one is
    reported as a warning.

.PARAMETER ContentDir
    The Content folder to check. The one in this repository by default.

.PARAMETER TimeoutSec
    The limit for one attempt. A connection failure or a server error is tried twice.

.EXAMPLE
    powershell -File installer\check-links.ps1
#>
[CmdletBinding()]
param(
    [string]$ContentDir,

    [ValidateRange(1, 300)]
    [int]$TimeoutSec = 20
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Not a parameter default: Windows PowerShell leaves $PSScriptRoot empty there.
if (-not $ContentDir) { $ContentDir = Join-Path $PSScriptRoot '..\src\DevServer.App\Content' }

Add-Type -AssemblyName System.Net.Http

# Windows PowerShell allows two connections per host and may leave TLS 1.2 off by default.
[Net.ServicePointManager]::DefaultConnectionLimit = 32
[Net.ServicePointManager]::SecurityProtocol =
    [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12

function Read-Json ([string]$Path) { Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json }

function Get-Optional ($Object, [string]$Name) {
    $property = $Object.PSObject.Properties[$Name]
    if ($property) { $property.Value }
}

# --- What to check ---------------------------------------------------------------
$index = @{}
foreach ($entry in (Read-Json (Join-Path $ContentDir 'Integrity\index.json')).entries) {
    $index[$entry.reference] = $entry
}

$links = @(foreach ($file in Get-ChildItem -LiteralPath (Join-Path $ContentDir 'Declarations') -Filter *.json) {
    $declaration = Read-Json $file.FullName

    foreach ($version in $declaration.versions) {
        $entry = $index[$version.reference]
        $size  = if ($entry) { Get-Optional $entry 'sizeInBytes' }
        $role  = 'source'

        foreach ($url in @($version.source) + @(Get-Optional $version 'alternatives' | Where-Object { $_ })) {
            [pscustomobject]@{
                Name        = "$($declaration.id) $($version.version)"
                Role        = $role
                Url         = $url
                Installable = [bool]($entry -and $entry.status -eq 'published')
                Size        = $size
                Working     = $false
                Result      = 'no answer'
                Retry       = $true
            }
            $role = 'alternative'
        }
    }
})

if ($links.Count -eq 0) { throw "No declared addresses were found under $ContentDir." }

# --- Ask, all at once ------------------------------------------------------------
$client = New-Object System.Net.Http.HttpClient
$client.Timeout = [TimeSpan]::FromSeconds($TimeoutSec)
[void]$client.DefaultRequestHeaders.UserAgent.TryParseAdd('link-check/1.0')

function Read-Answer ($Link, $Task) {
    $Link.Retry = $false

    try {
        $response = $Task.GetAwaiter().GetResult()
    }
    catch {
        $cause = $_.Exception.GetBaseException()
        $Link.Retry = $true
        $Link.Result = if ($cause -is [OperationCanceledException]) { "no answer in $TimeoutSec s" }
                       else { "unreachable: $($cause.Message)" }
        return
    }

    $status = [int]$response.StatusCode
    $length = $response.Content.Headers.ContentLength
    $type   = $response.Content.Headers.ContentType

    if ($status -lt 200 -or $status -gt 299) {
        $Link.Retry = $status -ge 500 -or $status -eq 429
        $Link.Result = "HTTP $status"
    }
    elseif ($response.RequestMessage.RequestUri.Scheme -ne 'https') { $Link.Result = 'redirected off HTTPS' }
    elseif ($type -and $type.MediaType -eq 'text/html')             { $Link.Result = 'web page, not the file' }
    elseif ($Link.Size -and $null -ne $length -and $length -ne $Link.Size) {
        $Link.Result = "wrong size: $length, expected $($Link.Size)"
    }
    else {
        $Link.Working = $true
        $Link.Result = if ($null -eq $length) { 'ok, size not announced' }
                       elseif ($Link.Size)    { 'ok' }
                       else                   { 'ok, no size recorded' }
    }

    $response.Dispose()
}

$watch = [Diagnostics.Stopwatch]::StartNew()

foreach ($attempt in 1..2) {
    $pending = @($links | Where-Object { $_.Retry } | ForEach-Object {
        $request = New-Object System.Net.Http.HttpRequestMessage ([System.Net.Http.HttpMethod]::Head), $_.Url
        [pscustomobject]@{ Link = $_; Task = $client.SendAsync($request) }
    })

    foreach ($item in $pending) { Read-Answer $item.Link $item.Task }
}

$client.Dispose()

# --- Report ----------------------------------------------------------------------
$links | Format-Table -AutoSize -Property Name, Role, Result,
    @{ Label = 'Installable'; Expression = { if ($_.Installable) { 'yes' } else { 'no' } } },
    @{ Label = 'Host'; Expression = { ([Uri]$_.Url).Host } } | Out-String -Width 200 | Write-Host

$installable = @($links | Where-Object { $_.Installable })
$broken      = @($installable | Where-Object { -not $_.Working })
$dead        = @($installable | Group-Object Name | Where-Object { -not ($_.Group | Where-Object { $_.Working }) })

# GitHub shows a line starting with ::warning:: or ::error:: on the run's summary.
$onGitHub = $env:GITHUB_ACTIONS -eq 'true'
function Write-Finding ([string]$Level, [string]$Text) {
    if ($onGitHub) { Write-Host "::${Level}::$Text" } else { Write-Host "${Level}: $Text" }
}

foreach ($link in $broken) { Write-Finding 'warning' "$($link.Name): $($link.Url) - $($link.Result)" }
foreach ($group in $dead)  { Write-Finding 'error' "$($group.Name) has no working address and cannot be installed." }

Write-Host ("{0} addresses checked in {1:n0} s: {2} broken among installable versions, {3} version(s) with none left." -f
    $links.Count, $watch.Elapsed.TotalSeconds, $broken.Count, $dead.Count)

if ($dead.Count -gt 0) { exit 1 }
exit 0
