using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Http.Json;
using Prostor.Api.Infrastructure;
using Prostor.Api.Models;
using Prostor.Api.Services;

DefaultTypeMap.MatchNamesWithUnderscores = true;
var builder = WebApplication.CreateBuilder(args);
builder.Services.Configure<JsonOptions>(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
    o.SerializerOptions.DictionaryKeyPolicy = null;
    o.SerializerOptions.PropertyNameCaseInsensitive = true;
});
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));
builder.Services.AddSingleton<Database>();
builder.Services.AddSingleton<TemplateService>();
builder.Services.AddSingleton<QualityService>();
builder.Services.AddSingleton<CostEstimationService>();
builder.Services.AddSingleton<WorkflowService>();
builder.Services.AddSingleton<CatalogService>();
builder.Services.AddSingleton<DocumentService>();
var ollamaBase = builder.Configuration["OLLAMA_BASE_URL"] ?? Environment.GetEnvironmentVariable("OLLAMA_BASE_URL") ?? "http://host.docker.internal:11434";
builder.Services.AddHttpClient<OllamaClient>(c => { c.BaseAddress = new Uri(ollamaBase); c.Timeout = TimeSpan.FromMinutes(3); });
builder.Services.AddScoped<AgentService>();
builder.Services.AddScoped<ConstructorAssistantService>();

var app = builder.Build();
app.UseCors();
app.Use(async (ctx, next) =>
{
    try { await next(); }
    catch (ApiProblem ex) { ctx.Response.StatusCode = ex.StatusCode; await ctx.Response.WriteAsJsonAsync(new { error = ex.Message }); }
    catch (KeyNotFoundException ex) { ctx.Response.StatusCode = 404; await ctx.Response.WriteAsJsonAsync(new { error = ex.Message }); }
    catch (Exception ex) { app.Logger.LogError(ex, "Request processing failed"); ctx.Response.StatusCode = 500; await ctx.Response.WriteAsJsonAsync(new { error = "Внутренняя ошибка сервера.", details = app.Environment.IsDevelopment() ? ex.Message : null }); }
});

await app.Services.GetRequiredService<Database>().InitializeAsync();

app.MapGet("/api/health", async (Database db, OllamaClient ai, CancellationToken ct) =>
{
    var database = false; try { await using var c = db.OpenConnection(); await c.OpenAsync(ct); database = await c.ExecuteScalarAsync<int>(new CommandDefinition("SELECT 1", cancellationToken: ct)) == 1; } catch { }
    var model = await ai.HealthAsync(ct);
    return Results.Ok(new { status = database ? "ok" : "degraded", api = "ПРОСТОР", database, ai_model = model, runtime = ".NET 10 / C#" });
});
app.MapGet("/api/users", (WorkflowService s, CancellationToken ct) => s.UsersAsync(ct));
app.MapGet("/api/profiles/{id}", (string id, WorkflowService s, CancellationToken ct) => s.ProfileAsync(id, ct));
app.MapPut("/api/profiles/{id}", async (string id, UserProfileUpdate r, WorkflowService s, CancellationToken ct) =>
{
    if (id != r.UserId) return Results.BadRequest(new { error = "Идентификатор профиля не совпадает." });
    return Results.Ok(await s.SaveProfileAsync(r, ct));
});
app.MapGet("/api/profiles/company/{id}", (string id, WorkflowService s, CancellationToken ct) => s.CompanyProfileAsync(id, ct));
app.MapGet("/api/customers", (WorkflowService s, CancellationToken ct) => s.CustomersAsync(ct));
app.MapGet("/api/catalog/companies", (WorkflowService s, CancellationToken ct) => s.CompaniesAsync(ct));
app.MapGet("/api/catalog/companies/{id}/reviews", (string id, WorkflowService s, CancellationToken ct) => s.CompanyReviewsAsync(id, ct));
app.MapGet("/api/catalog/products", (int? limit, WorkflowService s, CancellationToken ct) => s.ProductsAsync(limit ?? 200, ct));
app.MapGet("/api/catalog/services", (string? query, int? limit, CatalogService s, CancellationToken ct) => s.SearchAsync(query ?? string.Empty, limit ?? 30, ct));
app.MapGet("/api/templates", (TemplateService s, CancellationToken ct) => s.ListAsync(ct));
app.MapGet("/api/templates/{id}", async (string id, TemplateService s, CancellationToken ct) =>
{
    var template = await s.GetAsync(id, ct);
    return template is null ? Results.NotFound(new { error = "Шаблон ТЗ не найден." }) : Results.Ok(template);
});
app.MapPost("/api/tz/validate", async (ValidationRequest r, TemplateService t, QualityService q, CancellationToken ct) =>
{
    var schema = await t.GetAsync(r.TemplateId, ct);
    return schema is null ? Results.NotFound(new { error = "Шаблон ТЗ не найден." }) : Results.Ok(q.Validate(schema, r.Payload));
});
app.MapPost("/api/tz/cost-estimate", (CostEstimateRequest r, CostEstimationService s, CancellationToken ct) => s.EstimateAsync(r.TemplateId, r.Payload, r.DraftId, ct));
app.MapPost("/api/agent/query", (AgentRequest r, AgentService s, CancellationToken ct) => s.RunAsync(r.Query, r.UserId, ct));
app.MapPost("/api/contractors/rank", async (ContractorRankRequest r, AgentService s, CancellationToken ct) =>
{
    var names = r.Services.OfType<System.Text.Json.Nodes.JsonObject>().Select(x => x["name"]?.GetValue<string>()).Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
    if (names.Length == 0) return Results.BadRequest(new { error = "Сначала выберите услуги." });
    var result = await s.RunAsync(string.Join(", ", names), null, ct);
    return Results.Ok(result);
});
app.MapPost("/api/constructor/assistant", (ConstructorAssistantRequest r, ConstructorAssistantService s, CancellationToken ct) => s.ApplyAsync(r, ct));
app.MapGet("/api/drafts/{id}/assistant", (string id, ConstructorAssistantService s, CancellationToken ct) => s.HistoryAsync(id, ct));

app.MapGet("/api/drafts", (string user_id, WorkflowService s, CancellationToken ct) => s.DraftsAsync(user_id, ct));
app.MapGet("/api/drafts/{id}", (string id, string user_id, WorkflowService s, CancellationToken ct) => s.DraftAsync(id, user_id, true, ct));
app.MapPost("/api/drafts", (DraftCreate r, WorkflowService s, CancellationToken ct) => s.CreateAsync(r, ct));
app.MapPut("/api/drafts/{id}", (string id, DraftUpdate r, WorkflowService s, CancellationToken ct) => s.UpdateAsync(id, r, ct));
app.MapPost("/api/drafts/{id}/submit", (string id, SubmitRequest r, WorkflowService s, CancellationToken ct) => s.SubmitAsync(id, r, ct));
app.MapPost("/api/drafts/{id}/status", (string id, StatusRequest r, WorkflowService s, CancellationToken ct) => s.SetStatusAsync(id, r, ct));
app.MapDelete("/api/drafts/{id}", (string id, string user_id, WorkflowService s, CancellationToken ct) => s.DeleteAsync(id, user_id, ct));
app.MapGet("/api/drafts/{id}/messages", (string id, string user_id, WorkflowService s, CancellationToken ct) => s.MessagesAsync(id, user_id, ct));
app.MapPost("/api/drafts/{id}/messages", (string id, MessageCreate r, WorkflowService s, CancellationToken ct) => s.SendMessageAsync(id, r, ct));
app.MapPost("/api/drafts/{id}/review", (string id, ContractorReviewCreate r, WorkflowService s, CancellationToken ct) => s.AddReviewAsync(id, r, ct));
app.MapGet("/api/drafts/{id}/history", (string id, string user_id, WorkflowService s, CancellationToken ct) => s.HistoryAsync(id, user_id, ct));
app.MapGet("/api/analytics/summary", (string user_id, WorkflowService s, CancellationToken ct) => s.AnalyticsAsync(user_id, ct));
app.MapGet("/api/admin/audit", (string user_id, int? limit, WorkflowService s, CancellationToken ct) => s.AuditLogAsync(user_id, limit ?? 200, ct));
app.MapPost("/api/admin/users/{id}/ban", (string id, AdminBanRequest r, WorkflowService s, CancellationToken ct) => s.BanAsync(id, r, ct));
app.MapPost("/api/audit/event", (AuditEvent r, WorkflowService s, CancellationToken ct) => s.AuditEventAsync(r, ct));
app.MapPost("/api/admin/seed", (Database db, CancellationToken ct) => db.SeedAsync(ct));

app.MapPost("/api/export/docx", async (ExportRequest r, DocumentService s, CancellationToken ct) => { var f = await s.CreateDocxAsync(r, ct); var bytes = await File.ReadAllBytesAsync(f.Path, ct); return Results.File(bytes, f.MediaType, f.Name); });
app.MapPost("/api/export/pdf", async (ExportRequest r, DocumentService s, CancellationToken ct) => { var f = await s.CreatePdfAsync(r, ct); var bytes = await File.ReadAllBytesAsync(f.Path, ct); return Results.File(bytes, f.MediaType, f.Name); });
app.MapGet("/api/drafts/{id}/package", async (string id, string user_id, WorkflowService w, DocumentService d, CancellationToken ct) => { var x = await w.DraftForPackageAsync(id, user_id, ct); var f = await d.CreatePackageAsync(x.Draft, x.Template, ct); var bytes = await File.ReadAllBytesAsync(f.Path, ct); return Results.File(bytes, f.MediaType, f.Name); });
app.MapGet("/", () => Results.Ok(new { name = "ПРОСТОР API", version = "23.0-csharp" }));
app.Run();
