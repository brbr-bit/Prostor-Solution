$ErrorActionPreference = "Stop"
$base = "http://localhost:8080"
Write-Host "=== PROSTOR V8 Smoke Test ===" -ForegroundColor Cyan

$h = Invoke-RestMethod "$base/api/health"
if (-not $h.database) { throw "Database is unavailable." }

$u = Invoke-RestMethod "$base/api/users"
$t = Invoke-RestMethod "$base/api/templates"
$c = Invoke-RestMethod "$base/api/catalog/companies"
if ($t.Count -lt 1) { throw "No TZ templates were loaded." }
Write-Host "Users: $($u.Count); TZ templates: $($t.Count); companies: $($c.Count)" -ForegroundColor Green

$tmp = Join-Path $env:TEMP ("prostor-v8-smoke-" + [guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $tmp | Out-Null

try {
    $template = $t | Select-Object -First 1

    $sourceFile = Join-Path $tmp "source.docx"
    Invoke-WebRequest "$base/api/templates/$($template.template_id)/source" -OutFile $sourceFile
    if ((Get-Item $sourceFile).Length -lt 1000) { throw "Source DOCX download failed." }

    $payload = @{
        object_name = "Smoke test field"
        customer_full_name = "Smoke test customer"
        customer_short_name = "Smoke"
        selected_stages = @()
        source_data = @()
    }

    $body = @{
        title = "PROSTOR V8 smoke test"
        template_id = $template.template_id
        payload = $payload
        user_id = "customer-1"
    } | ConvertTo-Json -Depth 10

    $draft = Invoke-RestMethod "$base/api/drafts" -Method Post -ContentType "application/json; charset=utf-8" -Body $body
    if (-not $draft.id) { throw "Draft creation failed." }

    $zipFile = Join-Path $tmp "package.zip"
    Invoke-WebRequest "$base/api/drafts/$($draft.id)/package?user_id=customer-1" -OutFile $zipFile
    if ((Get-Item $zipFile).Length -lt 1000) { throw "Package ZIP download failed." }

    $expanded = Join-Path $tmp "package"
    Expand-Archive $zipFile -DestinationPath $expanded
    $required = @(
        "00_*.txt",
        "01_*.docx",
        "02_*.xlsx",
        "03_*.xlsx",
        "04_*.xlsx",
        "99_*.docx"
    )
    foreach ($mask in $required) {
        if (-not (Get-ChildItem $expanded -Filter $mask -ErrorAction SilentlyContinue)) {
            throw "Package entry is missing: $mask"
        }
    }

    Invoke-RestMethod "$base/api/drafts/$($draft.id)?user_id=customer-1" -Method Delete | Out-Null
    Write-Host "Smoke test passed." -ForegroundColor Green
}
finally {
    if (Test-Path $tmp) {
        Remove-Item $tmp -Recurse -Force
    }
}
