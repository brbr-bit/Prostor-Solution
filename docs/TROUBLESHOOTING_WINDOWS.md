# Диагностика на Windows

## Сайт не открывается

```powershell
docker compose ps
docker compose logs backend --tail 100
docker compose logs frontend --tail 100
```

Также можно запустить `scripts\doctor.ps1`.

## ИИ-помощник работает в резервном режиме

Проверьте локальную модель:

```powershell
Invoke-RestMethod http://localhost:11434/api/tags
```

Если Ollama установлена, но контейнер не может к ней обратиться, выполните `scripts\configure_ollama_windows.ps1`, полностью перезапустите Ollama и затем пересоберите контейнеры.

Отсутствие локальной модели не блокирует БД, ручной конструктор, проверку готовности, стоимость и сохранение ТЗ.

## Нужна чистая БД

```powershell
.\scripts\reset.ps1
```
