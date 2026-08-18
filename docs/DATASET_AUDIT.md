# Dataset audit — V10

The service catalog in V10 is built from the original exports in `data/source` and the normalized seed JSON files in `data/seed`.

## Source reconciliation

- `4. Продукты + расценки.xlsx`: 2,780 data rows (excluding the header).
- `data/seed/product_prices.json`: 2,780 rows.
- `5. Продукты + Операции.xlsx`: 318 data rows (excluding the header).
- `data/seed/product_operations.json`: 318 rows.
- Operations: 318 unique `operation_id` values; no empty operation names.
- Rate positions: 2,780 unique `(product_id, price_id)` links; no empty rate names.
- Parent products represented by the two exports: 60.

The unified constructor/search catalog therefore exposes 3,158 source-backed entries before textual deduplication: 60 parent services, 318 operations and 2,780 rate positions.

## Important pricing note

The price-list export contains work/rate nomenclature and measurement units, but it does not contain a numeric ruble tariff per contractor. V10 therefore does not fabricate a company-specific price from this table. The separate cost-estimation service remains responsible for indicative budgeting using its documented market-rate basis and factors.

## Conclusion

The operation and rate-position seed files reconcile exactly with the corresponding source XLSX row counts. V10 searches all three levels: parent service, operation and rate position.
