CREATE EXTENSION IF NOT EXISTS pg_trgm;

CREATE TABLE IF NOT EXISTS companies (
    company_id text PRIMARY KEY,
    name text NOT NULL,
    info text,
    services text,
    rating numeric(3,2)
);

CREATE TABLE IF NOT EXISTS contracts (
    contract_id text PRIMARY KEY,
    contract_number text,
    company_id text REFERENCES companies(company_id)
);

CREATE TABLE IF NOT EXISTS products (
    product_id text PRIMARY KEY,
    product_name text NOT NULL
);

CREATE TABLE IF NOT EXISTS contract_products (
    company_id text REFERENCES companies(company_id),
    contract_id text REFERENCES contracts(contract_id),
    product_id text REFERENCES products(product_id),
    product_name text,
    PRIMARY KEY (contract_id, product_id)
);

CREATE TABLE IF NOT EXISTS product_operations (
    operation_id text PRIMARY KEY,
    product_id text REFERENCES products(product_id),
    product_name text,
    operation_name text NOT NULL
);

CREATE TABLE IF NOT EXISTS product_prices (
    price_id text NOT NULL,
    product_id text REFERENCES products(product_id),
    product_name text,
    price_name text,
    measurement_name text,
    measurement_type text,
    PRIMARY KEY (product_id, price_id)
);

CREATE TABLE IF NOT EXISTS calculations (
    row_id bigserial PRIMARY KEY,
    company_id text,
    contract_id text,
    calc_id text,
    calc_name text,
    calc_start_date date,
    calc_end_date date,
    product_id text,
    product_name text,
    stage_id text,
    parent_stage_id text,
    stage_name text,
    stage_start_date date,
    stage_end_date date,
    stage_order_num integer,
    stage_documentation_list text,
    UNIQUE(calc_id, stage_id)
);

CREATE TABLE IF NOT EXISTS tz_templates (
    template_id text PRIMARY KEY,
    name text NOT NULL,
    description text,
    source_file text,
    schema_json jsonb NOT NULL
);

CREATE TABLE IF NOT EXISTS users (
    user_id text PRIMARY KEY,
    display_name text NOT NULL,
    role text NOT NULL CHECK (role IN ('customer','contractor','admin')),
    company_id text REFERENCES companies(company_id),
    email text,
    is_banned boolean NOT NULL DEFAULT false,
    created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS user_profiles (
    user_id text PRIMARY KEY REFERENCES users(user_id) ON DELETE CASCADE,
    full_name text,
    position text,
    department text,
    phone text,
    company_short_name text,
    company_full_name text,
    inn text,
    kpp text,
    ogrn text,
    legal_address text,
    actual_address text,
    signatory_name text,
    signatory_position text,
    bank_details text,
    extra jsonb NOT NULL DEFAULT '{}'::jsonb,
    updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS tz_drafts (
    id uuid PRIMARY KEY,
    title text NOT NULL,
    template_id text REFERENCES tz_templates(template_id),
    payload jsonb NOT NULL DEFAULT '{}'::jsonb,
    readiness integer NOT NULL DEFAULT 0,
    risks jsonb NOT NULL DEFAULT '[]'::jsonb,
    owner_user_id text REFERENCES users(user_id),
    contractor_company_id text REFERENCES companies(company_id),
    planned_amount numeric(18,2),
    status text NOT NULL DEFAULT 'draft',
    submitted_at timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS tz_messages (
    id uuid PRIMARY KEY,
    draft_id uuid REFERENCES tz_drafts(id) ON DELETE CASCADE,
    sender_user_id text REFERENCES users(user_id),
    body text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS tz_revisions (
    id bigserial PRIMARY KEY,
    draft_id uuid REFERENCES tz_drafts(id) ON DELETE CASCADE,
    version integer NOT NULL,
    user_id text REFERENCES users(user_id),
    action text NOT NULL,
    title text,
    payload jsonb NOT NULL DEFAULT '{}'::jsonb,
    readiness integer NOT NULL DEFAULT 0,
    created_at timestamptz NOT NULL DEFAULT now(),
    UNIQUE(draft_id,version)
);

CREATE TABLE IF NOT EXISTS constructor_ai_messages (
    id uuid PRIMARY KEY,
    draft_id uuid REFERENCES tz_drafts(id) ON DELETE CASCADE,
    user_id text REFERENCES users(user_id),
    role text NOT NULL CHECK (role IN ('user','assistant')),
    body text NOT NULL,
    changes jsonb NOT NULL DEFAULT '[]'::jsonb,
    created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS cost_estimates (
    id uuid PRIMARY KEY,
    draft_id uuid REFERENCES tz_drafts(id) ON DELETE CASCADE,
    template_id text REFERENCES tz_templates(template_id),
    amount_min numeric(18,2) NOT NULL,
    amount_expected numeric(18,2) NOT NULL,
    amount_max numeric(18,2) NOT NULL,
    breakdown jsonb NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now()
);


CREATE TABLE IF NOT EXISTS contractor_reviews (
    id uuid PRIMARY KEY,
    draft_id uuid NOT NULL UNIQUE REFERENCES tz_drafts(id) ON DELETE CASCADE,
    company_id text NOT NULL REFERENCES companies(company_id),
    author_user_id text NOT NULL REFERENCES users(user_id),
    rating integer NOT NULL CHECK (rating BETWEEN 1 AND 5),
    quality_rating integer CHECK (quality_rating BETWEEN 1 AND 5),
    timeliness_rating integer CHECK (timeliness_rating BETWEEN 1 AND 5),
    communication_rating integer CHECK (communication_rating BETWEEN 1 AND 5),
    price_rating integer CHECK (price_rating BETWEEN 1 AND 5),
    comment text,
    created_at timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS idx_contractor_reviews_company ON contractor_reviews(company_id, created_at DESC);

CREATE TABLE IF NOT EXISTS audit_logs (
    id bigserial PRIMARY KEY,
    user_id text REFERENCES users(user_id),
    action text NOT NULL,
    entity_type text NOT NULL,
    entity_id text,
    details jsonb NOT NULL DEFAULT '{}'::jsonb,
    created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS ai_requests (
    id bigserial PRIMARY KEY,
    query text NOT NULL,
    intent text,
    selected_product_id text,
    response_json jsonb,
    user_id text,
    created_at timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS idx_company_services_trgm ON companies USING gin (services gin_trgm_ops);
CREATE INDEX IF NOT EXISTS idx_product_name_trgm ON products USING gin (product_name gin_trgm_ops);
CREATE INDEX IF NOT EXISTS idx_price_name_trgm ON product_prices USING gin (price_name gin_trgm_ops);
CREATE INDEX IF NOT EXISTS idx_operation_name_trgm ON product_operations USING gin (operation_name gin_trgm_ops);
CREATE INDEX IF NOT EXISTS idx_calc_name_trgm ON calculations USING gin (calc_name gin_trgm_ops);
CREATE INDEX IF NOT EXISTS idx_stage_name_trgm ON calculations USING gin (stage_name gin_trgm_ops);
CREATE INDEX IF NOT EXISTS idx_tz_owner ON tz_drafts(owner_user_id);
CREATE INDEX IF NOT EXISTS idx_tz_contractor ON tz_drafts(contractor_company_id);
CREATE INDEX IF NOT EXISTS idx_tz_status ON tz_drafts(status);
CREATE INDEX IF NOT EXISTS idx_ai_constructor_draft ON constructor_ai_messages(draft_id, created_at);
CREATE INDEX IF NOT EXISTS idx_audit_created ON audit_logs(created_at DESC);
