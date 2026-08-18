using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Prostor.Api.Models;

namespace Prostor.Api.Services;

public sealed class QualityService
{
    public ValidationResult Validate(JsonObject template, JsonObject payload)
    {
        var risks = new List<Risk>();
        var recommendations = new List<string>();
        var fieldStatus = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        decimal score = 0, total = 0;

        foreach (var sectionNode in template["sections"]?.AsArray() ?? [])
        {
            if (sectionNode is not JsonObject section) continue;
            var weight = Decimal(section["weight"]);
            total += weight;
            var fields = (section["fields"]?.AsArray() ?? [])
                .OfType<JsonObject>()
                .Where(f => IsVisible(f, payload))
                .ToList();
            var required = fields.Where(f => Bool(f["required"])).ToList();
            if (required.Count == 0) { score += weight; continue; }
            var complete = 0;
            foreach (var field in required)
            {
                var key = Text(field["key"]);
                if (string.IsNullOrWhiteSpace(key)) continue;
                if (Filled(payload[key])) { complete++; fieldStatus[key] = "ok"; }
                else fieldStatus[key] = "missing";
            }
            score += weight * complete / Math.Max(1, required.Count);
        }

        foreach (var ruleNode in template["rules"]?.AsArray() ?? [])
        {
            if (ruleNode is not JsonObject rule) continue;
            var kind = Text(rule["kind"]);
            var violated = false;
            switch (kind)
            {
                case "required":
                    violated = !Filled(payload[Text(rule["field"])]); break;
                case "date_order":
                    var start = Text(payload[Text(rule["start"])]); var end = Text(payload[Text(rule["end"])]);
                    if (!string.IsNullOrWhiteSpace(start) && !string.IsNullOrWhiteSpace(end))
                        violated = !DateOnly.TryParse(start, CultureInfo.InvariantCulture, DateTimeStyles.None, out var s)
                            || !DateOnly.TryParse(end, CultureInfo.InvariantCulture, DateTimeStyles.None, out var e) || e <= s;
                    break;
                case "required_any":
                    violated = !AnyValue(payload[Text(rule["field"])], rule["values"]); break;
                case "boolean_requires_any":
                    if (Bool(payload[Text(rule["flag"])])) violated = !AnyValue(payload[Text(rule["field"])], rule["values"]);
                    break;
                case "contains_requires":
                    var selected = Values(payload[Text(rule["field"])]);
                    var contains = Text(rule["contains"]);
                    if (selected.Any(v => v.Contains(contains, StringComparison.OrdinalIgnoreCase)))
                    {
                        var source = Values(payload["source_data"]);
                        violated = !Values(rule["required_any"]).Any(req => source.Contains(req, StringComparer.OrdinalIgnoreCase));
                    }
                    break;
                case "recommended_stage":
                    var stages = Values(payload["selected_stages"]);
                    var needed = Text(rule["contains"]);
                    violated = !stages.Any(v => v.Contains(needed, StringComparison.OrdinalIgnoreCase));
                    break;
            }
            if (!violated) continue;
            var severity = Text(rule["severity"]); if (string.IsNullOrWhiteSpace(severity)) severity = "medium";
            var message = Text(rule["message"]); if (string.IsNullOrWhiteSpace(message)) message = "Требуется уточнение.";
            risks.Add(new Risk(Text(rule["id"]), severity, message)); recommendations.Add(message);
            score -= severity switch { "blocker" => 12, "high" => 8, "medium" => 4, "low" => 2, _ => 3 };
        }

        var readiness = (int)Math.Round(Math.Clamp(score / Math.Max(total, 1) * 100, 0, 100), MidpointRounding.AwayFromZero);
        var hasAmount = (template["sections"]?.AsArray() ?? []).OfType<JsonObject>()
            .SelectMany(x => x["fields"]?.AsArray().OfType<JsonObject>() ?? [])
            .Any(f => Text(f["key"]) == "planned_amount");
        if (hasAmount && !Filled(payload["planned_amount"]))
        {
            risks.Add(new Risk("PLAN-AMOUNT", "high", "Не указана плановая сумма заявки."));
            recommendations.Add("Укажите плановую сумму или примените ориентировочную оценку стоимости.");
            readiness = Math.Max(0, readiness - 8);
        }
        if (readiness < 100 && recommendations.Count == 0) recommendations.Add("Заполните обязательные поля, чтобы повысить готовность ТЗ.");
        if (readiness >= 90 && !risks.Any(r => r.Severity is "blocker" or "high")) recommendations.Add("ТЗ близко к готовности. Проверьте календарный план и стоимость перед отправкой подрядчику.");
        return new ValidationResult(readiness, risks, recommendations.Distinct().ToList(), fieldStatus);
    }

    private static bool IsVisible(JsonObject field, JsonObject payload)
    {
        if (field["show_if"] is not JsonObject cond) return true;
        var actual = payload[Text(cond["field"])];
        if (cond.ContainsKey("equals")) return JsonEqual(actual, cond["equals"]);
        if (cond.ContainsKey("contains")) return Values(actual).Contains(Text(cond["contains"]), StringComparer.OrdinalIgnoreCase);
        return true;
    }
    private static bool Filled(JsonNode? n) => n switch
    {
        null => false,
        JsonValue v when v.TryGetValue<string>(out var s) => !string.IsNullOrWhiteSpace(s),
        JsonArray a => a.Count > 0,
        JsonObject o => o.Count > 0,
        _ => true
    };
    private static bool Bool(JsonNode? n) => n is JsonValue v && ((v.TryGetValue<bool>(out var b) && b) || (v.TryGetValue<string>(out var s) && bool.TryParse(s, out b) && b));
    private static decimal Decimal(JsonNode? n)
    {
        if (n is not JsonValue v) return 0;
        if (v.TryGetValue<decimal>(out var d)) return d;
        if (v.TryGetValue<double>(out var x)) return (decimal)x;
        if (v.TryGetValue<int>(out var i)) return i;
        return 0;
    }
    private static string Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s ?? "" : n?.ToJsonString().Trim('"') ?? "";
    private static List<string> Values(JsonNode? n) => n is JsonArray a ? a.Select(Text).Where(x => !string.IsNullOrWhiteSpace(x)).ToList() : Filled(n) ? [Text(n)] : [];
    private static bool AnyValue(JsonNode? actual, JsonNode? expected) { var a = Values(actual); return Values(expected).Any(x => a.Contains(x, StringComparer.OrdinalIgnoreCase)); }
    private static bool JsonEqual(JsonNode? a, JsonNode? b) => JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b);
}
