using Dapper;
using Prostor.Api.Infrastructure;
using System.Text;

namespace Prostor.Api.Services;

public sealed record CatalogEntry(
    string CatalogId,
    string ProductId,
    string Name,
    string Kind,
    string ProductName,
    string? Unit,
    decimal? UnitPrice,
    decimal Score,
    string Reason);

public sealed class CatalogService(Database database)
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "мне","нужен","нужна","нужно","нужны","для","найти","подбери","подобрать","добавь","добавить","включи","включить",
        "услугу","услуга","услуги","работу","работы","операцию","операции","расценку","расценки","пожалуйста","хочу","требуется",
        "подрядчик","подрядчика","исполнитель","исполнителя","какой","кто","может","надо","сделать","провести","выполнить","по"
    };

    public async Task<List<CatalogEntry>> SearchAsync(string query, int limit = 20, CancellationToken ct = default)
    {
        var q = (query ?? string.Empty).Trim();
        await using var conn = database.OpenConnection();
        await conn.OpenAsync(ct);
        var rows = (await conn.QueryAsync<dynamic>(new CommandDefinition("""
            SELECT 'product' kind, product_id catalog_id, product_id, product_name name, product_name, NULL::text unit
            FROM products
            UNION ALL
            SELECT 'operation' kind, operation_id catalog_id, product_id, operation_name name, product_name, NULL::text unit
            FROM product_operations
            UNION ALL
            SELECT 'rate' kind, product_id || ':' || price_id catalog_id, product_id, price_name name, product_name, measurement_name unit
            FROM product_prices
            WHERE price_name IS NOT NULL AND btrim(price_name) <> ''
            """, cancellationToken: ct))).ToList();

        var ranked = rows.Select(r =>
        {
            var name = (string?)r.name ?? string.Empty;
            var parent = (string?)r.product_name ?? name;
            var score = Score(name, parent, q);
            var kind = (string)r.kind;
            return new CatalogEntry(
                (string)r.catalog_id,
                (string)r.product_id,
                name,
                kind,
                parent,
                (string?)r.unit,
                EstimateUnitPrice(kind, name, parent, (string?)r.unit),
                score,
                Explain(kind, name, parent, score));
        })
        .Where(x => x.Score >= 0.08m || string.IsNullOrWhiteSpace(q))
        .GroupBy(x => new { x.Kind, x.ProductId, Key = Normalize(x.Name) })
        .Select(g => g.OrderByDescending(x => x.Score).First())
        .OrderByDescending(x => x.Score)
        .ThenBy(x => KindOrder(x.Kind))
        .ThenBy(x => x.Name)
        .Take(Math.Clamp(limit, 1, 100))
        .ToList();

        // Never return a dead end for a non-empty natural-language request.
        // If lexical confidence is weak, return the best deterministic candidates and label them accordingly.
        if (ranked.Count == 0 && rows.Count > 0 && !string.IsNullOrWhiteSpace(q))
        {
            ranked = rows.Select(r =>
            {
                var name = (string?)r.name ?? string.Empty;
                var parent = (string?)r.product_name ?? name;
                var kind = (string)r.kind;
                var score = Score(name, parent, q);
                return new CatalogEntry((string)r.catalog_id,(string)r.product_id,name,kind,parent,(string?)r.unit,EstimateUnitPrice(kind,name,parent,(string?)r.unit),score,Explain(kind,name,parent,score));
            })
            .OrderByDescending(x => x.Score)
            .Take(Math.Clamp(limit, 1, 100))
            .ToList();
        }
        return ranked;
    }

    public async Task<List<CatalogEntry>> ByProductAsync(string productId, int limit = 100, CancellationToken ct = default)
    {
        await using var conn = database.OpenConnection();
        await conn.OpenAsync(ct);
        var rows = (await conn.QueryAsync<dynamic>(new CommandDefinition("""
            SELECT 'product' kind, product_id catalog_id, product_id, product_name name, product_name, NULL::text unit FROM products WHERE product_id=@id
            UNION ALL
            SELECT 'operation' kind, operation_id catalog_id, product_id, operation_name name, product_name, NULL::text unit FROM product_operations WHERE product_id=@id
            UNION ALL
            SELECT 'rate' kind, product_id || ':' || price_id catalog_id, product_id, price_name name, product_name, measurement_name unit FROM product_prices WHERE product_id=@id AND price_name IS NOT NULL
            """, new { id = productId }, cancellationToken: ct))).ToList();
        return rows.Take(limit).Select(r => new CatalogEntry((string)r.catalog_id,(string)r.product_id,(string)r.name,(string)r.kind,(string)r.product_name,(string?)r.unit,EstimateUnitPrice((string)r.kind,(string)r.name,(string)r.product_name,(string?)r.unit),1m,Explain((string)r.kind,(string)r.name,(string)r.product_name,1m))).ToList();
    }


    public static decimal? EstimateUnitPrice(string kind, string name, string parent, string? unit)
    {
        var text = Normalize($"{name} {parent} {unit}");
        var u = Normalize(unit ?? string.Empty);

        if (u.Contains("чел час") || u.Contains("час")) return 6500m;
        if (u.Contains("чел день") || u.Contains("день")) return 50000m;
        if (text.Contains("pvt") || text.Contains("давлен") || text.Contains("насыщен") || text.Contains("вязк") || text.Contains("плотност")) return 180000m;
        if (text.Contains("керн") && text.Contains("фото")) return 30000m;
        if (text.Contains("керн") || text.Contains("порист") || text.Contains("проницаем")) return 65000m;
        if (text.Contains("шлиф") || text.Contains("thin section") || text.Contains("петрограф")) return 28000m;
        if (text.Contains("сейсм") || text.Contains("могт") || text.Contains("интерпретац") || text.Contains("геолог")) return 95000m;
        if (text.Contains("образ") || text.Contains("проб")) return 45000m;
        if (kind == "operation") return 50000m;
        if (kind == "rate") return 45000m;
        if (kind == "product") return 150000m;
        return null;
    }

    public static string KindLabel(string kind) => kind switch
    {
        "operation" => "Операция",
        "rate" => "Позиция расценки",
        _ => "Услуга"
    };

    private static int KindOrder(string kind) => kind switch { "product" => 0, "operation" => 1, "rate" => 2, _ => 3 };

    private static string Explain(string kind, string name, string parent, decimal score)
    {
        var confidence = score >= .70m ? "высокое" : score >= .40m ? "среднее" : "предварительное";
        var relation = kind == "product" || string.Equals(name, parent, StringComparison.OrdinalIgnoreCase) ? string.Empty : $" · относится к «{parent}»";
        return $"{KindLabel(kind)}{relation}; соответствие запросу {confidence}.";
    }

    private static decimal Score(string name, string parent, string query)
    {
        var q = Normalize(query);
        var n = Normalize(name);
        var p = Normalize(parent);
        if (string.IsNullOrWhiteSpace(q) || string.IsNullOrWhiteSpace(n)) return 0m;
        if (n == q) return 1m;
        if (q.Contains(n, StringComparison.Ordinal) && n.Length >= 4) return .98m;

        var qt = Tokens(q).Where(x => !StopWords.Contains(x)).ToArray();
        if (qt.Length == 0) qt = Tokens(q).ToArray();
        var nt = Tokens(n).ToArray();
        var pt = Tokens(p).ToArray();
        var matchedQ = qt.Count(x => nt.Any(y => TokenMatch(x,y)) || pt.Any(y => TokenMatch(x,y)));
        var matchedN = nt.Count(x => qt.Any(y => TokenMatch(x,y)));
        var qCoverage = qt.Length == 0 ? 0m : (decimal)matchedQ / qt.Length;
        var nCoverage = nt.Length == 0 ? 0m : (decimal)matchedN / nt.Length;
        var tri = Math.Max(Trigram(n,q), Trigram(p,q) * .85m);
        var score = qCoverage * .55m + nCoverage * .20m + tri * .25m;
        if (n.Contains(q, StringComparison.Ordinal) && q.Length >= 4) score = Math.Max(score,.92m);
        if (qt.Any(x => nt.Any(y => y.StartsWith(x,StringComparison.Ordinal) || x.StartsWith(y,StringComparison.Ordinal)))) score += .05m;
        return Math.Min(1m, Math.Max(0m, score));
    }

    private static bool TokenMatch(string a, string b)
    {
        if (a == b) return true;
        if (a.Length >= 4 && b.Length >= 4 && (a.StartsWith(b,StringComparison.Ordinal) || b.StartsWith(a,StringComparison.Ordinal))) return true;
        var len = Math.Min(a.Length,b.Length);
        return len >= 5 && a[..4] == b[..4];
    }

    private static string[] Tokens(string value) => value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(x => x.Length >= 2).ToArray();

    private static decimal Trigram(string a, string b)
    {
        var aa = Grams(a); var bb = Grams(b);
        if (aa.Count == 0 || bb.Count == 0) return 0m;
        var common = aa.Intersect(bb).Count();
        var union = aa.Union(bb).Count();
        return union == 0 ? 0m : (decimal)common / union;
    }

    private static HashSet<string> Grams(string s)
    {
        var padded = "  " + s + "  ";
        var result = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i <= padded.Length - 3; i++) result.Add(padded.Substring(i,3));
        return result;
    }

    private static string Normalize(string value)
    {
        var sb = new StringBuilder();
        var lastSpace = true;
        foreach (var raw in (value ?? string.Empty).ToLowerInvariant().Replace('ё','е'))
        {
            var ch = char.IsLetterOrDigit(raw) ? raw : ' ';
            if (ch == ' ')
            {
                if (!lastSpace) sb.Append(' ');
                lastSpace = true;
            }
            else { sb.Append(ch); lastSpace = false; }
        }
        return sb.ToString().Trim();
    }
}
