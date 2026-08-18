using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Prostor.Api.Services;

public sealed class OllamaClient(HttpClient http, IConfiguration configuration, ILogger<OllamaClient> logger)
{
    private readonly string _model = configuration["OLLAMA_CHAT_MODEL"] ?? Environment.GetEnvironmentVariable("OLLAMA_CHAT_MODEL") ?? "qwen2.5:7b";

    public async Task<bool> HealthAsync(CancellationToken ct = default)
    {
        try { using var r = await http.GetAsync("/api/tags", ct); return r.IsSuccessStatusCode; } catch { return false; }
    }

    public async Task<string?> ChatAsync(string system, string user, CancellationToken ct = default)
    {
        try
        {
            var body = new
            {
                model = _model,
                stream = false,
                messages = new[] { new { role = "system", content = system }, new { role = "user", content = user } },
                options = new { temperature = 0.1 }
            };
            using var r = await http.PostAsJsonAsync("/api/chat", body, ct);
            if (!r.IsSuccessStatusCode) return null;
            var root = await r.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: ct);
            return root?["message"]?["content"]?.GetValue<string>();
        }
        catch (Exception ex) { logger.LogInformation("Local AI model is unavailable: {Message}", ex.Message); return null; }
    }

    public async Task<JsonObject?> JsonAsync(string system, string user, CancellationToken ct = default)
    {
        var strict = system + "\nВерни только корректный JSON-объект без markdown и пояснений.";
        var text = await ChatAsync(strict, user, ct);
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            var start = text.IndexOf('{'); var end = text.LastIndexOf('}');
            if (start < 0 || end <= start) return null;
            return JsonNode.Parse(text[start..(end + 1)])?.AsObject();
        }
        catch { return null; }
    }
}
