#Requires -Version 5.1
$ErrorActionPreference = 'SilentlyContinue'
$Tailscale = (Get-Command tailscale -ErrorAction SilentlyContinue).Source
if (-not $Tailscale -and (Test-Path 'C:\Program Files\Tailscale\tailscale.exe')) {
    $Tailscale = 'C:\Program Files\Tailscale\tailscale.exe'
}
if ($Tailscale) {
    & $Tailscale funnel --bg off | Out-Null
    Write-Host 'Funnel closed.'
}
Get-Process python -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -like '*gemini-mcp*' } |
    Stop-Process -Force
Write-Host 'Service stopped.'
