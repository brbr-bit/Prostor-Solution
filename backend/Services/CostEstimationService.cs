using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Prostor.Api.Infrastructure;
using Prostor.Api.Models;

namespace Prostor.Api.Services;

public sealed class CostEstimationService
{
    private readonly Database _database;
    private readonly JsonObject _rates;
    public CostEstimationService(Database database, IConfiguration configuration)
    {
        _database = database;
        var dataDir = configuration["DATA_DIR"] ?? Environment.GetEnvironmentVariable("DATA_DIR") ?? "/app/data";
        _rates = JsonNode.Parse(File.ReadAllText(Path.Combine(dataDir, "market", "market_rates.json")))!.AsObject();
    }

    public async Task<CostEstimate> EstimateAsync(string templateId, JsonObject payload, string? draftId = null, CancellationToken ct = default)
    {
        var lines = new List<CostLine>();
        var factors = new List<CostFactor>();
        var templateBase = Money(_rates["template_base"]?[templateId]);
        if (templateBase <= 0) templateBase = 1500000;

        var serviceItems = ServiceItems(payload["services"]);

        // Базовая стоимость выбранного типа ТЗ всегда остаётся частью расчёта.
        // Дополнительные услуги добавляются к ней, а не заменяют её.
        lines.Add(new CostLine("Базовый комплекс по типу ТЗ", "комплекс", 1, templateBase, templateBase, "Базовая стоимость выбранного типа ТЗ."));

        foreach (var service in serviceItems)
        {
            var qty = service.Quantity <= 0 ? 1 : service.Quantity;
            var unitPrice = service.UnitPrice > 0 ? service.UnitPrice : InferServicePrice(service.Name, service.Kind, service.Unit);
            var amount = Round(qty * unitPrice);
            lines.Add(new CostLine(service.Name, string.IsNullOrWhiteSpace(service.Unit) ? "ед." : service.Unit!, qty, unitPrice, amount, CatalogService.KindLabel(service.Kind)));
        }

        var subtotal = lines.Sum(x => x.Amount);

        var stages = Values(payload["selected_stages"]);
        if (stages.Count > 4)
        {
            var extra = stages.Count - 4; var add = subtotal * Rate("each_extra_stage") * extra;
            factors.Add(new CostFactor("Дополнительные этапы", Rate("each_extra_stage") * extra, add, $"Сверх базовых четырёх этапов: {extra}."));
        }
        AddBool("requires_2d_model", "Построение 2D-модели", "2D-модель увеличивает объём подготовки и интерпретации.");
        AddBool("requires_3d_model", "Построение 3D-модели", "3D-моделирование требует дополнительной подготовки данных и расчётов.");
        AddBool("gkz_required", "Подготовка к ГКЗ", "Учтена дополнительная подготовка материалов к государственной экспертизе.");
        AddBool("ckr_required", "Подготовка к защите в ЦКР", "Учтена подготовка материалов и сопровождение согласования в ЦКР Роснедр.", "state_expertise");
        AddBoolAny(new[]{"state_expertise","state_expertise_required"}, "Государственная экспертиза", "Учтены требования к комплектности материалов для экспертизы.", "state_expertise");
        AddBoolAny(new[]{"economic_evaluation","economic_evaluation_required"}, "Экономическая оценка", "Добавлен экономический блок и расчёт показателей.", "economic_evaluation");
        AddBoolAny(new[]{"requires_gm","requires_gdm","geomech_model","sector_model"}, "Расширенное моделирование", "Выбранный тип ТЗ включает дополнительное геологическое, гидродинамическое или геомеханическое моделирование.", "requires_3d_model");
        AddBool("capex_required", "Расчёт капитальных затрат", "Дополнительный стоимостной блок.", "capex_or_opex");
        AddBool("opex_required", "Расчёт эксплуатационных затрат", "Дополнительный стоимостной блок.", "capex_or_opex");
        AddBoolAny(new[]{"site_visit","site_visit_required"}, "Выезд на объект", "Выездная работа и организационные расходы.", "site_visit");
        AddBool("field_support_required", "Полевое сопровождение", "Учитывается присутствие специалистов на объекте.", "field_support");
        AddBool("high_viscosity", "Высокая вязкость флюида", "Усложнение лабораторной подготовки и исследований.", "high_viscosity");
        AddBool("pickup_required", "Забор и доставка образцов", "Логистика и оформление передачи образцов.", "pickup_required");
        if (ContainsAny(payload, "location", "аркти", "ямал", "песцов", "север") || ContainsAny(payload, "object_name", "аркти", "ямал", "песцов", "север")) Add("Арктические/северные условия", "arctic_region", "Повышенная логистическая и организационная сложность.");

        var start = Date(payload["start_date"]); var end = Date(payload["end_date"]);
        if (start.HasValue && end.HasValue && end > start)
        {
            var days = (end.Value.DayNumber - start.Value.DayNumber);
            if (days <= 30) Add("Сжатый срок", "urgency_high", $"Срок выполнения {days} дн.");
            else if (days <= 60) Add("Ускоренный срок", "urgency_medium", $"Срок выполнения {days} дн.");
        }
        if (Values(payload["source_data"]).Count == 0) Add("Неполные исходные данные", "incomplete_source_data", "Потребуется дополнительный сбор и подготовка исходных материалов.");

        var factorTotal = factors.Sum(x => x.Amount);
        var expected = Round(subtotal + factorTotal);
        var min = Round(expected * 0.85m); var max = Round(expected * 1.25m);
        var sources = (_rates["market_references"]?.AsArray() ?? []).OfType<JsonObject>().Select(x => new MarketReference(
            Text(x["title"]), Text(x["source"]), Text(x["url"]), NullableMoney(x["amount"]), Text(x["note"]))).ToList();
        var result = new CostEstimate(min, expected, max, lines, factors, sources,
            Text(_rates["disclaimer"]), "Каталог работ ПРОСТОР + открытые российские рыночные ориентиры + коэффициенты сложности. Оценка предназначена для планирования и требует коммерческого подтверждения подрядчиком.");

        if (Guid.TryParse(draftId, out var draftGuid))
        {
            await using var conn = _database.OpenConnection(); await conn.OpenAsync(ct);
            await conn.ExecuteAsync(new CommandDefinition("INSERT INTO cost_estimates(id,draft_id,template_id,amount_min,amount_expected,amount_max,breakdown) VALUES(@id,@draft,@template,@min,@expected,@max,@breakdown::jsonb)", new { id = Guid.NewGuid(), draft = draftGuid, template = templateId, min, expected, max, breakdown = JsonSerializer.Serialize(result) }, cancellationToken: ct));
        }
        return result;

        void AddBool(string field, string name, string reason, string? factor = null) { if (True(payload[field])) Add(name, factor ?? FieldFactor(field), reason); }
        void AddBoolAny(IEnumerable<string> fields, string name, string reason, string factor) { if (fields.Any(field => True(payload[field]))) Add(name, factor, reason); }
        void Add(string name, string factor, string reason) { var coeff = Rate(factor); if (coeff <= 0) return; factors.Add(new CostFactor(name, coeff, Round(subtotal * coeff), reason)); }
    }


    private sealed record SelectedService(string Name, string Kind, string? Unit, decimal Quantity, decimal UnitPrice);

    private static List<SelectedService> ServiceItems(JsonNode? node)
    {
        var result = new List<SelectedService>();
        if (node is not JsonArray array) return result;
        foreach (var item in array.OfType<JsonObject>())
        {
            var name = Text(item["name"]);
            if (string.IsNullOrWhiteSpace(name)) continue;
            var kind = Text(item["kind"]);
            var unit = Text(item["unit"]);
            var quantity = Money(item["quantity"]);
            if (quantity <= 0) quantity = 1;
            var unitPrice = Money(item["unit_price"]);
            result.Add(new SelectedService(name, string.IsNullOrWhiteSpace(kind) ? "product" : kind, string.IsNullOrWhiteSpace(unit) ? null : unit, quantity, unitPrice));
        }
        return result;
    }

    private static decimal InferServicePrice(string name, string kind, string? unit)
    {
        var price = CatalogService.EstimateUnitPrice(kind, name, name, unit) ?? 0m;
        return price <= 0 ? 45000m : price;
    }

    private decimal Rate(string key) => Money(_rates["factors"]?[key]);
    private static string FieldFactor(string field) => field switch { "requires_2d_model" => "requires_2d_model", "requires_3d_model" => "requires_3d_model", "gkz_required" => "gkz_required", "state_expertise_required" => "state_expertise", "economic_evaluation_required" => "economic_evaluation", _ => field };
    private static decimal Money(JsonNode? n) => n is JsonValue v && v.TryGetValue<decimal>(out var d) ? d : n is JsonValue v2 && v2.TryGetValue<double>(out var x) ? (decimal)x : 0;
    private static decimal? NullableMoney(JsonNode? n) { var d = Money(n); return d == 0 ? null : d; }
    private static int Number(JsonNode? n) { if (n is JsonValue v && v.TryGetValue<int>(out var i)) return i; if (n is JsonValue v2 && v2.TryGetValue<decimal>(out var d)) return (int)d; if (int.TryParse(Text(n), out i)) return i; return 0; }
    private static bool True(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    private static string Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s ?? "" : n?.ToJsonString().Trim('"') ?? "";
    private static List<string> Values(JsonNode? n) => n is JsonArray a ? a.Select(Text).Where(x => !string.IsNullOrWhiteSpace(x)).ToList() : [];
    private static DateOnly? Date(JsonNode? n) => DateOnly.TryParse(Text(n), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    private static bool ContainsAny(JsonObject p, string field, params string[] words) { var s = Text(p[field]); return words.Any(x => s.Contains(x, StringComparison.OrdinalIgnoreCase)); }
    private static decimal Round(decimal d) => Math.Round(d / 1000m, MidpointRounding.AwayFromZero) * 1000m;
}
