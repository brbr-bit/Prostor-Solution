using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dapper;
using Prostor.Api.Infrastructure;

namespace Prostor.Api.Services;

// Semantic catalog search + contractor ranking. The catalog contains products,
// detailed operations and positions from the price-list export.
public sealed class AgentService(Database database, TemplateService templates, CatalogService catalog, OllamaClient ollama)
{
    public async Task<object> RunAsync(string query, string? userId, CancellationToken ct = default)
    {
        var q = (query ?? string.Empty).Trim();
        var matches = await catalog.SearchAsync(q, 18, ct);
        var topResults = matches.Take(3).ToList();

        // For contractor coverage use unique parent products, because contracts are linked to product_id.
        var selected = SelectRequestedServices(matches, q).Take(6).ToList();
        if (selected.Count == 0) selected = topResults.ToList();
        var ids = selected.Select(x => x.ProductId).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToArray();

        await using var conn = database.OpenConnection();
        await conn.OpenAsync(ct);
        var companies = ids.Length == 0 ? new List<dynamic>() : (await conn.QueryAsync<dynamic>(new CommandDefinition("""
            WITH requested AS (SELECT unnest(@ids::text[]) product_id),
            review_stats AS (
              SELECT company_id, ROUND(AVG(rating)::numeric,2) review_average, COUNT(*) review_count,
                     ROUND(AVG(quality_rating)::numeric,2) quality_average,
                     ROUND(AVG(timeliness_rating)::numeric,2) timeliness_average,
                     ROUND(AVG(communication_rating)::numeric,2) communication_average,
                     ROUND(AVG(price_rating)::numeric,2) price_average
              FROM contractor_reviews GROUP BY company_id
            ),
            coverage AS (
              SELECT c.company_id,c.name,c.rating,
                     COALESCE(rs.review_average,c.rating,0) effective_rating,
                     COALESCE(rs.review_average,0) review_average,
                     COALESCE(rs.review_count,0) review_count,
                     COALESCE(rs.quality_average,0) quality_average,
                     COALESCE(rs.timeliness_average,0) timeliness_average,
                     COALESCE(rs.communication_average,0) communication_average,
                     COALESCE(rs.price_average,0) price_average,
                     COUNT(DISTINCT cp.product_id) FILTER (WHERE cp.product_id IN (SELECT product_id FROM requested)) matched,
                     (SELECT COUNT(*) FROM requested) requested_count,
                     COUNT(DISTINCT cp.contract_id) FILTER (WHERE cp.product_id IN (SELECT product_id FROM requested)) contracts,
                     COUNT(DISTINCT calc.calc_id) FILTER (WHERE calc.product_id IN (SELECT product_id FROM requested)) historical
              FROM companies c
              LEFT JOIN review_stats rs ON rs.company_id=c.company_id
              LEFT JOIN contract_products cp ON cp.company_id=c.company_id
              LEFT JOIN calculations calc ON calc.company_id=c.company_id AND calc.product_id=cp.product_id
              GROUP BY c.company_id,c.name,c.rating,rs.review_average,rs.review_count,rs.quality_average,rs.timeliness_average,rs.communication_average,rs.price_average
            ), norm AS (
              SELECT *, MAX(contracts) OVER() max_contracts, MAX(historical) OVER() max_historical, MAX(review_count) OVER() max_reviews FROM coverage
            )
            SELECT company_id,name,rating,effective_rating,review_average,review_count,quality_average,timeliness_average,communication_average,price_average,matched,requested_count,contracts contract_count,historical historical_work_count,
              ROUND(((CASE WHEN requested_count>0 THEN matched::numeric/requested_count ELSE 0 END)*0.40+
                     (COALESCE(effective_rating,0)/5.0)*0.25+
                     (CASE WHEN max_reviews>0 THEN review_count::numeric/max_reviews ELSE 0 END)*0.10+
                     (CASE WHEN max_contracts>0 THEN contracts::numeric/max_contracts ELSE 0 END)*0.10+
                     (CASE WHEN max_historical>0 THEN historical::numeric/max_historical ELSE 0 END)*0.10+
                     (CASE WHEN requested_count>0 AND matched=requested_count THEN 0.05 ELSE 0 END))::numeric,4) score
            FROM norm WHERE matched>0 ORDER BY score DESC,effective_rating DESC NULLS LAST,review_count DESC,contracts DESC,name LIMIT 3
            """, new { ids }, cancellationToken:ct))).ToList();

        foreach (var c in companies)
        {
            var row = (IDictionary<string, object?>)c;
            var requestedCount = ToDecimal(row.TryGetValue("requested_count", out var requestedValue) ? requestedValue : null);
            var matched = ToDecimal(row.TryGetValue("matched", out var matchedValue) ? matchedValue : null);
            var rating = ToDecimal(row.TryGetValue("effective_rating", out var ratingValue) ? ratingValue : null);
            var reviewAverage = ToDecimal(row.TryGetValue("review_average", out var reviewAverageValue) ? reviewAverageValue : null);
            var reviewCount = ToInt(row.TryGetValue("review_count", out var reviewCountValue) ? reviewCountValue : null);
            var contractCount = ToInt(row.TryGetValue("contract_count", out var contractValue) ? contractValue : null);
            var historicalCount = ToInt(row.TryGetValue("historical_work_count", out var historicalValue) ? historicalValue : null);

            row["estimated_price"] = 0m;
            row["coverage_percent"] = requestedCount > 0m
                ? Math.Round(matched * 100m / requestedCount, 0)
                : 0m;
            row["reason"] = reviewCount > 0 ? $"Покрытие {matched:0}/{requestedCount:0}; отзывов {reviewCount}; договоров {contractCount}; подтверждённых работ {historicalCount}." : $"Покрытие {matched:0}/{requestedCount:0}; отзывов пока нет; договоров {contractCount}; подтверждённых работ {historicalCount}.";
            var companyId = Convert.ToString(row["company_id"]) ?? string.Empty;
            row["reviews"] = (await conn.QueryAsync(new CommandDefinition("SELECT r.rating,r.quality_rating,r.timeliness_rating,r.communication_rating,r.price_rating,r.comment,r.created_at,u.display_name author_name FROM contractor_reviews r JOIN users u ON u.user_id=r.author_user_id WHERE r.company_id=@company AND COALESCE(btrim(r.comment),'')<>'' ORDER BY r.created_at DESC LIMIT 2",new{company=companyId},cancellationToken:ct))).ToList();
        }

        var similarWorks = ids.Length == 0 ? new List<dynamic>() : (await conn.QueryAsync<dynamic>(new CommandDefinition("""
            SELECT calc.calc_id, MAX(calc.calc_name) calc_name, MAX(c.name) company_name,
                   MAX(calc.product_name) product_name, MIN(calc.calc_start_date) start_date,
                   MAX(calc.calc_end_date) end_date, COUNT(DISTINCT calc.stage_id) stage_count
            FROM calculations calc
            LEFT JOIN companies c ON c.company_id=calc.company_id
            WHERE calc.product_id = ANY(@ids)
            GROUP BY calc.calc_id
            ORDER BY COUNT(DISTINCT calc.stage_id) DESC, MAX(calc.calc_end_date) DESC NULLS LAST
            LIMIT 3
            """, new { ids }, cancellationToken:ct))).ToList();

        var templateList = await templates.ListAsync(ct);
        var templateId = RecommendTemplate(q, templateList);
        var fields = new JsonObject { ["selected_stages"] = new JsonArray(), ["source_data"] = new JsonArray() };
        fields["services"] = new JsonArray(selected.Select(ToServiceNode).ToArray());
        var recommendedTemplate = !string.IsNullOrWhiteSpace(templateId) ? await templates.GetAsync(templateId, ct) : null;
        EnrichRecommendedFields(q, fields, recommendedTemplate);

        var intent = Contains(q,"подрядчик","исполнитель","кто может","компани") ? "search_contractor" : Contains(q,"создать тз","сформировать тз","техническое задание") ? "create_tz" : "search_service";
        var context = JsonSerializer.Serialize(new
        {
            query=q,
            top_results=topResults.Select(x=>new { x.Name, type=CatalogService.KindLabel(x.Kind), percent=Math.Round(x.Score*100m), parent=x.ProductName }),
            companies
        });
        var llm = await ollama.ChatAsync(
            "Ты ассистент ПРОСТОР. Ответь по-русски, кратко и предметно. Перед тобой уже найденные данные каталога. Не говори «не найдено», если в JSON есть top_results. Объясни первые три результата с процентами. Не придумывай компании, услуги, цены или отзывы. При выборе подрядчика учитывай рейтинг отзывов и число отзывов вместе с покрытием услуг и подтверждённым опытом.",
            context, ct);
        var answer = !string.IsNullOrWhiteSpace(llm) ? llm! : BuildAnswer(topResults, companies);

        if (!string.IsNullOrWhiteSpace(userId))
            await conn.ExecuteAsync(new CommandDefinition(
                "INSERT INTO ai_requests(user_id,query,intent,selected_product_id,response_json,created_at) VALUES(@user,@q,@intent,@product,@response::jsonb,now())",
                new { user=userId,q,intent,product=ids.FirstOrDefault(),response=JsonSerializer.Serialize(new {intent,answer,templateId,topResults}) }, cancellationToken:ct));

        var top = companies.FirstOrDefault();
        var explanation = top is null
            ? "Для этих позиций в выгрузке нет подтверждённой связи с подрядчиком. Услуги при этом найдены и их можно добавить в ТЗ."
            : $"Первое место — «{top.name}»: покрытие выбранных базовых услуг {top.coverage_percent}%, затем учитываются отзывы заказчиков, договорный и исторический опыт.";

        return new
        {
            intent,
            answer,
            extracted=new { services=selected.Select(x=>x.Name).ToArray() },
            products=topResults.Select(x=>new { product_id=x.CatalogId, parent_product_id=x.ProductId, product_name=x.Name, kind=x.Kind, kind_label=CatalogService.KindLabel(x.Kind), parent_name=x.ProductName, unit=x.Unit, unit_price=x.UnitPrice, score=x.Score, reason=x.Reason }),
            companies,
            top_contractor=top,
            contractor_explanation=explanation,
            similar_works=similarWorks,
            related_services=matches.Skip(3).Take(5).Select(x=>x.Name).ToArray(),
            recommended_template_id=templateId,
            recommended_fields=fields,
            ollama_used=!string.IsNullOrWhiteSpace(llm)
        };
    }

    private static List<CatalogEntry> SelectRequestedServices(List<CatalogEntry> matches,string q)
    {
        if (matches.Count == 0) return [];
        var separators = new[]{',',';','+','\n'};
        var clauses=q.Split(separators,StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        var result=new List<CatalogEntry>();
        foreach(var clause in clauses)
        {
            var candidate=matches.Where(x=>clause.Contains(x.Name,StringComparison.OrdinalIgnoreCase) || x.Name.Contains(clause,StringComparison.OrdinalIgnoreCase)).OrderByDescending(x=>x.Score).FirstOrDefault();
            candidate ??= matches.FirstOrDefault(x=>!result.Any(y=>y.ProductId==x.ProductId));
            if(candidate is not null&&!result.Any(x=>x.CatalogId==candidate.CatalogId))result.Add(candidate);
        }
        if(result.Count==0)result.AddRange(matches.Take(3));
        return result;
    }

    private static JsonObject ToServiceNode(CatalogEntry x) => new()
    {
        ["catalog_id"]=x.CatalogId,
        ["product_id"]=x.ProductId,
        ["name"]=x.Name,
        ["kind"]=x.Kind,
        ["parent_name"]=x.ProductName,
        ["unit"]=x.Unit,
        ["unit_price"]=x.UnitPrice,
        ["quantity"]=1,
        ["parameters"]=new JsonObject()
    };

    private static decimal ToDecimal(object? value)
    {
        if (value is null || value is DBNull) return 0m;
        try { return Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture); }
        catch { return 0m; }
    }

    private static int ToInt(object? value)
    {
        if (value is null || value is DBNull) return 0;
        try { return Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture); }
        catch { return 0; }
    }

    private static void EnrichRecommendedFields(string query, JsonObject fields, JsonObject? template)
    {
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in template?["sections"]?.AsArray().OfType<JsonObject>() ?? [])
            foreach (var field in section["fields"]?.AsArray().OfType<JsonObject>() ?? [])
            {
                var key = field["key"]?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(key)) allowed.Add(key);
            }

        void SetIfAllowed(string key, JsonNode? value)
        {
            if (value is null) return;
            if (allowed.Count == 0 || allowed.Contains(key)) fields[key] = value;
        }

        var sample = Regex.Match(query, @"\b(\d{1,5})\s*(?:образц|проб|керн)", RegexOptions.IgnoreCase);
        if (sample.Success && int.TryParse(sample.Groups[1].Value, out var sampleCount))
            SetIfAllowed("sample_count", sampleCount);

        var objectMatch = Regex.Match(query, @"(?:месторождени[ея]|объект)\s*[«""]?([^,;.\n""]+)", RegexOptions.IgnoreCase);
        if (objectMatch.Success)
            SetIfAllowed("object_name", objectMatch.Groups[1].Value.Trim(' ', '«', '»'));

        var dates = Regex.Matches(query, @"\b20\d{2}-\d{2}-\d{2}\b").Select(x => x.Value).ToList();
        if (dates.Count >= 2)
        {
            SetIfAllowed("start_date", dates[0]);
            SetIfAllowed("end_date", dates[1]);
        }
        else if (dates.Count == 1 && (query.Contains("до ", StringComparison.OrdinalIgnoreCase) || query.Contains("срок", StringComparison.OrdinalIgnoreCase)))
            SetIfAllowed("end_date", dates[0]);

        if (allowed.Contains("work_scope")) fields["work_scope"] = query;
        else if (allowed.Contains("purpose") && fields["purpose"] is null) fields["purpose"] = query;
        else if (allowed.Contains("task_description")) fields["task_description"] = query;

        fields["ai_request"] = query;
    }

    private static bool Contains(string s,params string[] w)=>w.Any(x=>s.Contains(x,StringComparison.OrdinalIgnoreCase));
    private static string? RecommendTemplate(string q,List<dynamic> rows){ if(Contains(q,"пересчет запас","пересчёт запас","подсчет запас","подсчёт запас"))return "reserves_recalculation"; if(Contains(q,"сейсм","могт","переобработ","3d","3д"))return "geology_concept"; if(Contains(q,"птд","проектно-техническ"))return "ptd"; return rows.FirstOrDefault()?.template_id as string; }
    private static string BuildAnswer(List<CatalogEntry> results,List<dynamic> companies)
    {
        if(results.Count==0)return "Запрос пока слишком общий. Опишите ожидаемый результат, объект или конкретный вид работ — поиск проверяет продукты, операции и позиции расценок из выгрузки.";
        var top=string.Join("; ",results.Take(3).Select((x,i)=>$"{i+1}) {x.Name} — {Math.Round(x.Score*100m)}%"));
        var answer="Топ-3 подходящих результата: "+top+".";
        if(companies.Count>0)answer+=$" По подтверждённому опыту лучший кандидат — «{companies[0].name}».";
        return answer;
    }
}
