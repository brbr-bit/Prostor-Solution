using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dapper;
using Prostor.Api.Infrastructure;
using Prostor.Api.Models;

namespace Prostor.Api.Services;

public sealed class ConstructorAssistantService(
    Database database,
    TemplateService templates,
    QualityService quality,
    CostEstimationService costs,
    CatalogService catalog,
    OllamaClient ollama)
{
    public async Task<ConstructorAssistantResponse> ApplyAsync(
        ConstructorAssistantRequest request,
        CancellationToken ct = default)
    {
        var template = await templates.GetAsync(request.TemplateId, ct)
                       ?? throw new KeyNotFoundException("Шаблон ТЗ не найден.");

        var original = request.Payload.DeepClone().AsObject();
        var updated = request.Payload.DeepClone().AsObject();
        var fields = GetFields(template);
        var modelUsed = false;

        // 1. Deterministic edits of template fields and service catalog.
        ApplyDeterministic(request.Message, fields, updated);
        var catalogHints = await catalog.SearchAsync(request.Message, 8, ct);
        ApplyCatalogServices(request.Message, updated, catalogHints);

        // 2. Roll back invalid deterministic field edits
        foreach (var key in fields.Keys)
        {
            if (!Same(original[key], updated[key]) && !ValidValue(fields[key].Field, updated[key]))
            {
                updated[key] = original[key]?.DeepClone();
            }
        }

        // 3. Запрос к AI
        var prompt = BuildPrompt(request.Message, fields, updated, catalogHints);
        var model = await ollama.JsonAsync(
            "Ты редактор текущего технического задания в системе ПРОСТОР. Не создавай документ заново. Меняй только поля, явно затронутые запросом пользователя. Значения select/multiselect выбирай только из разрешённых вариантов. Каталожные услуги уже подбираются приложением детерминированно, поэтому не выдумывай новые названия. Ответ: {\"changes\":{\"field_key\": value},\"answer\":\"краткое объяснение по-русски\"}. Если запрос относится к услуге, можешь объяснить выбранную позицию из КАНДИДАТОВ КАТАЛОГА.",
            prompt, ct);

        string? modelAnswer = null;
        if (model is not null)
        {
            modelUsed = true;
            modelAnswer = model["answer"]?.GetValue<string>();
            if (model["changes"] is JsonObject patches)
            {
                foreach (var p in patches)
                {
                    if (fields.ContainsKey(p.Key) && ValidValue(fields[p.Key].Field, p.Value))
                        updated[p.Key] = p.Value?.DeepClone();
                }
            }
        }

        // 4. Формирование списка изменений
        var changes = new List<AssistantChange>();
        foreach (var (key, meta) in fields)
        {
            if (Same(original[key], updated[key])) continue;
            changes.Add(new AssistantChange(key, meta.Label,
                original[key]?.DeepClone(),
                updated[key]?.DeepClone()));
        }
        if (!Same(original["services"], updated["services"]))
            changes.Add(new AssistantChange("services", "Состав услуг", original["services"]?.DeepClone(), updated["services"]?.DeepClone()));

        // 5. Валидация и расчёт стоимости
        var validation = quality.Validate(template, updated);
        var estimate = await costs.EstimateAsync(request.TemplateId, updated, request.DraftId, ct);

        // 6. Формирование ответа
        var answer = modelAnswer;
        if (string.IsNullOrWhiteSpace(answer))
        {
            answer = changes.Count == 0
                ? catalogHints.Count > 0
                    ? "Нашёл подходящие позиции каталога, но команда изменения не распознана. Напишите, например: «добавь " + catalogHints[0].Name + "»."
                    : "Не удалось определить изменение. Можно указать поле и значение или написать название нужной услуги/операции из каталога."
                : "Изменил текущее ТЗ: " + string.Join("; ", changes.Select(x => x.Label).Distinct()) +
                  ". Остальные заполненные данные сохранены.";
        }

        // 7. Сохранение в БД (раздельные INSERT-ы)
        if (Guid.TryParse(request.DraftId, out var draftGuid))
        {
            await using var conn = database.OpenConnection();
            await conn.OpenAsync(ct);

            var userMsgId = Guid.NewGuid();
            var assistantMsgId = Guid.NewGuid();
            var changesJson = JsonSerializer.Serialize(changes);

            await conn.ExecuteAsync(new CommandDefinition(
                "INSERT INTO constructor_ai_messages(id, draft_id, user_id, role, body, changes) VALUES(@id, @draft, @user, 'user', @body, '[]'::jsonb)",
                new { id = userMsgId, draft = draftGuid, user = request.UserId, body = request.Message },
                cancellationToken: ct));

            await conn.ExecuteAsync(new CommandDefinition(
                "INSERT INTO constructor_ai_messages(id, draft_id, user_id, role, body, changes) VALUES(@id, @draft, @user, 'assistant', @body, @changes::jsonb)",
                new { id = assistantMsgId, draft = draftGuid, user = request.UserId, body = answer, changes = changesJson },
                cancellationToken: ct));
        }

        return new ConstructorAssistantResponse(answer!, updated, changes, validation, estimate, modelUsed);
    }

    public async Task<List<dynamic>> HistoryAsync(string draftId, CancellationToken ct = default)
    {
        if (!Guid.TryParse(draftId, out var id)) return [];
        await using var conn = database.OpenConnection();
        await conn.OpenAsync(ct);
        return (await conn.QueryAsync(new CommandDefinition(
            "SELECT id, role, body, changes, created_at FROM constructor_ai_messages WHERE draft_id = @id ORDER BY created_at",
            new { id },
            cancellationToken: ct))).ToList();
    }

    private static Dictionary<string, (JsonObject Field, string Label)> GetFields(JsonObject template)
    {
        var result = new Dictionary<string, (JsonObject, string)>(StringComparer.OrdinalIgnoreCase);
        var sections = template["sections"]?.AsArray();
        if (sections is not null)
        {
            foreach (var section in sections.OfType<JsonObject>())
            {
                var fields = section["fields"]?.AsArray();
                if (fields is null) continue;
                foreach (var field in fields.OfType<JsonObject>())
                {
                    var key = Text(field["key"]);
                    if (!string.IsNullOrWhiteSpace(key))
                        result[key] = (field, Text(field["label"]));
                }
            }
        }
        return result;
    }

    private static string BuildPrompt(
        string message,
        Dictionary<string, (JsonObject Field, string Label)> fields,
        JsonObject current,
        IReadOnlyList<CatalogEntry> catalogHints)
    {
        var allowed = fields.Select(x => new
        {
            key = x.Key,
            label = x.Value.Label,
            type = Text(x.Value.Field["type"]),
            options = x.Value.Field["options"]
        });
        var hints = catalogHints.Take(5).Select(x => new { x.CatalogId, x.ProductId, x.Name, type = CatalogService.KindLabel(x.Kind), x.ProductName, percent = Math.Round(x.Score * 100m) });
        return $"ЗАПРОС ПОЛЬЗОВАТЕЛЯ: {message}\n" +
               $"РАЗРЕШЁННЫЕ ПОЛЯ: {JsonSerializer.Serialize(allowed)}\n" +
               $"КАНДИДАТЫ КАТАЛОГА: {JsonSerializer.Serialize(hints)}\n" +
               $"ТЕКУЩЕЕ ТЗ: {current.ToJsonString()}";
    }

    private static void ApplyCatalogServices(string message, JsonObject target, IReadOnlyList<CatalogEntry> candidates)
    {
        if (candidates.Count == 0) return;
        var q = message.ToLowerInvariant();
        var remove = new[] { "убери", "удали", "исключи", "без " }.Any(q.Contains);
        var add = new[] { "добав", "включ", "нуж", "треб", "провести", "выполнить", "сделать" }.Any(q.Contains);
        if (!add && !remove) return;

        var services = target["services"] as JsonArray ?? new JsonArray();
        if (remove)
        {
            var best = candidates.First();
            for (var i = services.Count - 1; i >= 0; i--)
            {
                if (services[i] is not JsonObject item) continue;
                var catalogId = Text(item["catalog_id"]);
                var name = Text(item["name"]);
                if (catalogId == best.CatalogId || name.Contains(best.Name, StringComparison.OrdinalIgnoreCase) || best.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
                    services.RemoveAt(i);
            }
            target["services"] = services;
            return;
        }

        var selected = candidates.Where(x => x.Score >= .22m).Take(q.Contains("несколько") ? 3 : 1).ToList();
        if (selected.Count == 0) selected.Add(candidates[0]);
        foreach (var item in selected)
        {
            if (services.OfType<JsonObject>().Any(x => Text(x["catalog_id"]) == item.CatalogId)) continue;
            services.Add(new JsonObject
            {
                ["catalog_id"] = item.CatalogId,
                ["product_id"] = item.ProductId,
                ["name"] = item.Name,
                ["kind"] = item.Kind,
                ["parent_name"] = item.ProductName,
                ["unit"] = item.Unit,
                ["unit_price"] = item.UnitPrice,
                ["quantity"] = 1,
                ["parameters"] = new JsonObject()
            });
        }
        target["services"] = services;
    }

    private static void ApplyDeterministic(
        string message,
        Dictionary<string, (JsonObject Field, string Label)> fields,
        JsonObject target)
    {
        var q = message.Trim();
        var lower = q.ToLowerInvariant();

        // 1. Попытка явного присвоения по метке поля
        foreach (var (key, meta) in fields)
        {
            var label = meta.Label.ToLowerInvariant();
            if (label.Length < 4) continue;
            var index = lower.IndexOf(label, StringComparison.OrdinalIgnoreCase);
            if (index >= 0)
            {
                var tail = q[(index + meta.Label.Length)..].Trim(' ', ':', '—', '-', '=');
                if (!string.IsNullOrWhiteSpace(tail))
                    TryAssign(target, key, meta.Field, tail);
            }
        }

        // 2. Логические флаги
        SetBool("requires_3d_model",
            ["3d", "3д", "трехмер", "трёхмер"],
            ["убери", "без", "отключ", "не нужна", "не нужен"]);

        SetBool("requires_2d_model",
            ["2d", "2д", "двумер"],
            ["убери", "без", "отключ"]);

        SetBool("gkz_required",
            ["гкз"],
            ["без гкз", "убери гкз", "не нужна гкз"]);

        SetBool("pickup_required",
            ["забор", "доставк", "забрать образ"],
            ["без доставки", "без забора", "убери достав"]);

        SetBool("high_viscosity",
            ["высокая вязк", "высоковяз"],
            ["не высоковяз", "обычная вязк"]);

        // 3. Числовые поля
        ExtractNumber("sample_count", ["образц", "проб"]);
        ExtractMoney("planned_amount");

        // 4. Даты (исправлено: end_date выставляется только при явном указании)
        ExtractDates();

        // 5. Название объекта
        if (fields.ContainsKey("object_name"))
        {
            var m = Regex.Match(q,
                @"(?:объект|месторождение)\s*[:—-]?\s*[«""]?([^,;.\n""]+)",
                RegexOptions.IgnoreCase);
            if (m.Success)
                target["object_name"] = m.Groups[1].Value.Trim(' ', '»', '«');
        }

        // 6. Добавление этапа (с проверкой допустимости)
        if (fields.ContainsKey("selected_stages"))
        {
            var add = Regex.Match(q,
                @"добав(?:ь|ить)\s+(?:этап\s+)?[«""]?([^;.\n""]+)",
                RegexOptions.IgnoreCase);
            if (add.Success && !lower.Contains("3d") && !lower.Contains("3д"))
            {
                var value = add.Groups[1].Value.Trim(' ', '»', '«');
                if (value.Length > 2)
                {
                    var field = fields["selected_stages"].Field;
                    var options = field["options"] as JsonArray;
                    // Если опции заданы – проверяем, что значение допустимо
                    if (options is null || options.Select(Text).Contains(value, StringComparer.OrdinalIgnoreCase))
                    {
                        var arr = target["selected_stages"] as JsonArray ?? new JsonArray();
                        if (!arr.Select(Text).Contains(value, StringComparer.OrdinalIgnoreCase))
                            arr.Add(value);
                        target["selected_stages"] = arr;
                    }
                }
            }
        }

        // Локальные функции
        void SetBool(string key, string[] positive, string[] negative)
        {
            if (!fields.ContainsKey(key) || !positive.Any(x => lower.Contains(x))) return;
            target[key] = !negative.Any(x => lower.Contains(x));
        }

        void ExtractNumber(string key, string[] context)
        {
            if (!fields.ContainsKey(key) || !context.Any(x => lower.Contains(x))) return;
            var m = Regex.Match(q, @"\b(\d{1,6})\b");
            if (m.Success && int.TryParse(m.Value, out var n))
                target[key] = n;
        }

        void ExtractMoney(string key)
        {
            if (!fields.ContainsKey(key) || !Regex.IsMatch(lower, @"сумм|стоим|бюджет")) return;
            var m = Regex.Match(lower, @"(\d+(?:[\s.,]\d+)*)\s*(млн|тыс)?");
            if (!m.Success) return;
            var raw = Regex.Replace(m.Groups[1].Value, @"[\s,]", "").Replace('.', ',');
            if (!decimal.TryParse(raw, NumberStyles.Any, CultureInfo.GetCultureInfo("ru-RU"), out var v)) return;
            if (m.Groups[2].Value == "млн") v *= 1_000_000;
            else if (m.Groups[2].Value == "тыс") v *= 1_000;
            target[key] = v;
        }

        void ExtractDates()
        {
            var dates = Regex.Matches(q, @"\b(20\d{2})-(\d{2})-(\d{2})\b")
                .Select(x => x.Value)
                .ToList();

            if (dates.Count > 0 && fields.ContainsKey("start_date") &&
                (lower.Contains("с ") || lower.Contains("начал")))
            {
                target["start_date"] = dates[0];
            }

            if (fields.ContainsKey("end_date"))
            {
                if (dates.Count > 1)
                {
                    // Если указано две даты – вторая идёт как конец
                    target["end_date"] = dates[1];
                }
                else if (dates.Count == 1 && (lower.Contains("до ") || lower.Contains("срок")))
                {
                    // Если одна дата и есть указание на окончание
                    target["end_date"] = dates[0];
                }
            }
        }
    }

    private static void TryAssign(JsonObject target, string key, JsonObject field, string tail)
    {
        var type = Text(field["type"]);
        if (type == "boolean")
        {
            if (Regex.IsMatch(tail, @"^(да|нужно|требуется|true)", RegexOptions.IgnoreCase))
                target[key] = true;
            else if (Regex.IsMatch(tail, @"^(нет|не нужно|false)", RegexOptions.IgnoreCase))
                target[key] = false;
        }
        else if (type == "number" &&
                 decimal.TryParse(Regex.Replace(tail, @"[^0-9,.]", ""),
                     NumberStyles.Any,
                     CultureInfo.GetCultureInfo("ru-RU"),
                     out var d))
        {
            target[key] = d;
        }
        else if (type is "multiselect" or "stage_select")
        {
            var values = tail.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            target[key] = new JsonArray(values.Select(x => (JsonNode?)x).ToArray());
        }
        else
        {
            target[key] = tail.Trim();
        }
    }

    private static bool ValidValue(JsonObject field, JsonNode? value)
    {
        if (value is null) return true;
        var type = Text(field["type"]);
        var options = field["options"] as JsonArray;
        if (options is null || options.Count == 0) return true;
        var allowed = options.Select(Text).ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (type == "select")
            return allowed.Contains(Text(value));
        if (type == "multiselect")
            return value is JsonArray a && a.Select(Text).All(allowed.Contains);
        return true;
    }

    private static bool Same(JsonNode? a, JsonNode? b) =>
        JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b);

    private static string Text(JsonNode? n) =>
        n is JsonValue v && v.TryGetValue<string>(out var s) ? s ?? "" : n?.ToJsonString().Trim('"') ?? "";
}
