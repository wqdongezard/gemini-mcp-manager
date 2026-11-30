@echo off
setlocal
title Gemini MCP - Tailscale Funnel
cd /d "%~dp0"

where pwsh >nul 2>nul
if %errorlevel%==0 (
    pwsh -NoProfile -ExecutionPolicy Bypass -File "%~dp0start-gemini-mcp.ps1"
) else (
    powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0start-gemini-mcp.ps1"
)

echo.
echo Service stopped. Press any key to close.
pause >nul
