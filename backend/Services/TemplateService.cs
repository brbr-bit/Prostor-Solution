using System.Text.Json.Nodes;
using Dapper;
using Prostor.Api.Infrastructure;

namespace Prostor.Api.Services;

public sealed class TemplateService(Database database)
{
    public async Task<List<dynamic>> ListAsync(CancellationToken ct = default)
    {
        await using var conn = database.OpenConnection(); await conn.OpenAsync(ct);
        return (await conn.QueryAsync(new CommandDefinition("""
            SELECT template_id,name,description,source_file
            FROM tz_templates
            WHERE schema_json->>'source_mode'='docx_template'
            ORDER BY COALESCE((schema_json->>'sort_order')::int,999), name
            """, cancellationToken: ct))).ToList();
    }

    public async Task<JsonObject?> GetAsync(string id, CancellationToken ct = default)
    {
        await using var conn = database.OpenConnection(); await conn.OpenAsync(ct);
        var json = await conn.QuerySingleOrDefaultAsync<string>(new CommandDefinition("SELECT schema_json::text FROM tz_templates WHERE template_id=@id", new { id }, cancellationToken: ct));
        return string.IsNullOrWhiteSpace(json) ? null : JsonNode.Parse(json)?.AsObject();
    }
}
