#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."

command -v docker >/dev/null 2>&1 || { echo "Docker was not found."; exit 1; }
docker info >/dev/null 2>&1 || { echo "Docker engine is not running."; exit 1; }
[ -f .env ] || cp .env.example .env

docker compose config >/dev/null
docker compose up -d --build

echo "Waiting for API..."
for _ in $(seq 1 60); do
  if curl -fsS http://localhost:8080/api/health >/dev/null 2>&1; then
    echo "PROSTOR is ready: http://localhost:8088"
    exit 0
  fi
  sleep 2
done

docker compose logs backend --tail 120
echo "API startup timeout."
exit 1
