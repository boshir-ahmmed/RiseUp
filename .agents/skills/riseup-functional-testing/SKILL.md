---
name: riseup-functional-testing
description: Build and run targeted RiseUp xUnit, MVC, SQLite, SQL Server and desktop Playwright checks. Use for regressions, boundary conditions, pre-merge validation and test failure diagnosis.
---

# Functional verification

From the checkout root inspect `.github/workflows/ci.yml`, `RiseUp.slnx` and the active .NET SDK. Select the narrowest suite that observes the reported issue.

1. Reproduce in an isolated fixture. Name the user-visible symptom. Add a positive control, a denied or invalid case and a boundary case when applicable. Use `TestHost` for controllable time and `RiseUpFactory` for actual MVC routes and antiforgery forms.
2. For a targeted run use `dotnet test tests/RiseUp.Web.SmokeTests -c Release --filter FullyQualifiedName~CrossRoleJourneyTests` or substitute the affected project and class. Capture the initial failure before fixing a regression.
3. For broader evidence run `dotnet build RiseUp.slnx -c Release`, then `dotnet test RiseUp.slnx -c Release --no-build` against that build. Check skips and provider selection. Use the CI SQL Server setup for database-specific claims. Keep connection strings outside logs.
4. For a desktop journey follow `tools/browser/README.md` with a fresh local seeded demo. Run `node tools/browser/check-workspace.cjs http://127.0.0.1:5214 --desktop` only when the demo is listening there. The script checks review and cancellation. Verify actual delivery and ledger effects separately in the isolated HTTP tests.

Report commands, revision, provider, totals, failures, skips and manual gaps. Preserve evidence of intermittent failures when a retry succeeds. Keep UI and backend coverage distinct.
