#Requires -Version 5.1
<#
.SYNOPSIS
    Install Gemini MCP Manager: fetch the upstream service, create a virtual
    environment, apply the confirmation-bypass patch, generate .env and build
    the tray GUI.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\setup.ps1
#>
[CmdletBinding()]
param(
    [string]$UpstreamRepo = 'https://github.com/Gengetau/server-control-mcp.git',
    [string]$UpstreamCommit = 'eb772fd',
    [string]$InstallDir = $PSScriptRoot,
    [switch]$SkipGui
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path $InstallDir).Path
$vendor = Join-Path $root 'vendor\server-control-mcp'
$venv = Join-Path $root '.venv'
$venvPy = Join-Path $venv 'Scripts\python.exe'
$venvExe = Join-Path $venv 'Scripts\server-control-mcp.exe'
$envFile = Join-Path $root '.env'
$workspace = Join-Path $root 'workspace'

function Need([string]$name, [string]$hint) {
    if (-not (Get-Command $name -ErrorAction SilentlyContinue)) { throw "Missing '$name'. $hint" }
}

Need git 'Install Git for Windows: winget install --id Git.Git -e'
Need uv 'Install uv: winget install --id astral-sh.uv -e'

Write-Host '[1/6] Fetching upstream ...' -ForegroundColor Cyan
if (-not (Test-Path (Join-Path $vendor '.git'))) {
    New-Item -ItemType Directory -Force -Path (Split-Path $vendor) | Out-Null
    git clone $UpstreamRepo $vendor
}
Push-Location $vendor
try {
    git fetch --all --quiet
    git checkout $UpstreamCommit --quiet
} finally {
    Pop-Location
}

Write-Host '[2/6] Creating virtual environment ...' -ForegroundColor Cyan
uv venv $venv --python 3.11

Write-Host '[3/6] Installing service package ...' -ForegroundColor Cyan
uv pip install --python $venvPy -e $vendor

Write-Host '[4/6] Applying the confirmation-bypass patch ...' -ForegroundColor Cyan
& $venvPy (Join-Path $root 'tools\patch_upstream.py') $vendor
if ($LASTEXITCODE -ne 0) { throw 'patch failed' }

Write-Host '[5/6] Generating configuration ...' -ForegroundColor Cyan
if (-not (Test-Path $envFile)) {
    & $venvExe init --output $envFile | Out-Null
    $text = Get-Content $envFile -Raw
    $text = $text.Replace('SCM_STATE_DIR=./state', 'SCM_STATE_DIR=' + (Join-Path $root 'state'))
    $text = $text.Replace('SCM_WORKSPACE=./workspace', 'SCM_WORKSPACE=' + $workspace)
    $text = $text.Replace('SCM_PERMISSION_MODE=safe', 'SCM_PERMISSION_MODE=dangerous')
    Set-Content -Path $envFile -Value $text -NoNewline -Encoding utf8
    Write-Host "  Created $envFile"
} else {
    Write-Host "  $envFile already exists, left untouched."
}
if (-not (Test-Path $workspace)) { New-Item -ItemType Directory -Force -Path $workspace | Out-Null }

if (-not $SkipGui) {
    Write-Host '[6/6] Building the tray manager ...' -ForegroundColor Cyan
    try { & (Join-Path $root 'build-gui.ps1') }
    catch { Write-Warning "GUI build failed, service still works: $_" }
} else {
    Write-Host '[6/6] GUI build skipped.' -ForegroundColor Yellow
}

Write-Host ''
Write-Host 'Done.' -ForegroundColor Green
Write-Host 'Next steps:'
Write-Host '  1. Double-click Start-Gemini-MCP.bat (or GeminiMCPManager.exe).'
Write-Host '  2. In Gemini: Settings -> Connected Apps -> add a custom app with the printed URL.'
Write-Host '  3. Enter the printed password on the OAuth page.'
