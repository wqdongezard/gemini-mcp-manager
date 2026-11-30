#Requires -Version 5.1
# Build GeminiMCPManager.exe with the Roslyn compiler shipped with Visual Studio.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root 'gui\AdminManager.cs'
$out = Join-Path $root 'GeminiMCPManager.exe'

$candidates = @()
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (Test-Path $vswhere) {
    $vsPath = & $vswhere -latest -products * -property installationPath 2>$null
    if ($vsPath) { $candidates += (Join-Path $vsPath 'MSBuild\Current\Bin\Roslyn\csc.exe') }
}
foreach ($base in @($env:ProgramFiles, ${env:ProgramFiles(x86)})) {
    $vsRoot = Join-Path $base 'Microsoft Visual Studio'
    if (Test-Path $vsRoot) {
        Get-ChildItem $vsRoot -Directory -ErrorAction SilentlyContinue | ForEach-Object {
            $candidates += (Join-Path $_.FullName 'Community\MSBuild\Current\Bin\Roslyn\csc.exe')
            $candidates += (Join-Path $_.FullName 'MSBuild\Current\Bin\Roslyn\csc.exe')
        }
    }
}
$csc = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $csc) {
    throw 'Roslyn csc.exe not found. Install Visual Studio (Desktop development with C#) or the .NET SDK.'
}

& $csc /nologo /target:winexe /platform:anycpu /langversion:latest /optimize+     /out:"$out"     /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll     "$src"
if ($LASTEXITCODE -ne 0) { throw "compile failed: $LASTEXITCODE" }
Write-Host "Built $out"
