$ErrorActionPreference = "Stop"
Set-Location (Join-Path $PSScriptRoot "..")
Write-Host "WARNING: this will delete the local database volume and all saved drafts." -ForegroundColor Yellow
$confirm = Read-Host "Type RESET to continue"
if ($confirm -ne "RESET") { exit 0 }
docker compose down -v --remove-orphans
docker compose up -d --build
Write-Host "Database volume was recreated." -ForegroundColor Green
