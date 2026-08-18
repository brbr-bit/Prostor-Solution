# Запуск ПРОСТОР на Windows

## Требования

- Docker Desktop;
- Ollama — только для полноценного режима ИИ-помощника.

Отдельно устанавливать .NET, PostgreSQL и Node.js для запуска через Docker не требуется.

## Запуск

```powershell
Set-ExecutionPolicy -Scope Process Bypass
.\scripts\configure_ollama_windows.ps1
.\scripts\start.ps1
```

Или двойным щелчком запустите `RUN_PROSTOR.cmd`.

Интерфейс откроется по адресу `http://localhost:8088`.

## Полный пересбор

```powershell
docker compose down
docker compose build --no-cache
docker compose up -d
```

## Полный сброс локальных данных

```powershell
.\scripts\reset.ps1
```

Команда удаляет Docker volume PostgreSQL и все локальные ТЗ. Исходные файлы в репозитории не удаляются.
