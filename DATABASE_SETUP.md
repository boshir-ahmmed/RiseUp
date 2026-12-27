# Run the RiseUp demo on Microsoft SQL Server

The solution includes versioned migrations and a development demo. One Package Manager Console command applies the schema, creates the fictional data, and imports the bundled media. You can run it again after pulling updates.

## Open RiseUp on local SQL Express

If SSMS connects to `.\SQLEXPRESS` with Windows Authentication and your database is **RiseUp**, use this shortcut.

1. Stop debugging, pull the updated branch, open **RiseUp.slnx**, and set **RiseUp.Web.UI** as the startup project.
2. In the dropdown beside Visual Studio’s green Run button, choose **RiseUp (SQL Express - RiseUp)** and press **F5**. This Development profile sets the server and catalog for this run. The app applies pending migrations to that connection before accepting requests. It creates the database if it is missing and your Windows login has permission. On a fresh database it also imports the demo.
3. In SSMS, connect to **.\SQLEXPRESS**, refresh **Databases → RiseUp → Views**, and right-click **dbo.FounderDirectory → Select Top 1000 Rows**. The same menu works for **dbo.InvestorDirectory**, **dbo.TeamDirectory**, and **dbo.AdminDirectory**.

An existing installation can be upgraded in place. Keep a backup of its database and private media if you plan to replace it. To try an independent fresh demo, use the configurable setup below with a new database name such as **RiseUpDemo**.

### How accounts are stored

| SSMS view | Source records |
|---|---|
| `dbo.FounderDirectory` | A founder in `UserAccounts`, plus their startup in `Startups` through `OwnerAccountId`. |
| `dbo.InvestorDirectory` | An investor in `UserAccounts`, plus investment preferences and affiliation in `InvestorProfiles` through `AccountId`. |
| `dbo.TeamDirectory` | A managed login in `TeamAccounts`, plus its startup through `StartupId`. Team login IDs belong to this table. |
| `dbo.AdminDirectory` | An administrator in `UserAccounts` with an assigned admin role. |

Each view reads current records when queried, including suspended or deleted accounts that still have rows. Use the application for registration and edits so its validation, contact uniqueness and permission checks run. The views are SQL Server reporting objects for operators with database access. Application permissions are enforced separately.

## Configure another database or instance in Visual Studio Community

1. In SSMS, connect to the instance you intend to use. Copy the **Server name** and note the authentication method. The steps below use Windows Authentication and a dedicated database named **RiseUpDemo**. Your Windows account needs permission to create the database, or an administrator can create an empty database and grant you permission to apply its schema and write data.
2. Pull the updated main branch and open **RiseUp.slnx** in Visual Studio Community 2026 with the **ASP.NET and web development** workload and .NET 10 SDK. In Solution Explorer, right-click **RiseUp.Web.UI** and choose **Set as Startup Project**.
3. Right-click **RiseUp.Web.UI → Manage User Secrets**. Add the following to the JSON object, keeping any settings already there. Replace the server value with the one from SSMS. The double backslash in JSON represents a single backslash in the instance name.

   ```json
   {
     "Database:Provider": "SqlServer",
     "ConnectionStrings:RiseUp": "Server=.\\SQLEXPRESS;Database=RiseUpDemo;Integrated Security=True;Encrypt=True;TrustServerCertificate=True"
   }
   ```

   For a default local instance, use `Server=localhost`. For LocalDB, use `Server=(localdb)\\MSSQLLocalDB` in JSON. For SQL Server Authentication, replace `Integrated Security=True` with `User ID=your_login;Password=your_password` in User Secrets. The certificate setting shown is for local development. The site and the EF tools both read these user secrets. If you previously set `RISEUP_MIGRATIONS_CONNECTION` or `ConnectionStrings__RiseUp`, remove the override or point it to the same database.
4. Build the solution. To browse tables inside Visual Studio, open **View → SQL Server Object Explorer → Add SQL Server** and connect with the same instance name and authentication. You can also use SSMS.

## Install the demo

Open **Tools → NuGet Package Manager → Package Manager Console** and run these lines. Allow the command to finish before starting the web app.

```powershell
$env:ASPNETCORE_ENVIRONMENT = "Development"
Update-Database -Project RiseUp.DataAccess -StartupProject RiseUp.Web.UI -Context RiseUpDbContext -Args '--seed-demo'
```

The existing migrations already describe the schema. Skip `Remove-Migration` and `Add-Migration` for demo setup. The import supports an empty database or an existing RiseUp demo. If you point it at an unrelated populated RiseUp installation, select a separate demo database. The demo uses shared test credentials.

The database holds the records and media references. Media bytes live in **src/RiseUp.Web.UI/App_Data/private** by default. Keep this folder with the database when moving or backing up the demo. You can set `Storage:RootPath` to an absolute directory in the same User Secrets to keep media outside the checkout. Keep that location consistent between the import and the site.

## Run and verify

Choose the **RiseUp (SQL Server)** launch profile beside the green Run button and press **F5**. Check the application startup log for the database provider. Sign in as founder **farhan@nodifreight.example** or investor **sadia@padmavc.example** using **Demo#2026pass**.

- Open **Post & Reels** as the founder to see Nodi Freight's photo post and vertical reel. Visit **Reels** to see clips from the other demo startups.
- Open the startup and investor directories for fictional accounts, and Pitch Studio for existing pitch and demo videos. Portraits and field photographs are synthetic. The four nine-second portrait reels are animated photo stories.
- In SSMS or SQL Server Object Explorer, refresh **Databases → RiseUpDemo → Tables**. Run this query against the demo database to check the new media.

```sql
SELECT DB_NAME() AS CurrentDatabase;
SELECT COUNT(*) AS ProfilePhotos FROM dbo.MemberProfiles WHERE PhotoMediaId IS NOT NULL;
SELECT p.LiveTitle, m.FileName, m.DurationSeconds
FROM dbo.Posts AS p
JOIN dbo.MediaAssets AS m ON m.Id = p.VideoMediaId
WHERE m.FileName LIKE 'reel-%.mp4';
```

### Explore the expanded demo

A fresh installation has **338 user accounts** (208 founders, 126 investors and four administrators) plus **41 team-member logins**. It includes 208 startup profiles across 21 sectors with logos and covers, 379 member portraits and 362 investment claims. The additional profiles reuse the bundled fictional artwork. The 21 additional reels use the four bundled field films.

| Sign in as | Demo email | What to open |
|---|---|---|
| Founder of Aruna Dispatch | `founder001@network.riseup.example` | Open **Requests** for a pending pitch with a question and an information request. Open **Library** for the operating review shared with the connected investor. |
| Connected investor | `investor001@network.riseup.example` | Open **Conversations** for the operating review, team messages and meeting proposal. View the public investor profile for the investment record. |
| Investor reviewing the pitch | `investor009@network.riseup.example` | Open **Requests** and select Aruna Dispatch to view the pitch room. |
| Operations team member | `team001@network.riseup.example` | Open **Conversations** to see the founder and investor discussion. |

All these logins use `Demo#2026pass`. Existing demo accounts also work. The network includes pitches in several decision states, invitations, investment shortlists, saved posts, comments, attachments, meetings, sample PDFs, promotions, BDT sandbox payment orders and corresponding credit ledgers. Original demo accounts provide the verification and moderation queues.

### Demonstrate registration and investments

A fresh full demo has 807 business checks, 682 connected pairs with private conversations, 2,407 messages, 681 meetings and 1,350 pitches and invitations. The investment records include 496 mutually published listings, 20 confirmations kept private and 84 pending proposals. The remaining proposals are declined or withdrawn. The 362 historical profile claims are counted separately.

1. Open **Nodi Freight** as a guest. Check the legal structure, six business checks and founder identity. Follow **Sadia Haque** from the Investors panel to see the same investment on her profile. Only mutually disclosed amounts contribute to the total.
2. Compare **Taka Ledger** for a sole proprietorship, **Shasthyo Link** for a partially verified business and **Aruna Exchange** for a complete company example. **Aruna Supply** has no registration declaration. The evidence is fictional and does not represent a government lookup.
3. Sign in as `farhan@nodifreight.example` and open the investment request in Alerts. Review the sample PDF before confirming the amount. The transaction remains private until the second consent step.
4. Use `investor043@network.riseup.example` in another browser to open the connected Nodi Freight profile and **Investment record**. Allow public listing on both sides. First keep the amount private, then allow the amount on both sides and refresh the guest profile.
5. Open **Requests** for pending invitations or use the Aruna Dispatch logins above to demonstrate pitch questions, document replies, group messages and meetings.

The trust examples install once on eligible fictional profiles. Older demos may have fewer examples because existing checklists, proposals, blocked pairs and previous requests are preserved. No database reset or additional migration is required.

Run the same install command after pulling the update to add the network to an existing RiseUp demo. It is installed in a transaction and recorded once. Later runs retain edits, deleted samples, wallet balances and activity dates. For a small test fixture on a fresh database, set `Seed:IncludeNetwork` to `false`.

To verify the imported network in SSMS, select the same database you configured for the site and run:

```sql
SELECT DB_NAME() AS DatabaseName,
       (SELECT COUNT(*) FROM dbo.UserAccounts) AS UserAccounts,
       (SELECT COUNT(*) FROM dbo.Startups) AS Startups,
       (SELECT COUNT(*) FROM dbo.InvestorProfiles) AS Investors,
       (SELECT COUNT(*) FROM dbo.InvestorClaims) AS HistoricalClaims,
       (SELECT COUNT(*) FROM dbo.ProfileEvidence WHERE StartupId IS NOT NULL) AS BusinessChecks,
       (SELECT COUNT(*) FROM dbo.Connections) AS Connections,
       (SELECT COUNT(*) FROM dbo.Messages) AS Messages,
       (SELECT COUNT(*) FROM dbo.InvestmentRevisions WHERE Decision = 0) AS PendingInvestments,
       (SELECT COUNT(*) FROM dbo.InvestmentRevisions WHERE Decision = 1
           AND CompanyApprovedPublication = 1 AND InvestorApprovedPublication = 1) AS PublishedRevisions,
       (SELECT COUNT(*) FROM dbo.TeamAccounts) AS TeamLogins;
```


## When a profile image is missing

On the running site, open `/images/identity/member.jpg` to check the default avatar. The default startup artwork is at `/images/identity/startup.png` and `/images/identity/cover.jpg`. Newly registered members use these defaults until they upload their own images.

An uploaded or demo image has a URL such as `/media/123`. SQL Server holds the media ID and storage key. The web app reads the bytes from its configured private storage folder. On a seeded Development database, starting the web app with the SQL Server launch profile restores missing bundled gallery files under their existing keys. For a personal upload with missing bytes, restore the original private storage folder from backup or upload the image again under **Me → Edit profile**. Startup owners can replace the company logo and cover in **Settings**.

## Find a newly registered profile

Choose **RiseUp (SQL Server)** before registering. In Visual Studio, check the application's startup output for **RiseUp registration database**. It reports the SQL Server instance and database or the SQLite file used by that process. Run this query in the same SQL Server database, replacing the name with the one used at registration:

```sql
SELECT DB_NAME() AS DatabaseName, SERVERPROPERTY('ServerName') AS ServerName;
SELECT u.Id, u.Email, u.FullName, s.Name AS Startup
FROM dbo.UserAccounts u
LEFT JOIN dbo.Startups s ON s.OwnerAccountId = u.Id
WHERE u.FullName = N'Farhan Kabir';
```

The default **RiseUp (configured database)** profile selects SQL Server when a development SQL connection is configured and otherwise uses the local SQLite demo. Each provider stores its own accounts. An account created while using the SQLite demo stays in that file when you switch to SQL Server. To make SQL Server your normal development target, set `"Database:Provider": "SqlServer"` alongside `ConnectionStrings:RiseUp` in the web project's User Secrets and choose **RiseUp (configured database)** or **RiseUp (SQL Server)**.

## Other migration commands

For schema-only setup, omit `-Args '--seed-demo'`. The default Development launch profiles also initialize the demo on startup. To run a schema-only Development site, set `Database:InitializeOnStartup` to `false` in User Secrets.

Use `Get-Migration -Project RiseUp.DataAccess -StartupProject RiseUp.Web.UI` to see the migration list. Use `Add-Migration YourSchemaChange -Project RiseUp.DataAccess -StartupProject RiseUp.Web.UI` after making a new entity or configuration change. `Remove-Migration` is for undoing a newly scaffolded, unapplied migration during development.

The equivalent demo command from the solution directory, with .NET EF tools 10.x installed and the environment set to Development, is:

```powershell
dotnet ef database update --project src/RiseUp.DataAccess --startup-project src/RiseUp.Web.UI --context RiseUpDbContext -- --seed-demo
```

## Troubleshooting

| Symptom | What to check |
|---|---|
| Migration reports a duplicate account email or contact number | Review the owner IDs in the error in SSMS. Confirm a distinct address or number with the affected users, correct the source records, then rerun `Update-Database`. For a changed member email, keep `UserAccounts.NormalizedEmail` in sync with the uppercased address. |
| PMC does not recognize Update-Database | Restore NuGet packages, build the solution and reopen Package Manager Console. |
| Cannot connect or login fails | Try the same server name and authentication in SSMS. Check database creation and schema permissions. |
| SQL Server reports “Invalid column name InvestorId” on the feed | In Development, find **RiseUp registration database** in the application output. On that exact server and database run `SELECT DB_NAME(), COL_LENGTH(N'dbo.Posts', N'InvestorId');`. The expected length is 4. For local SQL Express, select **RiseUp (SQL Express - RiseUp)** and start a new debug session. For another database, apply the existing migrations to the target you just checked. If EF records `20261204073000_InvestorPublications` there and the column is missing, inspect the schema and migration history before making any manual edits. |
| Site shows SQLite or a different data set | Select the SQL Server launch profile. Check the startup project’s User Secrets and environment overrides. |
| Database already contains objects and EF reports a conflict | Check the selected database and its `__EFMigrationsHistory`. A new, empty demo database avoids conflicts with another schema. |
| Videos or photos return 404 after moving the database | Restore the matching private media directory and configure its path. Bundled source files are in `DemoMedia`. |


## Upgrading an existing database to Bangladeshi taka

After pulling the BDT update, stop the running site and run this in Visual Studio's Package Manager Console using your configured RiseUp SQL Server connection.

```powershell
Update-Database -Project RiseUp.DataAccess -StartupProject RiseUp.Web.UI -Context RiseUpDbContext
```

The included `FundingInTaka` migration converts saved startup goals, investor ticket ranges, pitch asks, valuations and minimum tickets once at a fixed project rate of **৳120 per US$1**. For example, a US$10,000 goal becomes ৳12,00,000. New funding amounts are entered directly in BDT. Credit-package prices and payment orders already use BDT. Archived attachments and member-written text retain their original wording.

## Business checklist review upgrade (10 December 2026)

Apply the existing migration `20261210102734_BusinessChecklistReview` using the normal `Update-Database` command; do not scaffold a replacement. Development startup applies pending migrations when initialization is enabled. For a DBA-managed database already at `20261209180609_FounderTeamVisibility`, [the incremental SQL script](database/RiseUp_BusinessChecklistReview.sql) is repeatable. Older databases need the full EF migration chain.

Existing business files and references remain private and are preserved. Previous business approvals require a one-time recheck and checklist-scope confirmation; personal identity and investor affiliation approvals are unaffected. SQLite development databases upgrade automatically. See [the audit review](docs/legal-verification-audit-review.md#database-upgrade) for reviewer steps and validation.
