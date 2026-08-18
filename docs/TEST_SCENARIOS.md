# Acceptance scenarios — PROSTOR V10

1. `/api/health` confirms that the API and PostgreSQL are available.
2. The first assistant request shows the top 3 catalog matches with match percentages.
3. Search covers parent services, 318 operations and 2,780 rate positions from the source exports.
4. A request that does not exactly match a product name still returns best catalog candidates instead of a dead-end response.
5. The constructor has a service search field and can add a service, operation or rate position.
6. The constructor AI can process commands such as `добавь [название услуги]` without recreating the draft.
7. The source-template download button is absent from the constructor.
8. The generated DOCX is based on the configured source template and does not append an artificial constructor-summary section.
9. The document package contains exactly `01_Техническое_задание.docx`, `02_Календарный_план.xlsx`, `03_Ориентировочная_стоимость.xlsx`.
10. `00_Состав_пакета.txt`, `04_Реестр_исходных_данных.xlsx` and `99_Исходный_образец_ТЗ.docx` are not present in the ZIP.
11. Contractor ranking remains based on source-backed contract and calculation history and does not invent a contractor-specific ruble rate.
12. `scripts/build.ps1` and `RUN_PROSTOR.cmd` fail fast if Docker build fails.
