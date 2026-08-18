$ErrorActionPreference = "Stop"
Write-Host "Configuring Ollama access for Docker Desktop..." -ForegroundColor Cyan
[Environment]::SetEnvironmentVariable("OLLAMA_HOST", "0.0.0.0:11434", "User")
Write-Host "OLLAMA_HOST=0.0.0.0:11434 was saved for the current Windows user." -ForegroundColor Green
Write-Host "Restart Ollama completely, then verify:" -ForegroundColor Yellow
Write-Host "Invoke-RestMethod http://localhost:11434/api/tags" -ForegroundColor White
Write-Host "After that run: docker compose restart backend" -ForegroundColor White
