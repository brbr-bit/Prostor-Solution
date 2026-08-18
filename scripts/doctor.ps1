$ErrorActionPreference = "Continue"
Set-Location (Join-Path $PSScriptRoot "..")

Write-Host "=== PROSTOR V8 Diagnostics ===" -ForegroundColor Cyan

Write-Host "`n[1] Docker" -ForegroundColor Cyan
docker version
docker compose version

Write-Host "`n[2] Compose configuration" -ForegroundColor Cyan
docker compose config

Write-Host "`n[3] Containers" -ForegroundColor Cyan
docker compose ps

Write-Host "`n[4] API health" -ForegroundColor Cyan
try {
    Invoke-RestMethod "http://localhost:8080/api/health" -TimeoutSec 7 | ConvertTo-Json -Depth 5
} catch {
    Write-Host $_.Exception.Message -ForegroundColor Red
}

Write-Host "`n[5] Frontend" -ForegroundColor Cyan
try {
    (Invoke-WebRequest "http://localhost:8088" -TimeoutSec 7 -UseBasicParsing).StatusCode
} catch {
    Write-Host $_.Exception.Message -ForegroundColor Red
}

Write-Host "`n[6] Optional Ollama" -ForegroundColor Cyan
try {
    Invoke-RestMethod "http://localhost:11434/api/tags" -TimeoutSec 5 |
        Select-Object -ExpandProperty models |
        Select-Object name
} catch {
    Write-Host "Ollama is not responding. This is not fatal." -ForegroundColor Yellow
}

Write-Host "`n[7] Backend logs" -ForegroundColor Cyan
docker compose logs backend --tail 120

Write-Host "`n[8] Database logs" -ForegroundColor Cyan
docker compose logs postgres --tail 80

Write-Host "`n[9] Frontend logs" -ForegroundColor Cyan
docker compose logs frontend --tail 80
