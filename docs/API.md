# API ПРОСТОР

Базовый адрес локального API: `http://localhost:8080`.

Основные методы:

- `GET /api/health` — состояние API, БД и локальной ИИ-модели;
- `GET /api/users` — демонстрационные профили;
- `GET /api/catalog/companies` — компании;
- `GET /api/catalog/products` — продукты;
- `POST /api/agent/query` — интеллектуальный поиск;
- `GET /api/templates` — список шаблонов;
- `GET /api/templates/{id}` — схема шаблона;
- `GET /api/templates/{id}/source` — исходный DOCX-образец выбранного типа ТЗ;
- `POST /api/tz/validate` — проверка готовности ТЗ;
- `POST /api/tz/cost-estimate` — предварительная оценка стоимости;
- `POST /api/constructor/assistant` — изменение текущего ТЗ по запросу;
- `GET/POST/PUT/DELETE /api/drafts...` — работа с ТЗ;
- `GET/POST /api/drafts/{id}/messages` — обсуждение;
- `GET /api/drafts/{id}/history` — история версий;
- `GET /api/drafts/{id}/package` — пакет документов;
- `POST /api/export/docx` и `POST /api/export/pdf` — экспорт;
- `GET /api/analytics/summary` — аналитика администратора;
- `GET /api/admin/audit` — журнал действий.

Пользовательские запросы и ответы сериализуются в `snake_case`, чтобы сохранить совместимость существующего интерфейса и структуры полей ТЗ.

## Объяснимый подбор подрядчика

Ответ `POST /api/agent/query` содержит:

- `top_contractor` — компания с наибольшим итоговым баллом;
- `contractor_explanation` — текстовое объяснение выбора;
- для каждой компании в `companies`: `contract_count`, `historical_work_count`, `rating`, `score` и `reason`.

Итоговый балл подрядчика рассчитывается как 50% нормализованного рейтинга компании, 30% относительного количества договоров по найденному виду работ и 20% относительного количества исторических работ из загруженной выгрузки. Значение используется для ранжирования и не означает автоматического назначения исполнителя.


## Экспорт версии 6

`GET /api/drafts/{id}/package?user_id=...` возвращает ZIP как бинарное тело ответа. Основной DOCX внутри пакета создаётся на базе `source_file` выбранного шаблона, а не с пустого документа. В пакет также включается копия исходного образца.
