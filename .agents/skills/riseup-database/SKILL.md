---
name: riseup-database
description: Review or evolve the RiseUp EF Core schema, SQL Server migrations, SQLite demo upgrades, relationships, query shape, indexes and provider compatibility.
---

# Database changes

1. Find the entity in `src/RiseUp.Entities`, its mapping under `src/RiseUp.DataAccess/Configurations`, the DbSet in `RiseUpDbContext.cs` and every repository using it. Document keys, optionality, uniqueness, deletion behavior and value length or precision.
2. Check SQL Server constraints against actual model binding and facade validation. SQLite may accept strings rejected by SQL Server. Examine query ordering before pagination, tracking, joins and repeated per-row queries.
3. For model changes inspect the EF migration and snapshot. Review existing rows and defaults, index creation and rollback consequences. Check `InitializeDemoDatabaseAsync` separately for older SQLite demos. Use disposable stores for upgrades.
4. With the repository's EF tool version, run `dotnet ef migrations has-pending-model-changes --project src/RiseUp.DataAccess --startup-project src/RiseUp.DataAccess`. Use `.github/workflows/ci.yml` for provider-specific test and repeated seeding steps. The SQL Server commerce suite creates and drops its own test catalog. Use a dedicated test instance only.

Return changed relationships and migration files, tested providers, upgrade evidence, preserved data checks and outstanding risks. Avoid rewriting historical migrations that have already shipped.
