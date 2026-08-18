using System.Text.Json.Nodes;

namespace Prostor.Api.Models;

public sealed record AgentRequest(string Query, List<ConversationMessage>? Conversation, string? UserId);
public sealed record ConversationMessage(string Role, string Content);
public sealed record ValidationRequest(string TemplateId, JsonObject Payload);
public sealed record DraftCreate(string Title, string TemplateId, JsonObject Payload, string UserId, string? ContractorCompanyId, decimal? PlannedAmount);
public sealed record DraftUpdate(string? Title, JsonObject? Payload, string UserId, string? ContractorCompanyId, decimal? PlannedAmount);
public sealed record SubmitRequest(string UserId, string ContractorCompanyId, decimal PlannedAmount);
public sealed record StatusRequest(string UserId, string Status, string? Comment);
public sealed record MessageCreate(string UserId, string Body);
public sealed record AdminBanRequest(string ActorUserId, bool Banned = true);
public sealed record AuditEvent(string UserId, string Action, string EntityType = "ui", string? EntityId = null, JsonObject? Details = null);
public sealed record ExportRequest(string TemplateId, string Title, JsonObject Payload, int Readiness = 0, JsonArray? Risks = null);
public sealed record ConstructorAssistantRequest(string UserId, string TemplateId, JsonObject Payload, string Message, string? DraftId = null);
public sealed record CostEstimateRequest(string TemplateId, JsonObject Payload, string? DraftId = null);
public sealed record UserProfileUpdate(
    string UserId,
    string? FullName,
    string? Email,
    string? Position,
    string? Department,
    string? Phone,
    string? CompanyShortName,
    string? CompanyFullName,
    string? Inn,
    string? Kpp,
    string? Ogrn,
    string? LegalAddress,
    string? ActualAddress,
    string? SignatoryName,
    string? SignatoryPosition,
    string? BankDetails);
public sealed record ContractorRankRequest(string UserId, JsonArray Services);
public sealed record ContractorReviewCreate(string UserId, int Rating, int QualityRating, int TimelinessRating, int CommunicationRating, int PriceRating, string? Comment);

public sealed record Risk(string? Id, string Severity, string Message);
public sealed record ValidationResult(int Readiness, List<Risk> Risks, List<string> Recommendations, Dictionary<string, string> FieldStatus);
public sealed record CostLine(string Name, string Unit, decimal Quantity, decimal UnitPrice, decimal Amount, string Comment);
public sealed record CostFactor(string Name, decimal Coefficient, decimal Amount, string Reason);
public sealed record MarketReference(string Title, string Source, string Url, decimal? Amount, string Note);
public sealed record CostEstimate(decimal MinAmount, decimal ExpectedAmount, decimal MaxAmount, List<CostLine> LineItems, List<CostFactor> Factors, List<MarketReference> Sources, string Disclaimer, string Basis);
public sealed record AssistantChange(string Field, string Label, JsonNode? OldValue, JsonNode? NewValue);
public sealed record ConstructorAssistantResponse(string Answer, JsonObject Payload, List<AssistantChange> Changes, ValidationResult Validation, CostEstimate CostEstimate, bool AiModelUsed);
