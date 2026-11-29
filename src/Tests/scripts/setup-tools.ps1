<#
.SYNOPSIS
    Installs the native tools needed by the Bonsai integration tests on Windows: Graphviz (dot) and FFmpeg (ffmpeg, ffprobe).

.DESCRIPTION
    The tests resolve tools like the app does: src/Bonsai/External/{graphviz|ffmpeg} first, then PATH.
    This script installs missing tools with winget (they end up on PATH). Without winget it prints manual instructions.
    Run once; open a new terminal afterwards so that the updated PATH is picked up.
    Docker Desktop (for the PostgreSQL tests) must be installed and started separately.
#>

$ErrorActionPreference = 'Stop'

$bonsaiDir = Resolve-Path (Join-Path $PSScriptRoot '..\..\Bonsai')

function Test-Tool([string] $folder, [string] $name) {
    $local = Join-Path $bonsaiDir "External\$folder\$name.exe"
    if (Test-Path $local) { return $true }
    return [bool](Get-Command $name -ErrorAction SilentlyContinue)
}

# A Graphviz folder copied into External/graphviz needs its plugins registered once ("dot -c" writes the
# config6 file next to dot.exe); without it "dot -Tjson" fails with 'Format: "json" not recognized'.
$localDot = Join-Path $bonsaiDir 'External\graphviz\dot.exe'
if (Test-Path $localDot) {
    'digraph { a }' | & $localDot -Tjson *> $null
    if ($LASTEXITCODE -ne 0) {
        Write-Host "Registering Graphviz plugins in $(Split-Path $localDot) ..."
        & $localDot -c
        if ($LASTEXITCODE -ne 0) { throw "'dot -c' failed (exit code $LASTEXITCODE)." }
    }
}

$packages = @()
if (-not (Test-Tool 'graphviz' 'dot')) { $packages += 'Graphviz.Graphviz' }
if (-not (Test-Tool 'ffmpeg' 'ffmpeg') -or -not (Test-Tool 'ffmpeg' 'ffprobe')) { $packages += 'Gyan.FFmpeg' }

if ($packages.Count -eq 0) {
    Write-Host 'graphviz and ffmpeg are already available.'
    exit 0
}

if (-not (Get-Command winget -ErrorAction SilentlyContinue)) {
    Write-Host 'winget is not available. Install the tools manually and make sure they are on PATH:'
    Write-Host '  Graphviz: https://graphviz.org/download/ (or copy its bin folder to src/Bonsai/External/graphviz)'
    Write-Host '  FFmpeg:   https://www.gyan.dev/ffmpeg/builds/ (or copy ffmpeg.exe/ffprobe.exe to src/Bonsai/External/ffmpeg)'
    exit 1
}

foreach ($id in $packages) {
    Write-Host "Installing $id ..."
    winget install --id $id --exact --silent --accept-package-agreements --accept-source-agreements
    if ($LASTEXITCODE -ne 0) { throw "winget failed to install $id (exit code $LASTEXITCODE)." }
}

# Graphviz installs to Program Files but does not always add itself to PATH
$gvBin = Join-Path $env:ProgramFiles 'Graphviz\bin'
if ((Test-Path (Join-Path $gvBin 'dot.exe')) -and -not (Get-Command dot -ErrorAction SilentlyContinue)) {
    $userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
    if ($userPath -notlike "*$gvBin*") {
        [Environment]::SetEnvironmentVariable('Path', "$userPath;$gvBin", 'User')
        Write-Host "Added $gvBin to the user PATH."
    }
}

Write-Host 'Done. Open a new terminal so that the updated PATH is used.'
