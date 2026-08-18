$ErrorActionPreference = "Stop"
Set-Location (Join-Path $PSScriptRoot "..")

Write-Host "=== PROSTOR V10 Build Check ===" -ForegroundColor Cyan

if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
    throw "Docker CLI was not found."
}

docker info | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Docker engine is not available." }

docker compose config | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Docker Compose configuration is invalid." }

Write-Host "Building backend..." -ForegroundColor Cyan
docker compose build backend
if ($LASTEXITCODE -ne 0) { throw "Backend build failed." }

Write-Host "Building frontend..." -ForegroundColor Cyan
docker compose build frontend
if ($LASTEXITCODE -ne 0) { throw "Frontend build failed." }

Write-Host "Build completed successfully." -ForegroundColor Green
