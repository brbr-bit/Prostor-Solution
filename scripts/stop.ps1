$ErrorActionPreference = "Stop"
Set-Location (Join-Path $PSScriptRoot "..")
docker compose down --remove-orphans
Write-Host "PROSTOR stopped." -ForegroundColor Green
