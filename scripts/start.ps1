#Requires -Version 5.0
$ErrorActionPreference = "Stop"
Set-Location (Join-Path $PSScriptRoot "..")

Write-Host "=== PROSTOR V10: Local Run ===" -ForegroundColor Cyan

if (-not (Get-Command docker -ErrorAction SilentlyContinue)) {
    throw "Docker CLI was not found. Install or start Docker Desktop."
}

try {
    docker info | Out-Null
} catch {
    throw "Docker Desktop is installed but the Docker engine is not running."
}

try {
    docker compose version | Out-Null
} catch {
    throw "Docker Compose is not available."
}

if (-not (Test-Path ".env")) {
    Copy-Item ".env.example" ".env"
    Write-Host "Created .env from .env.example." -ForegroundColor DarkGray
}

if (Get-Command ollama -ErrorAction SilentlyContinue) {
    try {
        $tags = Invoke-RestMethod "http://localhost:11434/api/tags" -TimeoutSec 3
        $hasModel = $false
        foreach ($model in $tags.models) {
            if ($model.name -eq "qwen3.5:9b" -or $model.model -eq "qwen3.5:9b") {
                $hasModel = $true
                break
            }
        }
        if ($hasModel) {
            Write-Host "Optional local AI model is available." -ForegroundColor Green
        } else {
            Write-Host "Ollama is running, but qwen3.5:9b is not installed. PROSTOR will use fallback logic." -ForegroundColor Yellow
            Write-Host "Install the model later with: ollama pull qwen3.5:9b" -ForegroundColor DarkGray
        }
    } catch {
        Write-Host "Ollama is not responding. PROSTOR will use fallback logic." -ForegroundColor Yellow
    }
} else {
    Write-Host "Ollama is not installed. PROSTOR will use fallback logic." -ForegroundColor Yellow
}

Write-Host "Validating Docker Compose configuration..." -ForegroundColor Cyan
docker compose config | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw "Docker Compose configuration is invalid."
}

Write-Host "Building and starting PostgreSQL, C# API and frontend..." -ForegroundColor Cyan
docker compose up -d --build
if ($LASTEXITCODE -ne 0) {
    Write-Host "Docker Compose build/start failed. See the build error above." -ForegroundColor Red
    throw "Docker Compose failed before containers were started."
}

Write-Host "Waiting for the C# API..." -ForegroundColor Cyan
$apiReady = $false
for ($i = 1; $i -le 60; $i++) {
    try {
        $health = Invoke-RestMethod "http://localhost:8080/api/health" -TimeoutSec 3
        if ($health.database) {
            $apiReady = $true
            break
        }
    } catch {
    }

    $backendState = $null
    $backendId = docker compose ps -q backend 2>$null
    if ($LASTEXITCODE -eq 0 -and $backendId) {
        $backendState = docker inspect -f "{{.State.Status}}" $backendId 2>$null
    }
    if ($backendState -eq "exited" -or $backendState -eq "dead") {
        Write-Host "Backend container stopped during startup." -ForegroundColor Red
        docker compose logs backend --tail 120
        throw "C# backend failed to start."
    }

    Start-Sleep -Seconds 2
}

if (-not $apiReady) {
    Write-Host "API did not become ready in time." -ForegroundColor Red
    docker compose ps
    docker compose logs backend --tail 120
    throw "API startup timeout."
}

Write-Host "Waiting for the frontend..." -ForegroundColor Cyan
$uiReady = $false
for ($i = 1; $i -le 30; $i++) {
    try {
        $response = Invoke-WebRequest "http://localhost:8088" -TimeoutSec 3 -UseBasicParsing
        if ($response.StatusCode -eq 200) {
            $uiReady = $true
            break
        }
    } catch {
    }
    Start-Sleep -Seconds 2
}

if (-not $uiReady) {
    docker compose logs frontend --tail 80
    throw "Frontend startup timeout."
}

Write-Host ""
Write-Host "PROSTOR is ready." -ForegroundColor Green
Write-Host "UI:  http://localhost:8088" -ForegroundColor Green
Write-Host "API: http://localhost:8080/api/health" -ForegroundColor White
