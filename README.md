> **Structure update (18 Nov 2026):** This project has been reorganized into CRM-style
> `Interface` / `Implementation` folders under both `RiseUp.Facade` and `RiseUp.DataAccess`,
> with dedicated Facade `DTOs` and `Validators`. See [ARCHITECTURE_REFACTOR.md](ARCHITECTURE_REFACTOR.md)
> for the actual paths, cross-project compile-link explanation, and Visual Studio build instructions.

# RiseUp — Verified Startup–Investor Network (Bangladesh)

ASP.NET Core 10 MVC + Razor + C# + EF Core 10 + SQL Server, organised in the same layered style as the legacy
`CRM` solution (`Framework / Entities / DataAccess / Facade / Web.UI`) but with the architecture corrections required
by the RiseUp master prompt (see `ARCHITECTURE.md`).

> The demo uses fictional people and organisations, local content screening and the hosted SSLCOMMERZ sandbox.
> Production needs an approved text moderation service to publish posts and deliver pitches.
> See the [release audit and moderation setup](docs/release-audit-2026-12-14.md).

## Assistant and local AI

On Windows x64 with .NET 10 and Python 3.12+, double-click **Start-RiseUp-AI.cmd** for the demo, or **Start-RiseUp-AI-My-Database.cmd** to use your own database settings. In Visual Studio use the profile **RiseUp (local AI)**. On Linux x64 run `python3 tools/ai/run.py`. The [local AI guide](docs/local-ai.md) covers the first download, hardware needs, optional models, privacy and fallback behavior.

Ask RiseUp can also have its answers written by a paid cloud AI. This is off by default. See [cloud answers](docs/cloud-ai.md).

## Keep Visual Studio Community in sync with GitHub

Use the same Git clone for everyday development. Open `RiseUp.slnx` in that folder.

1. Before switching branches, check **Git Changes**. Commit and push any work you want to share on its own branch. A local commit becomes available to other machines only after a push.
2. Choose **Git → Fetch**. To try a pending change, check out its branch under **Git → Manage Branches → Remotes → origin**. Confirm the active branch before pulling.
3. For new work, start from an up-to-date `main`, create a feature branch, and push it. Use a pull request to review changes and run the repository checks. If two people or tools edit the same feature, share the branch name and latest pushed commit.
4. After the pull request merges, switch to `main` and select **Git → Pull**. If Visual Studio reports conflicting edits, preserve them and review the differences before proceeding.

Keep source, tests, database migrations and setup scripts in Git. Back up local databases and uploads separately. Keep secrets and model downloads outside the repository. The AI launcher reuses cached models across pulls.

## Quick start (no SQL Server needed)

```bash
dotnet run --project src/RiseUp.Web.UI          # Development profile: SQLite demo DB + demo data
```
Open https://localhost:7180. Demo password for every account: `Demo#2026pass`.

| Role | Sign in with |
|---|---|
| Founder (verified) | `farhan@nodifreight.example` |
| Founder (pending verification) | `ayesha@krishicloud.example` |
| Investor | `sadia@padmavc.example` (also `imran@angel.example`, `nusrat@meghnacap.example`) |
| Team member (chat + own photo only) | `rafi.ops` |
| Super / Verification / Moderator / Finance admin | `super@`, `verify@`, `moderator@`, `finance@riseup.example` — then any 6-digit code (Development only) |

## Practise investor funding

In Development, open **Connections → Start funding** as an investor. Follow the [three-role funding walkthrough](docs/FUNDING_SANDBOX.md) for hosted test checkout, fictional bank evidence, Finance review and mutual confirmation. No real money moves. Confirmed bank examples can appear on both Development profiles when both parties grant fresh listing consent. Amount sharing requires separate consent from both people.

## Try a payment without spending money

1. Start Development in Visual Studio, sign in as a verified founder and open **Wallet → Buy credits**. Look for the **Sandbox** label. Use a development database separate from live accounts.
2. Choose a package and click **Review purchase**. Check the amount and projected credit balance, then click **Open sandbox checkout**. Check that the hostname is **sandbox.sslcommerz.com**. RiseUp uses the public test store and fictional billing details.
3. For the mobile demo, choose **Mobile Banking → bKash**, enter the [test OTP](https://sandbox.sslcommerz.com/docs#payment-process-environment) `111111` and choose **Success**. Use only the provider's test data, never a real PIN or card. The sandbox controls which logos and test options appear.
4. When you return to RiseUp, check the payment result, credits added and current balance. Choose **Print or save PDF** on a confirmed receipt. Reopen it under **Wallet → Payment orders → View receipt**. If the page closed or confirmation is delayed, use **Check payment** beside the pending order. A failed or cancelled test must leave the balance unchanged.

Internet access is required. If you see the old simulator, check your local configuration overrides. See [sandbox setup](DEPLOYMENT.md#hosted-sandbox-on-a-development-pc).

## What's in v3 / v4

| Area | Where |
|---|---|
| Pitch Studio (investor pitch / demo / teaser video, deck, ≤6 documents, the ask, highlights, team, FAQ) | `/pitches` (founders) |
| Pitch Room (videos with range streaming, deck viewer, documents, 5-question Q&A, more-info, decide) | `/pitch-room/{id}` |
| Reels (public teasers), Shortlist (investor-private pipeline), Meetings (+ .ics) | `/reels`, `/shortlist`, conversations |
| Profiles for everyone: name, headline, location, bio, link, photo, cover; startup logo/cover | `/me`, `/me/edit`, startup settings |
| Name changes: rules + 30-day cooldown; verified accounts go to admin review | `/admin/profile-changes` |
| New shell: top bar with **Home** on every page + left sidebar + right rail; video posts; saved posts | `_AppLayout`, `ShellViewComponent` |

Specs: `docs/V3_PITCHING_SPEC.md`, `docs/V4_PROFILE_AND_UI_SPEC.md`. Demo videos ship in `src/RiseUp.Web.UI/DemoMedia`
and are imported into private storage by the demo seeder.

## Run against SQL Server

To install the fictional accounts, portraits, photo posts and portrait reels from Visual Studio, follow the [SQL Server demo setup](DATABASE_SETUP.md).

```bash
# LocalDB (Windows / Visual Studio): choose the "RiseUp (SQL Server)" launch profile, or:
dotnet run --project src/RiseUp.Web.UI --launch-profile "RiseUp (SQL Server)"

# Docker (SQL Server 2022 + app):
docker compose up --build        # http://localhost:8080
```
PDF pitch decks and private identity/business evidence previews require Poppler (`pdftoppm`) on the application process PATH. Docker and CI install `poppler-utils`; local Linux installs can use `sudo apt-get install poppler-utils`. On Windows, install a maintained Poppler distribution and add its executable directory to PATH before launching Visual Studio. If unavailable, private previews fail closed with a readable error. New pitch decks accept unencrypted PDFs of 1–20 pages, up to 20 MB; export PowerPoint files to PDF first.

Migrations: `src/RiseUp.DataAccess/Migrations` (applied automatically when `Database:InitializeOnStartup=true`).
Idempotent scripts for DBAs (SSMS 2022): `database/RiseUp_Schema_v4_idempotent.sql` (full schema) and
`database/RiseUp_Upgrade_v2_to_v4.sql` (upgrade an existing v2 database). `RiseUp_InitialCreate.sql` is the original v2 script.
These historical v4 scripts do not include later migrations. Apply the complete EF migration chain for the current schema. The latest incremental script, [BusinessChecklistReview](database/RiseUp_BusinessChecklistReview.sql), requires the preceding FounderTeamVisibility migration. See [audit and upgrade notes](docs/legal-verification-audit-review.md): existing business evidence is retained but requires a one-time review before it counts under the new checklist.

```bash
dotnet tool install --global dotnet-ef
dotnet ef migrations add <Name> --project src/RiseUp.DataAccess --startup-project src/RiseUp.DataAccess
dotnet ef database update      --project src/RiseUp.DataAccess --startup-project src/RiseUp.DataAccess
```

## Build and test

```bash
dotnet build RiseUp.slnx
dotnet test  RiseUp.slnx        # business rules, architecture rules, HTTP smoke tests
```

## Solution layout

```
RiseUp/
  RiseUp.slnx
  src/
    RiseUp.Framework/    Result<T>, error codes, IClock, Asia/Dhaka time, business limits, roles/policies, routes
    RiseUp.Entities/     Domain entities + repository ports (IRepository, IUnitOfWork) + external-service ports
    RiseUp.DataAccess/   EF Core DbContext, one configuration per entity, repositories, UnitOfWork, migrations,
                         payment gateway, malware scanner, private file storage, demo seed
    RiseUp.AI/           Local content screening and profile matching adapters (API solution folder)
    RiseUp.Facade/       Use cases by feature (Identity, Startups, Investors, Verification, ConnectionRequests,
                         Conversations, TeamAccounts, ConfidentialDocuments, Posts, Wallets, Payments, Promotions,
                         Discovery, Moderation, Notifications, Media, Profiles, Pitching) with FluentValidation and
                         object-level authorisation
    RiseUp.Web.UI/       Thin MVC controllers, Razor views (Instagram-style feed home), Admin area, SignalR chat hub,
                         security headers, rate limiting, background jobs, vanilla JS modules (no jQuery)
  tests/
    RiseUp.Facade.Tests/        61 executable acceptance tests (§17 + v3/v4 rules) on real EF Core + SQLite
    RiseUp.Architecture.Tests/  9 dependency and legacy-fix rules (NetArchTest)
    RiseUp.Web.SmokeTests/      34 HTTP tests via WebApplicationFactory
  database/              Idempotent SQL Server scripts (full v4 schema + v2→v4 upgrade)
  docs/prototype/        The interactive HTML prototype v4 (non-production) + specs in docs/
```

See `QA_REPORT.md` for the test campaign and every defect found and fixed, and `REQUIREMENTS_TRACEABILITY.md`
for the status of all 253 requirements (including what is still partial).

## Database in Visual Studio
See [DATABASE_SETUP.md](DATABASE_SETUP.md) for Package Manager Console commands (Update-Database, Add-Migration, Remove-Migration).
