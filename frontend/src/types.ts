export type PageKey = 'home' | 'constructor' | 'drafts' | 'profile' | 'analytics' | 'admin'
export type UserRole = 'customer' | 'contractor' | 'admin'
export interface UserProfile { user_id:string; display_name:string; role:UserRole; company_id?:string; company_name?:string; email?:string; full_name?:string; position?:string; department?:string; phone?:string; company_short_name?:string; company_full_name?:string; inn?:string; kpp?:string; ogrn?:string; legal_address?:string; actual_address?:string; signatory_name?:string; signatory_position?:string; bank_details?:string; provided_services?:string; updated_at?:string }
export interface CustomerOption {user_id:string;display_name:string;email?:string}
export interface DemoUser { user_id:string; display_name:string; role:UserRole; company_id?:string; company_name?:string; email?:string; is_banned:boolean }
export interface ProductMatch { product_id:string; parent_product_id?:string; product_name:string; kind?:string; kind_label?:string; parent_name?:string; unit?:string; unit_price?:number; score:number; reason:string; evidence?:Array<{text:string;unit?:string}> }
export interface CatalogEntry { catalog_id:string; product_id:string; name:string; kind:string; product_name:string; unit?:string; unit_price?:number; score:number; reason:string }
export interface CompanyMatch {
  company_id:string
  name:string
  rating?:number
  score:number
  reason:string
  contract_count?:number
  historical_work_count?:number
  coverage_percent?:number
  estimated_price?:number
  requested_count?:number
  matched?:number
  review_average?:number
  review_count?:number
  effective_rating?:number
  quality_average?:number
  timeliness_average?:number
  communication_average?:number
  price_average?:number
  reviews?:Array<{rating:number;quality_rating?:number;timeliness_rating?:number;communication_rating?:number;price_rating?:number;comment?:string;created_at:string;author_name:string}>
}
export interface SimilarWork { calc_id:string; calc_name:string; company_name?:string; product_name?:string; start_date?:string; end_date?:string; stage_count:number }
export interface AgentResponse { intent:string; answer:string; extracted:Record<string,unknown>; products:ProductMatch[]; companies:CompanyMatch[]; top_contractor?:CompanyMatch; contractor_explanation?:string; similar_works:SimilarWork[]; related_services:string[]; recommended_template_id?:string; recommended_fields:Record<string,unknown>; ollama_used:boolean }
export interface TemplateSummary { template_id:string; name:string; description:string; source_file:string }
export interface ShowIf { field:string; equals?:unknown; contains?:string }
export interface TemplateField { key:string; label:string; type:'text'|'textarea'|'date'|'number'|'boolean'|'select'|'multiselect'|'stage_select'; required?:boolean; options?:string[]; show_if?:ShowIf; placeholder?:string }
export interface TemplateSection { key:string; title:string; weight:number; fields:TemplateField[] }
export interface TemplateSchema { id:string; name:string; description:string; source_file:string; sections:TemplateSection[]; default_stages:string[]; recommended_source_data:string[] }
export interface ValidationResult { readiness:number; risks:Array<{id?:string;severity:string;message:string}>; recommendations:string[]; field_status:Record<string,string> }
export interface Company {company_id:string;name:string;info?:string;services?:string;rating?:number;review_average?:number;review_count?:number;quality_average?:number;timeliness_average?:number;communication_average?:number;price_average?:number;contract_count?:number;historical_work_count?:number;completed_tasks?:number}
export interface DraftRow {id:string;title:string;template_id:string;template_name:string;payload:Record<string,any>;readiness:number;risks:any[];owner_user_id:string;owner_name?:string;contractor_company_id?:string;contractor_name?:string;planned_amount?:number;status:string;submitted_at?:string;created_at:string;updated_at:string}
export interface ChatMessage {id:string;body:string;created_at:string;sender_user_id:string;display_name:string;role:UserRole}
export interface Revision {version:number;action:string;readiness:number;created_at:string;user_id:string;display_name?:string;changed_fields?:string[]}
export interface CostLine {name:string;unit:string;quantity:number;unit_price:number;amount:number;comment:string}
export interface CostFactor {name:string;coefficient:number;amount:number;reason:string}
export interface MarketReference {title:string;source:string;url:string;amount?:number;note:string}
export interface CostEstimate {min_amount:number;expected_amount:number;max_amount:number;line_items:CostLine[];factors:CostFactor[];sources:MarketReference[];disclaimer:string;basis:string}
export interface AssistantChange {field:string;label:string;old_value:any;new_value:any}
export interface ConstructorAssistantResponse {answer:string;payload:Record<string,any>;changes:AssistantChange[];validation:ValidationResult;cost_estimate:CostEstimate;ai_model_used:boolean}

export interface ContractorReview {id:string;draft_id:string;rating:number;quality_rating?:number;timeliness_rating?:number;communication_rating?:number;price_rating?:number;comment?:string;created_at:string;author_user_id:string;author_name:string}
