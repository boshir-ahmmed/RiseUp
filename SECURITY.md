# Security

## Controls implemented
* Passwords: ASP.NET Core Identity PBKDF2 hashing; lockout after 5 failures for 15 minutes; generic error messages.
* Reset/verification tokens: random 256-bit, stored as SHA-256 hashes, single use; reset expires after 60 minutes.
* Sessions: HttpOnly, SameSite=Lax, Secure outside Development; 8h sliding expiry. Primary-account security stamps and team session versions are checked for cookie requests and chat operations; password changes revoke other sessions.
* Authorisation: named policies per role; **every admin policy requires an MFA claim**; object-level checks in every
  Facade use case (IDOR tests T32); least-privilege admin areas (test T29).
* CSRF: global `AutoValidateAntiforgeryToken`; tokens on every POST form; `X-CSRF-TOKEN` header for `fetch`.
* Headers: CSP (`script-src 'self'`), `X-Content-Type-Options`, `X-Frame-Options: DENY`, `Referrer-Policy`,
  `Permissions-Policy`, HSTS outside Development, `noindex` on private routes, correlation IDs.
* Rate limiting: sensitive authentication POSTs and request-sending endpoints; account pages remain browsable. MFA uses persisted five-minute single-use challenges, five account-wide failures/15-minute lockout and real-code replay detection. Trusted proxy headers are processed before limits and HTTPS redirects.
* Uploads: extension allow-list + magic-byte signature check + size limits + private storage with opaque keys +
  quarantine until a malware scan passes; infected files deleted.
* Hosted payments use an authenticated SSLCOMMERZ lookup with order, BDT amount, currency, bank reference and risk checks. The simulator uses signed callbacks. Browser returns open the wallet. Unique ledger and bank references prevent duplicate credits.
* Privacy: restricted fields are never placed in DTOs/HTML for unauthorised viewers (tests T23, smoke tests);
  private-message inspection is report-scoped, reason-required and audited (test T34).
* Dependencies: `dotnet list package --vulnerable` clean (patched `System.Security.Cryptography.Pkcs` pinned).

## Known gaps / hardening backlog
* CSP allows inline **styles** (`'unsafe-inline'` in `style-src` only) for per-startup colours; move to classes or nonces.
* First-admin TOTP setup is available through the local `--bootstrap-admin` command (see DEPLOYMENT.md). Optional enrollment UI, recovery codes, additional-admin provisioning and audited MFA reset remain incomplete. Demo codes are disabled outside Development.
* Production rejects the payment simulator and provider test stores. Configure a live merchant store for sales. Production content moderation defaults to unavailable and refuses the sandbox; a real provider or manual review queue remains required before public publishing. Matching is deterministic and labelled accordingly.
* The email worker uses STARTTLS and a configured public link origin. Keep SMTP credentials and unprocessed outbox payloads private.
* Non-development hosts require a persistent data-protection key directory. Encrypt and restrict it through infrastructure controls. The application currently targets one instance; distributed storage, limits, SignalR and scheduler coordination remain outstanding.
* Legal templates are drafts for review by Bangladeshi counsel.

Report vulnerabilities privately to the maintainers; do not open public issues.
