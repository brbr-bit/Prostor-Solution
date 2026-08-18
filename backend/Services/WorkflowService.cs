using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Prostor.Api.Infrastructure;
using Prostor.Api.Models;

namespace Prostor.Api.Services;

public sealed class WorkflowService(Database database, TemplateService templates, QualityService quality)
{
    public async Task<List<dynamic>> UsersAsync(CancellationToken ct=default){await using var c=database.OpenConnection();await c.OpenAsync(ct);return(await c.QueryAsync(new CommandDefinition("SELECT u.user_id,u.display_name,u.role,u.company_id,u.email,u.is_banned,c.name company_name FROM users u LEFT JOIN companies c ON c.company_id=u.company_id ORDER BY CASE u.role WHEN 'customer' THEN 1 WHEN 'contractor' THEN 2 ELSE 3 END,u.display_name",cancellationToken:ct))).ToList();}
    public async Task<List<dynamic>> CompaniesAsync(CancellationToken ct=default)
    {
        await using var c=database.OpenConnection();
        await c.OpenAsync(ct);
        return (await c.QueryAsync(new CommandDefinition("""
            SELECT c.company_id,c.name,c.info,c.services,c.rating,
                   ROUND(AVG(r.rating)::numeric,2) review_average,COUNT(DISTINCT r.id) review_count,
                   ROUND(AVG(r.quality_rating)::numeric,2) quality_average,
                   ROUND(AVG(r.timeliness_rating)::numeric,2) timeliness_average,
                   ROUND(AVG(r.communication_rating)::numeric,2) communication_average,
                   ROUND(AVG(r.price_rating)::numeric,2) price_average,
                   COUNT(DISTINCT ct.contract_id) contract_count,
                   COUNT(DISTINCT calc.calc_id) historical_work_count,
                   COUNT(DISTINCT d.id) FILTER (WHERE d.status='completed') completed_tasks
            FROM companies c
            LEFT JOIN contractor_reviews r ON r.company_id=c.company_id
            LEFT JOIN contracts ct ON ct.company_id=c.company_id
            LEFT JOIN calculations calc ON calc.company_id=c.company_id
            LEFT JOIN tz_drafts d ON d.contractor_company_id=c.company_id
            GROUP BY c.company_id,c.name,c.info,c.services,c.rating
            ORDER BY COALESCE(AVG(r.rating),c.rating,0) DESC,COUNT(DISTINCT r.id) DESC,c.name
            """, cancellationToken:ct))).ToList();
    }
    public async Task<List<dynamic>> ProductsAsync(int limit,CancellationToken ct=default){await using var c=database.OpenConnection();await c.OpenAsync(ct);return(await c.QueryAsync(new CommandDefinition("SELECT product_id,product_name FROM products ORDER BY product_name LIMIT @limit",new{limit=Math.Clamp(limit,1,1000)},cancellationToken:ct))).ToList();}

    public async Task<object> ProfileAsync(string userId,CancellationToken ct=default)
    {
        await using var c=database.OpenConnection();await c.OpenAsync(ct);await User(c,userId,ct);
        var row=await c.QuerySingleAsync(new CommandDefinition("""
            SELECT u.user_id,u.display_name,u.role,u.company_id,u.email,c.name company_name,
                   p.full_name,p.position,p.department,p.phone,p.company_short_name,p.company_full_name,
                   p.inn,p.kpp,p.ogrn,p.legal_address,p.actual_address,p.signatory_name,p.signatory_position,p.bank_details,p.updated_at,
                   c.services provided_services
            FROM users u LEFT JOIN companies c ON c.company_id=u.company_id
            LEFT JOIN user_profiles p ON p.user_id=u.user_id WHERE u.user_id=@id
            """,new{id=userId},cancellationToken:ct));
        return row;
    }
    public async Task<List<dynamic>> CustomersAsync(CancellationToken ct=default)
    {
        await using var c=database.OpenConnection();await c.OpenAsync(ct);
        return(await c.QueryAsync(new CommandDefinition("SELECT user_id,display_name,email FROM users WHERE role='customer' AND is_banned=false ORDER BY display_name",cancellationToken:ct))).ToList();
    }
    public async Task<object?> CompanyProfileAsync(string companyId,CancellationToken ct=default)
    {
        await using var c=database.OpenConnection();await c.OpenAsync(ct);
        return await c.QuerySingleOrDefaultAsync(new CommandDefinition("""
            SELECT u.user_id,u.display_name,u.role,u.company_id,u.email,c.name company_name,
                   p.full_name,p.position,p.department,p.phone,p.company_short_name,p.company_full_name,
                   p.inn,p.kpp,p.ogrn,p.legal_address,p.actual_address,p.signatory_name,p.signatory_position,p.bank_details,p.updated_at,
                   c.services provided_services
            FROM users u JOIN companies c ON c.company_id=u.company_id
            LEFT JOIN user_profiles p ON p.user_id=u.user_id
            WHERE u.role='contractor' AND u.company_id=@company ORDER BY u.user_id LIMIT 1
            """,new{company=companyId},cancellationToken:ct));
    }
    public async Task<object> SaveProfileAsync(UserProfileUpdate req,CancellationToken ct=default)
    {
        await using var c=database.OpenConnection();await c.OpenAsync(ct);await User(c,req.UserId,ct);
        await c.ExecuteAsync(new CommandDefinition("""
            INSERT INTO user_profiles(user_id,full_name,position,department,phone,company_short_name,company_full_name,inn,kpp,ogrn,legal_address,actual_address,signatory_name,signatory_position,bank_details,updated_at)
            VALUES(@UserId,@FullName,@Position,@Department,@Phone,@CompanyShortName,@CompanyFullName,@Inn,@Kpp,@Ogrn,@LegalAddress,@ActualAddress,@SignatoryName,@SignatoryPosition,@BankDetails,now())
            ON CONFLICT(user_id) DO UPDATE SET full_name=excluded.full_name,position=excluded.position,department=excluded.department,phone=excluded.phone,
              company_short_name=excluded.company_short_name,company_full_name=excluded.company_full_name,inn=excluded.inn,kpp=excluded.kpp,ogrn=excluded.ogrn,
              legal_address=excluded.legal_address,actual_address=excluded.actual_address,signatory_name=excluded.signatory_name,signatory_position=excluded.signatory_position,
              bank_details=excluded.bank_details,updated_at=now()
            """,req,cancellationToken:ct));
        await c.ExecuteAsync(new CommandDefinition("UPDATE users SET display_name=coalesce(nullif(@name,''),display_name),email=@email WHERE user_id=@id",new{name=req.FullName,email=req.Email,id=req.UserId},cancellationToken:ct));
        await Audit(c,req.UserId,"UPDATE_PROFILE","user_profile",req.UserId,null,ct);
        return await ProfileAsync(req.UserId,ct);
    }

    public async Task<List<object>> DraftsAsync(string userId,CancellationToken ct=default)
    {
        await using var c=database.OpenConnection();await c.OpenAsync(ct);var u=await User(c,userId,ct);var sql=BaseDraftSql();object args;
        if(u.Role=="admin"){sql+=" ORDER BY d.updated_at DESC LIMIT 200";args=new{};}
        else if(u.Role=="contractor"){sql+=" WHERE d.contractor_company_id=@company AND d.status<>'draft' ORDER BY d.updated_at DESC";args=new{company=u.CompanyId};}
        else{sql+=" WHERE d.owner_user_id=@user ORDER BY d.updated_at DESC";args=new{user=userId};}
        var rows=await c.QueryAsync<DraftDb>(new CommandDefinition(sql,args,cancellationToken:ct));return rows.Select(ToDto).ToList();
    }
    public async Task<object> DraftAsync(string id,string userId,bool audit=true,CancellationToken ct=default)
    {
        await using var c=database.OpenConnection();await c.OpenAsync(ct);var (u,d)=await AccessibleDraft(c,id,userId,ct);if(audit)await Audit(c,userId,"VIEW_TZ","tz",id,null,ct);return ToDto(d);
    }
    public async Task<object> CreateAsync(DraftCreate req,CancellationToken ct=default)
    {
        await using var c=database.OpenConnection();await c.OpenAsync(ct);var u=await User(c,req.UserId,ct);if(u.Role is not("customer" or "admin"))throw new ApiProblem(403,"Создавать ТЗ может заказчик или администратор.");var t=await templates.GetAsync(req.TemplateId,ct)??throw new ApiProblem(404,"Шаблон ТЗ не найден.");var payload=req.Payload.DeepClone().AsObject();if(req.PlannedAmount.HasValue)payload["planned_amount"]=req.PlannedAmount.Value;var v=quality.Validate(t,payload);var id=Guid.NewGuid();await c.ExecuteAsync(new CommandDefinition("INSERT INTO tz_drafts(id,title,template_id,payload,readiness,risks,owner_user_id,contractor_company_id,planned_amount,status) VALUES(@id,@title,@template,@payload::jsonb,@ready,@risks::jsonb,@user,@contractor,@amount,'draft')",new{id,title=req.Title,template=req.TemplateId,payload=payload.ToJsonString(),ready=v.Readiness,risks=JsonSerializer.Serialize(v.Risks),user=req.UserId,contractor=req.ContractorCompanyId,amount=req.PlannedAmount},cancellationToken:ct));var d=await GetDraftDb(c,id.ToString(),ct);await Revision(c,d,req.UserId,"CREATE",ct);await Audit(c,req.UserId,"CREATE_TZ","tz",id.ToString(),new JsonObject{{"template_id",req.TemplateId}},ct);return new{id=id.ToString(),status="draft",v.Readiness,v.Risks,v.Recommendations,v.FieldStatus};
    }
    public async Task<object> UpdateAsync(string id,DraftUpdate req,CancellationToken ct=default)
    {
        await using var c=database.OpenConnection();await c.OpenAsync(ct);var(u,d)=await AccessibleDraft(c,id,req.UserId,ct);if(u.Role=="contractor")throw new ApiProblem(403,"Подрядчик не редактирует поля ТЗ напрямую. Используйте обсуждение или запрос доработки.");if(u.Role=="customer"&&d.Status is not("draft" or "revision_requested"))throw new ApiProblem(409,"Редактирование доступно только до отправки или после запроса доработки.");var payload=req.Payload?.DeepClone().AsObject()??ParseObject(d.PayloadJson);var amount=req.PlannedAmount??GetDecimal(payload["planned_amount"])??d.PlannedAmount;if(amount.HasValue)payload["planned_amount"]=amount.Value;var title=req.Title??d.Title;var contractor=req.ContractorCompanyId??d.ContractorCompanyId;var t=await templates.GetAsync(d.TemplateId,ct)??throw new ApiProblem(404,"Шаблон ТЗ не найден.");var v=quality.Validate(t,payload);await c.ExecuteAsync(new CommandDefinition("UPDATE tz_drafts SET title=@title,payload=@payload::jsonb,readiness=@ready,risks=@risks::jsonb,contractor_company_id=@contractor,planned_amount=@amount,updated_at=now() WHERE id=@id::uuid",new{title,payload=payload.ToJsonString(),ready=v.Readiness,risks=JsonSerializer.Serialize(v.Risks),contractor,amount,id},cancellationToken:ct));var nd=await GetDraftDb(c,id,ct);await Revision(c,nd,req.UserId,"UPDATE",ct);await Audit(c,req.UserId,"UPDATE_TZ","tz",id,null,ct);return new{id,status=nd.Status,v.Readiness,v.Risks,v.Recommendations,v.FieldStatus};
    }
    public async Task<object> SubmitAsync(string id,SubmitRequest req,CancellationToken ct=default)
    {
        await using var c=database.OpenConnection();await c.OpenAsync(ct);var(u,d)=await AccessibleDraft(c,id,req.UserId,ct);if(u.Role is not("customer" or "admin"))throw new ApiProblem(403,"Отправлять ТЗ может заказчик.");if(d.OwnerUserId!=req.UserId&&u.Role!="admin")throw new ApiProblem(403,"Можно отправить только своё ТЗ.");if(d.Status is not("draft" or "revision_requested")&&u.Role!="admin")throw new ApiProblem(409,"Повторная отправка доступна после запроса доработки.");var payload=ParseObject(d.PayloadJson);payload["planned_amount"]=req.PlannedAmount;var t=await templates.GetAsync(d.TemplateId,ct)??throw new ApiProblem(404,"Шаблон ТЗ не найден.");var v=quality.Validate(t,payload);if(v.Readiness<75||v.Risks.Any(x=>x.Severity=="blocker"))throw new ApiProblem(409,$"ТЗ пока не готово к отправке: готовность {v.Readiness}%.");await c.ExecuteAsync(new CommandDefinition("UPDATE tz_drafts SET payload=@payload::jsonb,readiness=@ready,risks=@risks::jsonb,contractor_company_id=@contractor,planned_amount=@amount,status='submitted',submitted_at=now(),updated_at=now() WHERE id=@id::uuid",new{payload=payload.ToJsonString(),ready=v.Readiness,risks=JsonSerializer.Serialize(v.Risks),contractor=req.ContractorCompanyId,amount=req.PlannedAmount,id},cancellationToken:ct));var nd=await GetDraftDb(c,id,ct);await Revision(c,nd,req.UserId,"SUBMIT",ct);await Audit(c,req.UserId,"SUBMIT_TZ","tz",id,new JsonObject{{"contractor_company_id",req.ContractorCompanyId},{"planned_amount",req.PlannedAmount}},ct);return new{id,status="submitted",package_available=true,v.Readiness,v.Risks,v.Recommendations,v.FieldStatus};
    }
    public async Task<object> SetStatusAsync(string id,StatusRequest req,CancellationToken ct=default)
    {
        var allowed=new[]{"accepted","revision_requested","rejected","completed"};if(!allowed.Contains(req.Status))throw new ApiProblem(400,"Недопустимое состояние ТЗ.");await using var c=database.OpenConnection();await c.OpenAsync(ct);var(u,_)=await AccessibleDraft(c,id,req.UserId,ct);if(u.Role is not("contractor" or "admin"))throw new ApiProblem(403,"Состояние меняет подрядчик или администратор.");await c.ExecuteAsync(new CommandDefinition("UPDATE tz_drafts SET status=@status,updated_at=now() WHERE id=@id::uuid",new{status=req.Status,id},cancellationToken:ct));var nd=await GetDraftDb(c,id,ct);await Revision(c,nd,req.UserId,"STATUS_"+req.Status.ToUpperInvariant(),ct);await Audit(c,req.UserId,"CHANGE_STATUS","tz",id,new JsonObject{{"status",req.Status},{"comment",req.Comment}},ct);if(!string.IsNullOrWhiteSpace(req.Comment))await c.ExecuteAsync(new CommandDefinition("INSERT INTO tz_messages(id,draft_id,sender_user_id,body) VALUES(@mid,@id::uuid,@user,@body)",new{mid=Guid.NewGuid(),id,user=req.UserId,body=req.Comment},cancellationToken:ct));return new{id,status=req.Status};
    }
    public async Task<object> DeleteAsync(string id,string userId,CancellationToken ct=default){await using var c=database.OpenConnection();await c.OpenAsync(ct);var(u,d)=await AccessibleDraft(c,id,userId,ct);if(u.Role!="admin"&&!(u.Role=="customer"&&d.OwnerUserId==userId&&d.Status=="draft"))throw new ApiProblem(403,"Удаление доступно администратору или владельцу черновика.");await Audit(c,userId,"DELETE_TZ","tz",id,new JsonObject{{"title",d.Title}},ct);await c.ExecuteAsync(new CommandDefinition("DELETE FROM tz_drafts WHERE id=@id::uuid",new{id},cancellationToken:ct));return new{ok=true};}

    public async Task<List<dynamic>> MessagesAsync(string id,string userId,CancellationToken ct=default){await using var c=database.OpenConnection();await c.OpenAsync(ct);await AccessibleDraft(c,id,userId,ct);return(await c.QueryAsync(new CommandDefinition("SELECT m.id::text,m.body,m.created_at,m.sender_user_id,u.display_name,u.role FROM tz_messages m JOIN users u ON u.user_id=m.sender_user_id WHERE m.draft_id=@id::uuid ORDER BY m.created_at",new{id},cancellationToken:ct))).ToList();}
    public async Task<object> SendMessageAsync(string id,MessageCreate req,CancellationToken ct=default){await using var c=database.OpenConnection();await c.OpenAsync(ct);await AccessibleDraft(c,id,req.UserId,ct);var mid=Guid.NewGuid();await c.ExecuteAsync(new CommandDefinition("INSERT INTO tz_messages(id,draft_id,sender_user_id,body) VALUES(@mid,@id::uuid,@user,@body)",new{mid,id,user=req.UserId,body=req.Body},cancellationToken:ct));await Audit(c,req.UserId,"SEND_MESSAGE","tz",id,new JsonObject{{"message_id",mid.ToString()}},ct);return new{id=mid.ToString(),ok=true};}
    public async Task<List<object>> HistoryAsync(string id,string userId,CancellationToken ct=default)
    {
        await using var c=database.OpenConnection();await c.OpenAsync(ct);var(_,d)=await AccessibleDraft(c,id,userId,ct);var t=await templates.GetAsync(d.TemplateId,ct);var labels=new Dictionary<string,string>();if(t!=null)foreach(var s in t["sections"]?.AsArray().OfType<JsonObject>()??[])foreach(var f in s["fields"]?.AsArray().OfType<JsonObject>()??[])labels[Text(f["key"])]=Text(f["label"]);
        var rows=(await c.QueryAsync<RevisionDb>(new CommandDefinition("SELECT r.version,r.action,r.payload::text payload_json,r.readiness,r.created_at,r.user_id,u.display_name FROM tz_revisions r LEFT JOIN users u ON u.user_id=r.user_id WHERE r.draft_id=@id::uuid ORDER BY r.version",new{id},cancellationToken:ct))).ToList();var result=new List<object>();var prev=new JsonObject();foreach(var r in rows){var current=ParseObject(r.PayloadJson);var changed=prev.Select(x=>x.Key).Union(current.Select(x=>x.Key)).Where(k=>!JsonEqual(prev[k],current[k])).Select(k=>labels.GetValueOrDefault(k,k)).Take(12).ToArray();result.Add(new{r.Version,r.Action,r.Readiness,r.CreatedAt,r.UserId,r.DisplayName,changed_fields=changed});prev=current;}result.Reverse();return result;
    }
    public async Task<object> AnalyticsAsync(string userId,CancellationToken ct=default)
    {
        await using var c=database.OpenConnection();await c.OpenAsync(ct);var u=await User(c,userId,ct);if(u.Role!="admin")throw new ApiProblem(403,"Аналитика доступна администратору.");
        var counts=await c.QuerySingleAsync(new CommandDefinition("""
            SELECT (SELECT count(*) FROM companies) companies,
                   (SELECT count(*) FROM contracts) contracts,
                   (SELECT count(*) FROM products) products,
                   (SELECT count(DISTINCT calc_id) FROM calculations) calculations,
                   (SELECT count(*) FROM tz_drafts) drafts,
                   (SELECT count(*) FROM tz_drafts WHERE status='submitted') submitted,
                   (SELECT count(*) FROM tz_drafts WHERE status='completed') completed,
                   (SELECT count(*) FROM contractor_reviews) reviews,
                   (SELECT count(*) FROM ai_requests) ai_requests,
                   (SELECT count(*) FROM users WHERE is_banned=false) users,
                   (SELECT coalesce(round(avg(readiness),1),0) FROM tz_drafts) avg_readiness,
                   (SELECT coalesce(sum(planned_amount),0) FROM tz_drafts WHERE planned_amount IS NOT NULL) planned_total
            """,cancellationToken:ct));
        var popular=(await c.QueryAsync(new CommandDefinition("SELECT product_name,count(DISTINCT calc_id) n FROM calculations GROUP BY product_name ORDER BY n DESC NULLS LAST LIMIT 8",cancellationToken:ct))).ToList();
        var top=(await c.QueryAsync(new CommandDefinition("""
            SELECT c.company_id,c.name,coalesce(round(avg(r.rating)::numeric,2),c.rating,0) rating,count(r.id) reviews,
                   count(DISTINCT d.id) tasks,count(DISTINCT d.id) FILTER(WHERE d.status='completed') completed
            FROM companies c LEFT JOIN contractor_reviews r ON r.company_id=c.company_id LEFT JOIN tz_drafts d ON d.contractor_company_id=c.company_id
            GROUP BY c.company_id,c.name,c.rating ORDER BY rating DESC,reviews DESC,tasks DESC LIMIT 8
            """,cancellationToken:ct))).ToList();
        var statuses=(await c.QueryAsync(new CommandDefinition("SELECT status,count(*) n FROM tz_drafts GROUP BY status ORDER BY n DESC",cancellationToken:ct))).ToList();
        var recent=(await c.QueryAsync(new CommandDefinition("SELECT a.action,a.created_at,u.display_name FROM audit_logs a LEFT JOIN users u ON u.user_id=a.user_id ORDER BY a.created_at DESC LIMIT 12",cancellationToken:ct))).ToList();
        await Audit(c,userId,"VIEW_ANALYTICS","analytics",null,null,ct);
        return new{counts.companies,counts.contracts,counts.products,counts.calculations,counts.drafts,counts.submitted,counts.completed,counts.reviews,counts.ai_requests,counts.users,counts.avg_readiness,counts.planned_total,popular_products=popular,top_companies=top,statuses,recent_activity=recent};
    }
    public async Task<List<dynamic>> AuditLogAsync(string userId,int limit,CancellationToken ct=default){await using var c=database.OpenConnection();await c.OpenAsync(ct);var u=await User(c,userId,ct);if(u.Role!="admin")throw new ApiProblem(403,"Доступно только администратору.");return(await c.QueryAsync(new CommandDefinition("SELECT a.id,a.action,a.entity_type,a.entity_id,a.details::text details,a.created_at,a.user_id,u.display_name FROM audit_logs a LEFT JOIN users u ON u.user_id=a.user_id ORDER BY a.created_at DESC LIMIT @limit",new{limit=Math.Clamp(limit,1,1000)},cancellationToken:ct))).ToList();}
    public async Task<object> BanAsync(string target,AdminBanRequest req,CancellationToken ct=default){await using var c=database.OpenConnection();await c.OpenAsync(ct);var u=await User(c,req.ActorUserId,ct);if(u.Role!="admin")throw new ApiProblem(403,"Доступно только администратору.");if(target==req.ActorUserId)throw new ApiProblem(400,"Нельзя заблокировать собственный профиль.");var n=await c.ExecuteAsync(new CommandDefinition("UPDATE users SET is_banned=@b WHERE user_id=@target",new{b=req.Banned,target},cancellationToken:ct));if(n==0)throw new ApiProblem(404,"Пользователь не найден.");await Audit(c,req.ActorUserId,req.Banned?"BAN_USER":"UNBAN_USER","user",target,null,ct);return new{ok=true,banned=req.Banned};}
    public async Task<List<dynamic>> CompanyReviewsAsync(string companyId,CancellationToken ct=default)
    {
        await using var c=database.OpenConnection();
        await c.OpenAsync(ct);
        return (await c.QueryAsync(new CommandDefinition("SELECT r.id::text,r.draft_id::text,r.rating,r.quality_rating,r.timeliness_rating,r.communication_rating,r.price_rating,r.comment,r.created_at,r.author_user_id,u.display_name author_name FROM contractor_reviews r JOIN users u ON u.user_id=r.author_user_id WHERE r.company_id=@company ORDER BY r.created_at DESC LIMIT 100",new{company=companyId},cancellationToken:ct))).ToList();
    }
    public async Task<object> AddReviewAsync(string draftId,ContractorReviewCreate req,CancellationToken ct=default)
    {
        static void ValidateRating(int value,string name){if(value<1||value>5)throw new ApiProblem(400,$"Оценка «{name}» должна быть от 1 до 5.");}
        ValidateRating(req.QualityRating,"качество");
        ValidateRating(req.TimelinessRating,"сроки");
        ValidateRating(req.CommunicationRating,"взаимодействие");
        ValidateRating(req.PriceRating,"соответствие стоимости");
        var calculatedRating=(int)Math.Round((req.QualityRating+req.TimelinessRating+req.CommunicationRating+req.PriceRating)/4.0,MidpointRounding.AwayFromZero);
        await using var c=database.OpenConnection();await c.OpenAsync(ct);
        var(u,d)=await AccessibleDraft(c,draftId,req.UserId,ct);
        if(u.Role!="customer"&&u.Role!="admin")throw new ApiProblem(403,"Оставлять отзыв может заказчик.");
        if(u.Role!="admin"&&d.OwnerUserId!=req.UserId)throw new ApiProblem(403,"Можно оценить только собственное ТЗ.");
        if(d.Status!="completed")throw new ApiProblem(409,"Отзыв доступен после завершения работ.");
        if(string.IsNullOrWhiteSpace(d.ContractorCompanyId))throw new ApiProblem(409,"В ТЗ не выбран подрядчик.");
        var exists=await c.ExecuteScalarAsync<int>(new CommandDefinition("SELECT count(*) FROM contractor_reviews WHERE draft_id=@id::uuid",new{id=draftId},cancellationToken:ct));
        if(exists>0)throw new ApiProblem(409,"Отзыв по этому ТЗ уже оставлен.");
        var rid=Guid.NewGuid();var comment=string.IsNullOrWhiteSpace(req.Comment)?null:req.Comment.Trim();
        await c.ExecuteAsync(new CommandDefinition("INSERT INTO contractor_reviews(id,draft_id,company_id,author_user_id,rating,quality_rating,timeliness_rating,communication_rating,price_rating,comment) VALUES(@rid,@draft::uuid,@company,@user,@rating,@quality,@timeliness,@communication,@price,@comment)",new{rid,draft=draftId,company=d.ContractorCompanyId,user=req.UserId,rating=calculatedRating,quality=req.QualityRating,timeliness=req.TimelinessRating,communication=req.CommunicationRating,price=req.PriceRating,comment},cancellationToken:ct));
        await Audit(c,req.UserId,"ADD_CONTRACTOR_REVIEW","contractor_review",rid.ToString(),new JsonObject{{"company_id",d.ContractorCompanyId},{"rating",calculatedRating},{"quality_rating",req.QualityRating},{"timeliness_rating",req.TimelinessRating},{"communication_rating",req.CommunicationRating},{"price_rating",req.PriceRating}},ct);
        return new{ok=true,id=rid.ToString(),company_id=d.ContractorCompanyId,rating=calculatedRating,quality_rating=req.QualityRating,timeliness_rating=req.TimelinessRating,communication_rating=req.CommunicationRating,price_rating=req.PriceRating,comment};
    }

    public async Task<object> AuditEventAsync(AuditEvent req,CancellationToken ct=default){await using var c=database.OpenConnection();await c.OpenAsync(ct);await User(c,req.UserId,ct);await Audit(c,req.UserId,req.Action,req.EntityType,req.EntityId,req.Details,ct);return new{ok=true};}

    public async Task<(JsonObject Draft,JsonObject Template)> DraftForPackageAsync(string id,string userId,CancellationToken ct=default){await using var c=database.OpenConnection();await c.OpenAsync(ct);var(_,d)=await AccessibleDraft(c,id,userId,ct);var t=await templates.GetAsync(d.TemplateId,ct)??throw new ApiProblem(404,"Шаблон не найден.");await Audit(c,userId,"DOWNLOAD_PACKAGE","tz",id,null,ct);return(ToJson(d),t);}

    private async Task<(UserDb User,DraftDb Draft)> AccessibleDraft(Npgsql.NpgsqlConnection c,string id,string userId,CancellationToken ct){var u=await User(c,userId,ct);var d=await GetDraftDb(c,id,ct);if(u.Role!="admin"&&d.OwnerUserId!=u.UserId&&!(u.Role=="contractor"&&!string.IsNullOrWhiteSpace(u.CompanyId)&&d.ContractorCompanyId==u.CompanyId))throw new ApiProblem(403,"Нет доступа к этому ТЗ.");return(u,d);}
    private static string BaseDraftSql()=>"SELECT d.id::text id,d.title,d.template_id,t.name template_name,d.payload::text payload_json,d.readiness,d.risks::text risks_json,d.owner_user_id,d.contractor_company_id,c.name contractor_name,d.planned_amount,d.status,d.submitted_at,d.created_at,d.updated_at,ou.display_name owner_name FROM tz_drafts d JOIN tz_templates t ON t.template_id=d.template_id LEFT JOIN companies c ON c.company_id=d.contractor_company_id LEFT JOIN users ou ON ou.user_id=d.owner_user_id";
    private static async Task<UserDb> User(Npgsql.NpgsqlConnection c,string id,CancellationToken ct){var u=await c.QuerySingleOrDefaultAsync<UserDb>(new CommandDefinition("SELECT user_id,display_name,role,company_id,email,is_banned FROM users WHERE user_id=@id",new{id},cancellationToken:ct));if(u==null)throw new ApiProblem(401,"Профиль не найден.");if(u.IsBanned)throw new ApiProblem(403,"Профиль заблокирован администратором.");return u;}
    private static async Task<DraftDb> GetDraftDb(Npgsql.NpgsqlConnection c,string id,CancellationToken ct){var d=await c.QuerySingleOrDefaultAsync<DraftDb>(new CommandDefinition(BaseDraftSql()+" WHERE d.id=@id::uuid",new{id},cancellationToken:ct));return d??throw new ApiProblem(404,"ТЗ не найдено.");}
    private static object ToDto(DraftDb d)=>new{id=d.Id,d.Title,d.TemplateId,d.TemplateName,payload=ParseObject(d.PayloadJson),d.Readiness,risks=JsonNode.Parse(d.RisksJson)??new JsonArray(),d.OwnerUserId,d.OwnerName,d.ContractorCompanyId,d.ContractorName,d.PlannedAmount,d.Status,d.SubmittedAt,d.CreatedAt,d.UpdatedAt};
    private static JsonObject ToJson(DraftDb d)=>new(){{"id",d.Id},{"title",d.Title},{"template_id",d.TemplateId},{"template_name",d.TemplateName},{"payload",ParseObject(d.PayloadJson)},{"readiness",d.Readiness},{"risks",JsonNode.Parse(d.RisksJson)??new JsonArray()},{"owner_user_id",d.OwnerUserId},{"contractor_company_id",d.ContractorCompanyId},{"contractor_name",d.ContractorName},{"planned_amount",d.PlannedAmount},{"status",d.Status}};
    private static async Task Revision(Npgsql.NpgsqlConnection c,DraftDb d,string user,string action,CancellationToken ct){var v=await c.ExecuteScalarAsync<int>(new CommandDefinition("SELECT coalesce(max(version),0)+1 FROM tz_revisions WHERE draft_id=@id::uuid",new{id=d.Id},cancellationToken:ct));await c.ExecuteAsync(new CommandDefinition("INSERT INTO tz_revisions(draft_id,version,user_id,action,title,payload,readiness) VALUES(@id::uuid,@v,@user,@action,@title,@payload::jsonb,@ready)",new{id=d.Id,v,user,action,title=d.Title,payload=d.PayloadJson,ready=d.Readiness},cancellationToken:ct));}
    private static Task Audit(Npgsql.NpgsqlConnection c,string user,string action,string type,string? id,JsonObject? details,CancellationToken ct)=>c.ExecuteAsync(new CommandDefinition("INSERT INTO audit_logs(user_id,action,entity_type,entity_id,details) VALUES(@user,@action,@type,@id,@details::jsonb)",new{user,action,type,id,details=(details??new JsonObject()).ToJsonString()},cancellationToken:ct));
    private static JsonObject ParseObject(string? s){try{return JsonNode.Parse(string.IsNullOrWhiteSpace(s)?"{}":s)?.AsObject()??new JsonObject();}catch{return new JsonObject();}}
    private static decimal? GetDecimal(JsonNode? n)=>n is JsonValue v&&v.TryGetValue<decimal>(out var d)?d:null;private static bool JsonEqual(JsonNode? a,JsonNode? b)=>JsonSerializer.Serialize(a)==JsonSerializer.Serialize(b);private static string Text(JsonNode? n)=>n is JsonValue v&&v.TryGetValue<string>(out var s)?s??"":n?.ToString()??"";

    private sealed class UserDb{public string UserId{get;set;}="";public string DisplayName{get;set;}="";public string Role{get;set;}="";public string? CompanyId{get;set;}public string? Email{get;set;}public bool IsBanned{get;set;}}
    private sealed class DraftDb{public string Id{get;set;}="";public string Title{get;set;}="";public string TemplateId{get;set;}="";public string TemplateName{get;set;}="";public string PayloadJson{get;set;}="{}";public int Readiness{get;set;}public string RisksJson{get;set;}="[]";public string OwnerUserId{get;set;}="";public string? OwnerName{get;set;}public string? ContractorCompanyId{get;set;}public string? ContractorName{get;set;}public decimal? PlannedAmount{get;set;}public string Status{get;set;}="draft";public DateTime? SubmittedAt{get;set;}public DateTime CreatedAt{get;set;}public DateTime UpdatedAt{get;set;}}
    private sealed class RevisionDb{public int Version{get;set;}public string Action{get;set;}="";public string PayloadJson{get;set;}="{}";public int Readiness{get;set;}public DateTime CreatedAt{get;set;}public string UserId{get;set;}="";public string? DisplayName{get;set;}}
}

public sealed class ApiProblem(int statusCode,string message):Exception(message){public int StatusCode{get;}=statusCode;}
