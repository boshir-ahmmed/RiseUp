# Deployment

## Environments
| Setting | Development | Staging | Production |
|---|---|---|---|
| `Database:Provider` | `SqliteDemo` (refused in Production) | `SqlServer` | `SqlServer` |
| `Database:InitializeOnStartup` | true (EnsureCreated + demo seed) | true (migrations) | **false** — run migrations in the release pipeline |
| `Payments:Gateway` | `SSLCOMMERZSandbox` hosted test store | `SSLCOMMERZ` test store | `Disabled` or `SSLCOMMERZ` live store |
| `Registration:Enabled` | true by default | false by default | false by default |
| `Scanning:Host` | optional with demo signatures | internal clamd hostname | internal clamd hostname |
| `Mfa:AllowDemoCodes` | true | **false (enforced)** | **false (enforced)** |
| `Ai:ContentSafetyProvider` | `Sandbox` | local testing only; do not expose demo checks publicly | `Disabled`; sandbox refused |
| `DataProtection:KeyPath` | optional | private persistent directory required | private persistent directory required |

Secrets (`ConnectionStrings:RiseUp`, `Payments:SslCommerz:StorePassword`, `Email:Smtp:Password`) come from environment variables or
a secret vault — see `.env.example`. Never commit them.

## Release steps

Use ASP.NET Core runtime **10.0.16 or later** and the patched .NET package versions in this repository. Rebuild/redeploy the container after security updates; updating package references alone does not patch an externally managed runtime.

1. `dotnet test RiseUp.slnx` (CI: `.github/workflows/ci.yml` also checks vulnerable packages and pending migrations).
2. `dotnet ef migrations script --idempotent` → review → apply with a migration-only account.
3. Build the container (`Dockerfile`, non-root user, `/health` check) and deploy behind HTTPS.
4. Verify `/health`, sign-in, a sandbox-free payment test transaction, and admin 2FA.

## Operations
* Health: `GET /health` (includes database check).
* Logs: structured `ILogger` with `X-Correlation-ID`; no passwords, tokens, message bodies or ID documents are logged.
* Backups: daily SQL Server full + transaction-log backups with documented retention; **test restores quarterly** (NFR-11).
* Private files: mount `Storage:RootPath` on encrypted, backed-up storage (or replace with private object storage).

* Configure an internal ClamAV daemon with current definitions and an INSTREAM limit large enough for permitted uploads. The default port is 3310. Keep this port private. A scanner outage blocks identity intake and review. Development enables a signature-only scanner for fictional files.
* Keep scheduled jobs enabled for verification expiry and physical erasure from primary storage. Super Admins can place or release a hold per document in the verification queue. Restore procedures must reapply account deletions and holds before serving restored files. Backup retention and the legal notice need owner approval before collecting real evidence.
* Apply the ProtectVerificationEvidence migration before deployment. Older applications recorded with file extensions as document types need a corrected submission. Records already marked erased by older releases may have lost their storage keys. Reconcile these with backup records under controlled access before making erasure claims.

## Hosted sandbox on a development PC

The Development default, `Payments:Gateway=SSLCOMMERZSandbox`, uses the provider's [public example store](https://sandbox.sslcommerz.com/docs#initiate-payment) with fictional customer information. Only the selected amount, currency, generated test order reference, product details and callback URLs accompany this test identity. Keep sandbox databases separate from any live wallet. This mode pins the provider to `https://sandbox.sslcommerz.com` and is rejected in Production.

* Use **localhost** or **127.0.0.1** for Visual Studio or the AI launcher. The server uses the browser's loopback scheme and port for the return. On a different host, configure `Site:PublicOrigin` as the exact public HTTPS origin of the app. A public origin takes precedence. Use the same host in the browser.
* The browser posts back to `/payments/return`. RiseUp validates the transaction directly with SSLCOMMERZ. Loopback omits the IPN URL because the provider cannot reach the developer's PC. Public HTTPS hosts also receive notifications at `/payments/sslcommerz/ipn`. **Check payment** runs an authenticated order lookup. Only confirmed, low-risk, matching orders can add credits.
* For your own [sandbox account](https://sandbox.sslcommerz.com/register), set both `Payments:SandboxStore:StoreId` and `Payments:SandboxStore:StorePassword` in **RiseUp.Web.UI → Manage User Secrets**. Leave both unset for the public test store. Live credentials are read separately. The old offline simulator requires an explicit `Payments:Gateway=Sandbox` and a separate nonempty `Payments:WebhookSecret` for automated tests.
* The local wallet displays [SSLCOMMERZ](https://sslcommerz.com/wp-content/uploads/2021/11/logo.png) and [payment method artwork](https://sslcommerz.com/) from the provider's April 2024 asset collection. Brands belong to their respective owners. Available channels depend on the store.

## Enable credit purchases

1. Obtain an SSLCOMMERZ merchant store and ask the provider to enable the desired Bangladesh channels, including bKash and Nagad. The hosted page displays the channels activated for that store. Confirm fees, settlement terms and wallet availability with the provider. [Payment channels and pricing](https://sslcommerz.com/pricing/)
2. Apply the RiseUp migrations. On a new database, review and run `database/RiseUp_CreditPackages.sql` to install the existing BDT credit packages. It preserves an existing catalogue.
3. In staging, configure `Site__PublicOrigin` with the public HTTPS origin, `Payments__Gateway=SSLCOMMERZ`, `Payments__SslCommerz__TestMode=true`, and the test store ID and password. Initiation supplies `/payments/sslcommerz/ipn` as the notification URL and `/payments/return` as the browser return. Keep both reachable through the reverse proxy. Keep query strings out of outbound HTTP tracing because the validation API uses merchant credentials in its query. [Provider integration guide](https://sandbox.sslcommerz.com/docs)
4. From a verified founder’s wallet, check the merchant’s enabled payment methods, receipt and BDT amount. Check a completed payment, cancellation, delayed notification and replay. Each bank transaction should produce exactly one Purchased ledger entry. Use the live store credentials and `TestMode=false` when ready. Keep the public origin and database separate for each environment.
5. The worker checks uncredited pending orders and the previous 30 days of orders against the provider. Finance can rerun a lookup. `RequiresReview` flags mismatched amounts, currencies, high-risk results, missing or inconsistent credit entries and conflicting provider references. Investigate these and reconcile bank deposits, fees, refunds and chargebacks against the merchant settlement statement. Record any authorized compensating adjustment in Finance.

## Open registration and enable email

Set `Email__Enabled=true` and configure `Email__Smtp__Host`, `Port` (normally 587 with STARTTLS), `From`, and the relay credentials. Configure the public HTTPS origin used in email links. Verify delivery with a mailbox you control, then enable `Registration__Enabled=true`. Registration, email verification, resend and reset can be exercised while purchases are disabled. Confirm the published terms and privacy and retention notices before accepting public sign-ups.

SMTP workers claim individual outbox rows, retry after delivery failures and redact payloads after processing. A crash between relay acceptance and the database acknowledgement can cause a repeated email. Verification and reset links are single use. Monitor unprocessed mail, worker warnings and failed deliveries alongside the finance exception queue. The service can run with existing users while public registration is closed.

The ownership-transfer prototype is available in Development. Public releases keep existing cases readable and close initiation and decision routes until incoming-owner identity, consent, provisioning and access revocation are implemented together.

### Founder phone verification

Configure a Twilio Verify service with the SMS channel and the destination countries you serve.
Supply `Sms:AccountSid`, `Sms:AuthToken` and `Sms:VerifyServiceSid` through user secrets in development or the deployment secret store. Environment variables use the `Sms__` prefix. With these settings absent, the profile shows that SMS verification is unavailable. Enable delivery in the provider account before testing with a real number.

A founder requests a code from **Edit profile → Verify or change number**. Successful confirmation updates the contact number. The verified number is visible only to the founder and accepted investor connections.

## Audit hardening: host configuration and first administrator

Run one application instance for now. Local files, rate limit counters, SignalR connections and scheduled jobs are not a distributed deployment. Before scaling, provide shared private storage, a SignalR backplane, shared rate limiting, job coordination and a realistic load test.

Set `ForwardedHeaders__KnownProxies__0` (and subsequent array entries) to the immediate proxy's actual IP address. RiseUp trusts one forwarding hop, only from those addresses, for client IP and HTTPS scheme. Do not supply arbitrary networks or trust headers from public clients. The proxy must replace inbound forwarding headers, serve only your configured hosts, and be the only network path to Kestrel. With no configured proxy, forwarding is disabled. Set `AllowedHosts` to your deployed hostname(s).

Mount `DataProtection__KeyPath` on persistent private storage owned by the application user. The Docker image provides `/var/riseup/keys`; compose mounts a named volume there. Keep it stable across restarts and back it up securely. Use separate key directories and databases for each environment. This implementation persists keys; it does not itself encrypt that volume. Use encrypted disks and restrictive permissions. Losing these keys invalidates sessions and form tokens. Session hardening in this release intentionally requires primary users with older cookies to sign in again.

After applying migrations to an empty production database, use a private interactive terminal:

```sh
dotnet RiseUp.Web.UI.dll --bootstrap-admin
# Container example (configured deployment, migrated database):
docker compose run --rm web --bootstrap-admin
```

The command does not start the web listener. It asks for the operator-verified email, name and password, generates a fresh authenticator setup key and requires a current code before creating a Super Admin. Password and code input are hidden. Store the displayed setup key in the approved operator secret vault. Do not record/share the terminal session. Bootstrap refuses redirected input and refuses to create another administrator once any admin exists; it does not overwrite seeded or existing admins. Use a clean production database, never a copied demo database. Interactive QR enrollment, recovery codes, additional-admin management and audited MFA reset are still outstanding; this command is first-account provisioning, not a complete recovery system.

Production defaults to `Ai:ContentSafetyProvider=Disabled`. Posts and pitch submissions remain pending/unsent through the existing unavailable path; the demo keyword filter cannot approve them. Setting `Sandbox` in Production fails startup. Do not launch public publishing until a real provider or a properly authorized manual review queue is implemented and tested. Matching is a deterministic profile comparison, not a production AI model. Private pitch videos/documents must not be sent to AI without changing the agreed privacy requirements.

`docker-compose.yml` is a **local integration** file, not a production recipe. It requires a supplied SQL password, binds web and SQL ports to loopback and disables demo MFA. The local web container still uses `sa` to run migrations. A real staging/production deployment must apply migrations separately, use a restricted application SQL login, remove the SQL host-port mapping entirely and terminate HTTPS at the configured proxy. Never expose the local compose stack directly to the internet.
