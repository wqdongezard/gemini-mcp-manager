#Requires -Version 5.1
# Gemini custom MCP launcher: Tailscale Funnel + server-control-mcp
$ErrorActionPreference = 'Stop'
$Root    = Split-Path -Parent $MyInvocation.MyCommand.Path
$EnvFile = Join-Path $Root '.env'
$StateDb = Join-Path $Root 'state\oauth.sqlite3'
$Exe     = Join-Path $Root '.venv\Scripts\server-control-mcp.exe'

$Tailscale = (Get-Command tailscale -ErrorAction SilentlyContinue).Source
if (-not $Tailscale) {
    $candidate = 'C:\Program Files\Tailscale\tailscale.exe'
    if (Test-Path $candidate) { $Tailscale = $candidate }
}
if (-not $Tailscale) {
    Write-Host 'tailscale not found. Install it first:  winget install --id Tailscale.Tailscale -e' -ForegroundColor Red
    exit 2
}

$status = $null
try { $status = & $Tailscale status --json 2>$null | ConvertFrom-Json } catch { }

if (-not $status -or -not $status.Self.DNSName) {
    Write-Host 'Tailscale is not logged in. Opening the login page in your browser ...' -ForegroundColor Yellow
    $loginUrl = (& $Tailscale status 2>&1 | Select-String -Pattern 'https://login\.tailscale\.com/\S+' | Select-Object -First 1).Matches.Value
    if ($loginUrl) { Start-Process $loginUrl }
    Write-Host 'Complete the login in the browser. Waiting up to 3 minutes ...'
    $deadline = (Get-Date).AddSeconds(180)
    do {
        Start-Sleep -Seconds 3
        try { $status = & $Tailscale status --json 2>$null | ConvertFrom-Json } catch { }
    } while ((-not $status -or -not $status.Self.DNSName) -and (Get-Date) -lt $deadline)
    if (-not $status -or -not $status.Self.DNSName) {
        Write-Host 'Login was not completed. Run "tailscale up" once, then start this again.' -ForegroundColor Red
        exit 2
    }
    Write-Host 'Tailscale login detected.' -ForegroundColor Green
}
$domain = $status.Self.DNSName.TrimEnd('.')
if ($domain -notlike '*.ts.net') {
    Write-Host "unexpected tailscale DNS name: $domain" -ForegroundColor Red
    exit 2
}
$origin = "https://$domain"

$content = Get-Content $EnvFile -Raw
$current = [regex]::Match($content, 'CODING_TOOLS_MCP_SERVER_URL=(.+)').Groups[1].Value.Trim()
if ($current -eq 'https://placeholder.ts.net') {
    $content = $content.Replace('https://placeholder.ts.net', $origin)
    Set-Content -Path $EnvFile -Value $content -NoNewline -Encoding utf8
} elseif ($current -ne $origin) {
    if (Test-Path $StateDb) {
        Write-Host "Tailscale domain changed: $current -> $origin" -ForegroundColor Red
        Write-Host 'OAuth state is bound to the old origin. Rename the machine back, or stop the service and delete the state folder.' -ForegroundColor Red
        exit 2
    }
    $content = $content.Replace($current, $origin)
    Set-Content -Path $EnvFile -Value $content -NoNewline -Encoding utf8
}
$password = [regex]::Match($content, 'CODING_TOOLS_MCP_OAUTH_PASSWORD=(.+)').Groups[1].Value.Trim()

Write-Host 'Opening Tailscale Funnel on 18767 ...' -ForegroundColor Cyan
$funnelLog = Join-Path $env:TEMP 'gemini-mcp-funnel.log'
$funnelErr = "$funnelLog.err"
Remove-Item $funnelLog, $funnelErr -ErrorAction SilentlyContinue
$fp = Start-Process -FilePath $Tailscale -ArgumentList 'funnel', '--bg', '18767' -RedirectStandardOutput $funnelLog -RedirectStandardError $funnelErr -NoNewWindow -PassThru
$deadline = (Get-Date).AddSeconds(15)
while (-not $fp.HasExited -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 300 }
$flog = (Get-Content $funnelLog -Raw -ErrorAction SilentlyContinue) + (Get-Content $funnelErr -Raw -ErrorAction SilentlyContinue)
if ($flog -match 'not enabled') {
    if (-not $fp.HasExited) { $fp.Kill() }
    $link = [regex]::Match($flog, 'https://login\.tailscale\.com/\S+').Value
    Write-Host ''
    Write-Host 'Funnel is not enabled for this tailnet yet.' -ForegroundColor Red
    Write-Host "Enable it once here: $link"
    if ($link) { Start-Process $link }
    Write-Host 'After enabling, start this launcher again.'
    exit 2
}
if (-not $fp.HasExited) { $fp.Kill() }
Start-Sleep -Seconds 2

Write-Host ''
Write-Host 'Gemini custom MCP' -ForegroundColor Green
Write-Host "  URL      : $origin/mcp"
Write-Host "  Password : $password"
$wsMatch = [regex]::Match($content, 'SCM_WORKSPACE=(.+)')
$wsShow = if ($wsMatch.Success) { $wsMatch.Groups[1].Value.Trim() } else { '(not configured)' }
Write-Host "  Workspace: $wsShow"
Write-Host '  Ctrl+C stops the service. Run stop-gemini-mcp.ps1 to close the public route too.'
Write-Host ''
& $Exe --env-file $EnvFile serve
