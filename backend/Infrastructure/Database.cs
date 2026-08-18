using System.Text.Json;
using Dapper;
using Npgsql;

namespace Prostor.Api.Infrastructure;

public sealed class Database(IConfiguration configuration, ILogger<Database> logger)
{
    private readonly string _dataDir = configuration["DATA_DIR"] ?? Environment.GetEnvironmentVariable("DATA_DIR") ?? "/app/data";
    private readonly string _dbDir = configuration["DB_DIR"] ?? Environment.GetEnvironmentVariable("DB_DIR") ?? "/app/db";
    private readonly string _connectionString = BuildConnectionString(configuration["DATABASE_URL"] ?? Environment.GetEnvironmentVariable("DATABASE_URL") ?? "postgresql://prostor:prostor@postgres:5432/prostor");

    public NpgsqlConnection OpenConnection() => new(_connectionString);

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(configuration["GENERATED_DIR"] ?? Environment.GetEnvironmentVariable("GENERATED_DIR") ?? "/app/generated");
        await WaitForDatabaseAsync(ct);
        await EnsureRuntimeSchemaAsync(ct);
        var autoSeed = !string.Equals(configuration["AUTO_SEED"] ?? Environment.GetEnvironmentVariable("AUTO_SEED"), "false", StringComparison.OrdinalIgnoreCase);
        if (autoSeed)
        {
            var counts = await SeedAsync(ct);
            logger.LogInformation("PROSTOR database seeded: {Counts}", JsonSerializer.Serialize(counts));
        }
    }

    private async Task WaitForDatabaseAsync(CancellationToken ct)
    {
        Exception? last = null;
        for (var attempt = 1; attempt <= 20; attempt++)
        {
            try
            {
                await using var conn = OpenConnection();
                await conn.OpenAsync(ct);
                await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT 1", cancellationToken: ct));
                return;
            }
            catch (Exception ex)
            {
                last = ex;
                logger.LogWarning("Database is not available yet, attempt {Attempt}/20: {Message}", attempt, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
        }
        throw new InvalidOperationException("Не удалось подключиться к PostgreSQL.", last);
    }

    private async Task EnsureRuntimeSchemaAsync(CancellationToken ct)
    {
        await using var conn = OpenConnection();
        await conn.OpenAsync(ct);

        // Apply the complete idempotent schema on every start. This also repairs
        // an existing Docker volume created by an older project version.
        var schemaPath = Path.Combine(_dbDir, "init.sql");
        if (File.Exists(schemaPath))
        {
            var baseSchema = await File.ReadAllTextAsync(schemaPath, ct);
            await conn.ExecuteAsync(new CommandDefinition(baseSchema, cancellationToken: ct));
        }

        const string compatibilitySql = """
        ALTER TABLE IF EXISTS tz_drafts ADD COLUMN IF NOT EXISTS owner_user_id text;
        ALTER TABLE IF EXISTS tz_drafts ADD COLUMN IF NOT EXISTS contractor_company_id text;
        ALTER TABLE IF EXISTS tz_drafts ADD COLUMN IF NOT EXISTS planned_amount numeric(18,2);
        ALTER TABLE IF EXISTS tz_drafts ADD COLUMN IF NOT EXISTS status text NOT NULL DEFAULT 'draft';
        ALTER TABLE IF EXISTS tz_drafts ADD COLUMN IF NOT EXISTS submitted_at timestamptz;
        ALTER TABLE IF EXISTS ai_requests ADD COLUMN IF NOT EXISTS user_id text;
        ALTER TABLE IF EXISTS ai_requests ADD COLUMN IF NOT EXISTS intent text;
        ALTER TABLE IF EXISTS ai_requests ADD COLUMN IF NOT EXISTS selected_product_id text;
        ALTER TABLE IF EXISTS ai_requests ADD COLUMN IF NOT EXISTS response_json jsonb;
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
            comment text,
            created_at timestamptz NOT NULL DEFAULT now()
        );
        ALTER TABLE contractor_reviews ADD COLUMN IF NOT EXISTS quality_rating integer;
        ALTER TABLE contractor_reviews ADD COLUMN IF NOT EXISTS timeliness_rating integer;
        ALTER TABLE contractor_reviews ADD COLUMN IF NOT EXISTS communication_rating integer;
        ALTER TABLE contractor_reviews ADD COLUMN IF NOT EXISTS price_rating integer;
        UPDATE contractor_reviews SET quality_rating=COALESCE(quality_rating,rating), timeliness_rating=COALESCE(timeliness_rating,rating), communication_rating=COALESCE(communication_rating,rating), price_rating=COALESCE(price_rating,rating);
        CREATE INDEX IF NOT EXISTS idx_contractor_reviews_company ON contractor_reviews(company_id, created_at DESC);
        CREATE INDEX IF NOT EXISTS idx_ai_constructor_draft ON constructor_ai_messages(draft_id, created_at);
        """;
        await conn.ExecuteAsync(new CommandDefinition(compatibilitySql, cancellationToken: ct));
    }

    public async Task<Dictionary<string, int>> SeedAsync(CancellationToken ct = default)
    {
        var companies = LoadArray("seed/companies.json");
        var contracts = LoadArray("seed/contracts.json");
        var calculations = LoadArray("seed/calculations.json");
        var contractProducts = LoadArray("seed/contract_products.json");
        var prices = LoadArray("seed/product_prices.json");
        var operations = LoadArray("seed/product_operations.json");
        var templates = LoadArray("templates/tz_templates.json");

        var products = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in contractProducts.Concat(prices).Concat(operations).Concat(calculations))
        {
            var id = S(row, "product_id");
            var name = S(row, "product_name");
            if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(name)) products[id] = name;
        }

        await using var conn = OpenConnection();
        await conn.OpenAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        foreach (var r in companies)
            await conn.ExecuteAsync(new CommandDefinition("""
                INSERT INTO companies(company_id,name,info,services,rating)
                VALUES(@id,@name,@info,@services,@rating)
                ON CONFLICT(company_id) DO UPDATE SET name=excluded.name,info=excluded.info,services=excluded.services,rating=excluded.rating
                """, new { id = S(r,"company_id"), name = S(r,"name"), info = N(r,"info"), services = N(r,"services"), rating = D(r,"rating") }, tx, cancellationToken: ct));

        foreach (var r in contracts)
            await conn.ExecuteAsync(new CommandDefinition("""
                INSERT INTO contracts(contract_id,contract_number,company_id) VALUES(@id,@number,@company)
                ON CONFLICT(contract_id) DO UPDATE SET contract_number=excluded.contract_number,company_id=excluded.company_id
                """, new { id = S(r,"contract_id"), number = N(r,"contract_number"), company = N(r,"company_id") }, tx, cancellationToken: ct));

        foreach (var (id, name) in products)
            await conn.ExecuteAsync(new CommandDefinition("INSERT INTO products(product_id,product_name) VALUES(@id,@name) ON CONFLICT(product_id) DO UPDATE SET product_name=excluded.product_name", new { id, name }, tx, cancellationToken: ct));

        foreach (var r in contractProducts)
            await conn.ExecuteAsync(new CommandDefinition("""
                INSERT INTO contract_products(company_id,contract_id,product_id,product_name) VALUES(@company,@contract,@product,@name)
                ON CONFLICT(contract_id,product_id) DO UPDATE SET company_id=excluded.company_id,product_name=excluded.product_name
                """, new { company = N(r,"company_id"), contract = S(r,"contract_id"), product = S(r,"product_id"), name = N(r,"product_name") }, tx, cancellationToken: ct));

        foreach (var r in operations)
            await conn.ExecuteAsync(new CommandDefinition("""
                INSERT INTO product_operations(operation_id,product_id,product_name,operation_name) VALUES(@id,@product,@productName,@operation)
                ON CONFLICT(operation_id) DO UPDATE SET product_id=excluded.product_id,product_name=excluded.product_name,operation_name=excluded.operation_name
                """, new { id = S(r,"operation_id"), product = N(r,"product_id"), productName = N(r,"product_name"), operation = S(r,"operation_name") }, tx, cancellationToken: ct));

        foreach (var r in prices)
            await conn.ExecuteAsync(new CommandDefinition("""
                INSERT INTO product_prices(price_id,product_id,product_name,price_name,measurement_name,measurement_type)
                VALUES(@id,@product,@productName,@price,@unit,@unitType)
                ON CONFLICT(product_id,price_id) DO UPDATE SET product_name=excluded.product_name,price_name=excluded.price_name,measurement_name=excluded.measurement_name,measurement_type=excluded.measurement_type
                """, new { id = S(r,"price_id"), product = S(r,"product_id"), productName = N(r,"product_name"), price = N(r,"price_name"), unit = N(r,"measurement_name"), unitType = N(r,"measurement_type") }, tx, cancellationToken: ct));

        foreach (var r in calculations)
        {
            var calcId = S(r,"calc_id");
            var stageId = S(r,"stage_id");
            await conn.ExecuteAsync(new CommandDefinition("""
                INSERT INTO calculations(company_id,contract_id,calc_id,calc_name,calc_start_date,calc_end_date,product_id,product_name,stage_id,parent_stage_id,stage_name,stage_start_date,stage_end_date,stage_order_num,stage_documentation_list)
                SELECT @company,@contract,@calc,@calcName,@calcStart,@calcEnd,@product,@productName,@stage,@parent,@stageName,@stageStart,@stageEnd,@stageOrder,@docs
                WHERE NOT EXISTS (SELECT 1 FROM calculations WHERE calc_id=@calc AND stage_id=@stage)
                """, new {
                    company = N(r,"company_id"), contract = N(r,"contract_id"), calc = calcId, calcName = N(r,"calc_name"),
                    calcStart = Dt(r,"calc_start_date"), calcEnd = Dt(r,"calc_end_date"), product = N(r,"product_id"), productName = N(r,"product_name"),
                    stage = stageId, parent = NullLiteral(N(r,"parent_stage_id")), stageName = N(r,"stage_name"), stageStart = Dt(r,"stage_start_date"), stageEnd = Dt(r,"stage_end_date"),
                    stageOrder = I(r,"stage_order_num"), docs = N(r,"stage_documentation_list")
                }, tx, cancellationToken: ct));
        }

        foreach (var t in templates)
        {
            var id = S(t,"id");
            var json = JsonSerializer.Serialize(t);
            await conn.ExecuteAsync(new CommandDefinition("""
                INSERT INTO tz_templates(template_id,name,description,source_file,schema_json)
                VALUES(@id,@name,@description,@source,@json::jsonb)
                ON CONFLICT(template_id) DO UPDATE SET name=excluded.name,description=excluded.description,source_file=excluded.source_file,schema_json=excluded.schema_json
                """, new { id, name = S(t,"name"), description = N(t,"description"), source = N(t,"source_file"), json }, tx, cancellationToken: ct));
        }

        var users = new List<object>
        {
            new { id="customer-1", name="Алексей Смирнов", role="customer", company=(string?)null, email="customer@demo.local" },
            new { id="admin-1", name="Администратор ПРОСТОР", role="admin", company=(string?)null, email="admin@demo.local" }
        };
        foreach (var c in companies)
        {
            var companyId = S(c,"company_id");
            users.Add(new { id=$"contractor-{companyId}", name=$"{S(c,"name")} — подрядчик", role="contractor", company=companyId, email=$"contractor-{companyId}@demo.local" });
        }
        foreach (var u in users)
            await conn.ExecuteAsync(new CommandDefinition("""
                INSERT INTO users(user_id,display_name,role,company_id,email) VALUES(@id,@name,@role,@company,@email)
                ON CONFLICT(user_id) DO UPDATE SET role=excluded.role,company_id=excluded.company_id,email=excluded.email
                """, u, tx, cancellationToken: ct));

        await conn.ExecuteAsync(new CommandDefinition("""
            INSERT INTO user_profiles(user_id,full_name,company_short_name,company_full_name,signatory_name)
            SELECT u.user_id,u.display_name,c.name,c.name,u.display_name
            FROM users u
            LEFT JOIN companies c ON c.company_id=u.company_id
            ON CONFLICT(user_id) DO NOTHING
            """, transaction: tx, cancellationToken: ct));

        // Fill demo profiles without overwriting values already changed by a user.
        await conn.ExecuteAsync(new CommandDefinition("""
            UPDATE user_profiles p SET
              full_name=COALESCE(NULLIF(p.full_name,''),'Алексей Сергеевич Смирнов'),
              position=COALESCE(NULLIF(p.position,''),'Главный специалист'),
              department=COALESCE(NULLIF(p.department,''),'Управление геологии и разработки'),
              phone=COALESCE(NULLIF(p.phone,''),'+7 (347) 555-01-01'),
              company_short_name=COALESCE(NULLIF(p.company_short_name,''),'ООО «ПРОСТОР Заказчик»'),
              company_full_name=COALESCE(NULLIF(p.company_full_name,''),'Общество с ограниченной ответственностью «ПРОСТОР Заказчик»'),
              inn=COALESCE(NULLIF(p.inn,''),'0274991001'),
              kpp=COALESCE(NULLIF(p.kpp,''),'027401001'),
              ogrn=COALESCE(NULLIF(p.ogrn,''),'1260200001001'),
              legal_address=COALESCE(NULLIF(p.legal_address,''),'450000, Республика Башкортостан, г. Уфа'),
              actual_address=COALESCE(NULLIF(p.actual_address,''),'450000, Республика Башкортостан, г. Уфа'),
              signatory_name=COALESCE(NULLIF(p.signatory_name,''),'Алексей Сергеевич Смирнов'),
              signatory_position=COALESCE(NULLIF(p.signatory_position,''),'Руководитель направления'),
              bank_details=COALESCE(NULLIF(p.bank_details,''),'р/с 40702810900000001001; БИК 048073001')
            WHERE p.user_id='customer-1'
            """, transaction: tx, cancellationToken: ct));

        await conn.ExecuteAsync(new CommandDefinition("""
            UPDATE user_profiles p SET
              full_name=COALESCE(NULLIF(p.full_name,''),'Ирина Владимировна Орлова'),
              position=COALESCE(NULLIF(p.position,''),'Администратор системы'),
              department=COALESCE(NULLIF(p.department,''),'Цифровые сервисы'),
              phone=COALESCE(NULLIF(p.phone,''),'+7 (347) 555-00-01'),
              company_short_name=COALESCE(NULLIF(p.company_short_name,''),'ПРОСТОР'),
              company_full_name=COALESCE(NULLIF(p.company_full_name,''),'Информационная система ПРОСТОР'),
              inn=COALESCE(NULLIF(p.inn,''),'0274990001'),
              kpp=COALESCE(NULLIF(p.kpp,''),'027401001'),
              ogrn=COALESCE(NULLIF(p.ogrn,''),'1260200000001'),
              legal_address=COALESCE(NULLIF(p.legal_address,''),'450000, Республика Башкортостан, г. Уфа'),
              actual_address=COALESCE(NULLIF(p.actual_address,''),'450000, Республика Башкортостан, г. Уфа'),
              signatory_name=COALESCE(NULLIF(p.signatory_name,''),'Ирина Владимировна Орлова'),
              signatory_position=COALESCE(NULLIF(p.signatory_position,''),'Администратор системы'),
              bank_details=COALESCE(NULLIF(p.bank_details,''),'Служебный профиль')
            WHERE p.user_id='admin-1'
            """, transaction: tx, cancellationToken: ct));

        var contractorRepresentatives = new[]
        {
            "Александр Сергеевич Волков", "Михаил Андреевич Соколов", "Дмитрий Олегович Кузнецов",
            "Сергей Павлович Морозов", "Андрей Викторович Лебедев", "Николай Игоревич Попов",
            "Роман Алексеевич Новиков", "Владимир Максимович Фёдоров", "Евгений Артёмович Козлов",
            "Павел Денисович Орлов", "Илья Константинович Макаров", "Антон Романович Захаров",
            "Виктор Николаевич Беляев", "Олег Валерьевич Тихонов", "Максим Петрович Данилов"
        };
        for (var idx = 0; idx < companies.Count; idx++)
        {
            var companyId = S(companies[idx], "company_id");
            var companyName = S(companies[idx], "name");
            var suffix = (idx + 11).ToString("00");
            var userId = $"contractor-{companyId}";
            var representative = contractorRepresentatives[idx % contractorRepresentatives.Length];
            await conn.ExecuteAsync(new CommandDefinition("""
                UPDATE user_profiles p SET
                  full_name=COALESCE(NULLIF(p.full_name,''),@fullName),
                  position=COALESCE(NULLIF(p.position,''),'Руководитель проектов'),
                  department=COALESCE(NULLIF(p.department,''),'Инжиниринговые услуги'),
                  phone=COALESCE(NULLIF(p.phone,''),@phone),
                  company_short_name=COALESCE(NULLIF(p.company_short_name,''),@shortName),
                  company_full_name=COALESCE(NULLIF(p.company_full_name,''),@fullCompany),
                  inn=COALESCE(NULLIF(p.inn,''),@inn),
                  kpp=COALESCE(NULLIF(p.kpp,''),@kpp),
                  ogrn=COALESCE(NULLIF(p.ogrn,''),@ogrn),
                  legal_address=COALESCE(NULLIF(p.legal_address,''),@address),
                  actual_address=COALESCE(NULLIF(p.actual_address,''),@address),
                  signatory_name=COALESCE(NULLIF(p.signatory_name,''),@fullName),
                  signatory_position=COALESCE(NULLIF(p.signatory_position,''),'Генеральный директор'),
                  bank_details=COALESCE(NULLIF(p.bank_details,''),@bank)
                WHERE p.user_id=@userId
                """, new {
                    userId, fullName=representative, phone=$"+7 (495) 555-{suffix}-01", shortName=companyName,
                    fullCompany=$"Общество с ограниченной ответственностью «{companyName}»",
                    inn=$"7701{idx + 100001:000000}", kpp=$"7701{idx + 10001:00000}", ogrn=$"1267700{idx + 100001:000000}",
                    address=$"г. Москва, деловой центр {companyName}", bank=$"р/с 40702810{idx + 1000000000:0000000000}; БИК 044525000"
                }, tx, cancellationToken: ct));
        }

        await tx.CommitAsync(ct);
        return new Dictionary<string, int>
        {
            ["companies"] = companies.Count,
            ["contracts"] = contracts.Count,
            ["products"] = products.Count,
            ["contract_products"] = contractProducts.Count,
            ["calculations"] = calculations.Count,
            ["operations"] = operations.Count,
            ["prices"] = prices.Count,
            ["templates"] = templates.Count,
            ["users"] = users.Count
        };
    }

    private List<Dictionary<string, JsonElement>> LoadArray(string relative)
    {
        var path = Path.Combine(_dataDir, relative.Replace('/', Path.DirectorySeparatorChar));
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.EnumerateArray()
            .Select(x => x.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone(), StringComparer.OrdinalIgnoreCase))
            .ToList();
    }

    private static string S(IReadOnlyDictionary<string, JsonElement> row, string key) => N(row,key) ?? string.Empty;
    private static string? N(IReadOnlyDictionary<string, JsonElement> row, string key)
    {
        if (!row.TryGetValue(key, out var e) || e.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
        var s = e.ValueKind == JsonValueKind.String ? e.GetString() : e.ToString();
        return string.IsNullOrWhiteSpace(s) ? null : s;
    }
    private static decimal? D(IReadOnlyDictionary<string, JsonElement> row, string key) => row.TryGetValue(key,out var e) && e.TryGetDecimal(out var v) ? v : null;
    private static int? I(IReadOnlyDictionary<string, JsonElement> row, string key) => row.TryGetValue(key,out var e) && e.TryGetInt32(out var v) ? v : null;
    private static DateTime? Dt(IReadOnlyDictionary<string, JsonElement> row, string key)
    {
        var s=N(row,key); return DateTime.TryParse(s, out var d) ? d.Date : null;
    }
    private static string? NullLiteral(string? s) => string.Equals(s,"NULL",StringComparison.OrdinalIgnoreCase) ? null : s;

    private static string BuildConnectionString(string value)
    {
        if (!value.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) && !value.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase)) return value;
        var uri = new Uri(value);
        var parts = uri.UserInfo.Split(':', 2);
        return new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort ? 5432 : uri.Port,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            Username = parts.Length > 0 ? Uri.UnescapeDataString(parts[0]) : string.Empty,
            Password = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : string.Empty,
            Pooling = true
        }.ConnectionString;
    }
}
