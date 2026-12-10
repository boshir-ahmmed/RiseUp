# Review of “RiseUp audit — system analyst and user view”

Reviewed 10 December 2026 against `origin/main` at `6c1a11b` and the fixes in this branch. The PDF is external review evidence, not authorization to change RiseUp's agreed privacy or verification policies. This report separates reproduced defects, outdated claims, chosen fixes and work still open. It is not a claim that the site is ready for public launch.

## Priority findings

| PDF item | Independent finding | Result of this pass |
|---|---|---|
| C1: production administrators cannot be provisioned | Confirmed. Demo seeding is Development-only and no enrollment path existed. A database operator could manually provision a secret, so “no admin can ever sign in” was too absolute, but there was no supported setup. | Added interactive `--bootstrap-admin`: empty-admin database only, password policy, generated authenticator key, real-code confirmation and audit entry. No web setup endpoint. **Partial:** QR enrollment, optional user MFA, recovery codes, additional-admin management and audited resets remain. |
| C2: sandbox moderation in production | Confirmed. A keyword filter was the default everywhere. | Production now defaults to an unavailable provider, so posts/pitches cannot pass moderation accidentally. Explicit production Sandbox configuration fails startup. Matching is labelled and named as deterministic profile matching. **Still a launch blocker:** implement a real moderation provider or a permissioned manual review queue. This pass does not make images/videos content-moderated. |
| H1: proxy IP/HTTPS handling | Confirmed. | Added explicit trusted-proxy IP configuration and one-hop forwarded IP/protocol handling before HTTPS redirection and limiting. Untrusted forwarded headers are ignored. Operators must configure their actual proxy; see DEPLOYMENT.md. |
| H2: browsing consumes authentication budget | Confirmed. | Moved auth limits to sensitive POST actions. Login, registration, MFA form and access-denied GETs do not consume the budget. The IP ceiling remains an abuse defense alongside database-backed account lockout; it was not replaced by a trivially bypassable identifier-only limit. Busy shared networks still require operational tuning. Authentication now precedes account-keyed request limiting. |
| H3: cannot revoke trust/suspend investors | Partly confirmed. `VerificationStatus.Revoked` is unused and there is no complete admin people-management UI. However `ExpireAsync` and `/admin/verification/expire` already remove founder/investor verification and cancel pending requests; founder-managed team deactivation also exists. | **Open:** explicit reasoned revocation, investor/account suspension management, search and notifications across all affected flows. This pass additionally rejects suspended/deleted primary accounts during login and cookie validation, but does not claim an admin suspension workflow. |
| H4: cannot change passwords; teams have no email | Password-change gap confirmed. “No team email” and “cannot reset” are false: team email is mandatory and founders already issue resets. | Added current-password-confirmed password change for every signed-in role, reachable from My profile and settings. Team session versions and new primary-account security stamps invalidate old cookies; primary password resets also invalidate sessions. Existing primary cookies without a stamp must sign in again. Chat operations revalidate sessions. Mandatory first-login rotation remains separate work; founder-assisted team reset policy is retained. |
| H5: unlimited MFA challenge guesses | Confirmed. | Database-backed, five-minute, single-use challenges; five failures trigger account-wide 15-minute lockout, including across new password sign-ins; constant-time TOTP comparison; real-code replay prevention. Changing a password invalidates pending challenges. Tests cover expiry, account binding, copied challenge reuse, fresh-challenge lockout and real RFC TOTP vectors. |
| M1: ephemeral data-protection keys | Confirmed deployment risk, not a guarantee that every host restarts with new keys. | Non-development hosts now require a private persistent key directory. Compose has a dedicated volume. A restart test verifies old protected values can be read by a new service provider. Encryption/backup/access permissions remain infrastructure responsibilities. |
| M2: unsafe staging compose | Confirmed for public exposure; the file was labelled local integration. | Removed default SQL password, bound host ports to loopback, disabled demo MFA outside Development, added persistent keys. Fixed the container health-check prerequisite by installing curl. **Still local-only:** compose uses `sa` for automatic migrations; real staging/production requires a separate migration identity, restricted app identity and no SQL host port. |
| M3: single-instance assumptions | Confirmed. | Documented the one-instance boundary and migration needs: shared private files, SignalR backplane, distributed limits, coordinated workers and load testing. No scale claims or pretend distributed implementation. |
| M4: pitch-room ID enumeration | Confirmed for the room page: foreign IDs redirected while absent IDs returned 404. | Both cases now return 404, with HTTP regression tests. This is a targeted fix for the reported room GET; it is not a claim that every application error response has been normalized. |

## Specification claims checked

| Claim | Current evidence and disposition |
|---|---|
| FR-031/032 investment entry and confirmation absent | Outdated as a blanket claim. `InvestmentsController` and `InvestmentFacade` provide connected company/investor proposals, optional PDF evidence, counterparty confirmation, fresh revisions and separate mutual publication/amount consent. Historical off-platform entry is a narrower remaining gap. Do not restore unconfirmed public investment claims. |
| FR-118 post image upload absent | Outdated. Post composer and `PostFacade.AttachImageAsync` support scanned image uploads. |
| FR-009 optional founder/investor MFA absent | Confirmed. First-admin provisioning does not implement voluntary enrollment and recovery for all users. Remains partial. |
| FR-155 moderators cannot remove reported posts/comments | Confirmed: reported-object hiding/removal and a full warning/remediation workflow remain incomplete. Keep this as priority trust-and-safety work. |
| FR-153 appeal form absent | Confirmed. A formal appeal case workflow remains open. |
| FR-169/SR-11 all notifications are in-app only | Incorrect. `ActivityRecorder.NotifyAccountAsync` enqueues email; `EmailDelivery` sends primary-account request, message, verification and receipt notifications, plus verification/reset links. Team alerts remain in-app, and complete lifecycle/reminder/preferences coverage and actual provider delivery still need review. |
| SR-24 no payment reconciliation job | Incorrect. `CommerceJobs` periodically checks due orders through the provider and exposes discrepancies to Finance. Bank settlement review is still operational work. |
| FR-165/no retention job | Too broad. `ScheduledJobs` runs evidence erasure with legal-hold controls. Approved financial/audit retention schedules and corresponding purges remain open; this pass does not invent legal retention periods. |
| FR-142 no refund flow | Confirmed: manual compensating ledger adjustment exists; a dedicated, authorized technical-failure refund workflow remains open. |
| Traceability is stale | Confirmed. Corrected affected rows and recomputed all 253 status counts. Gallery management, optional MFA, operational integrations and retention gaps remain visible instead of being marked complete. |

## User-interface review

| Observation | Disposition |
|---|---|
| Guest feed links all redirect to login | Not true in current main: post titles, comment counts and comment links already open public post pages. Like/save actions correctly require sign-in. No need to gate public reading. |
| Founder name should appear after sign-in | Rejected: conflicts with the agreed policy. Founder legal names remain private; an optional public name is used publicly. The fallback card now explains “Public name not provided.” The private dashboard greeting uses the owner's own name without changing public identity claims. |
| “Business documents: Not registered” looks negative | Changed to “Business registration not declared” with an explanation that founder identity is checked separately. Did not claim a missing trade licence, hide verification percentages or imply identity verifies a business. |
| Raw `Mvp`, `PreSeed`, `SeriesA` | Added shared display labels used by product-stage controls and both matching paths: MVP, Pre-seed, Series A, Early revenue. |
| Metrics have no period | Existing save validation already requires a non-future reporting period and normalizes it to a month. Legacy fixture metrics can lack one. Do not invent historical reporting dates; owners should update legacy entries. |
| “AI Model 2” label | Replaced user-facing engine label with “Profile matching”; renamed the implementation to reflect deterministic behavior. No production AI claim. |
| Team seats wording | Now reads “1 of 5 used” and explains that deactivated accounts count. |
| Unlabelled deck, fund-allocation, document-label, agenda and admin rejection fields | Added specific accessible names, including per-slide and per-allocation positions. This is a targeted accessibility repair, not full WCAG certification. |
| Pending founder does not know what unlocks | Added a dashboard explanation: sending pitches and connection requests requires identity verification; profile/package preparation is available beforehand. Separate per-page hints can be expanded later. |
| Investor discovery has inconsistent menu names | Unified navigation entry to “Discover”; page headings still explain which profiles are being discovered. |
| Match reasons should use more signals | Ticket/geography logic exists in the fallback; the regular matcher remains a limited sector/stage/public-text heuristic. Enriching that algorithm is separate work. Founder-reported traction must not affect matching or verification under the agreed rules. |
| Ownership-transfer count has no link | Linked it to the actual existing section at `/admin/verification#ownership-transfers`. Public transfer decisions remain disabled until the full consent/provisioning workflow is implemented. |
| Post views differ from trending startup views | These count different objects and periods. Added “post views” and an explicit tooltip for seven-day/total startup profile views. Do not merge unlike counters. |
| Reused demo portraits and odd view counts | Confirmed fixture limitations. No real identities are represented. Did not infer a person's gender from their name or silently rewrite users' saved data. Unique neutral demo artwork and realistic fixture counts remain presentation work. |
| SEO metadata, Open Graph, robots/sitemap absent | Remains growth work. Any sitemap must filter by publication/visibility, not expose private drafts or equate identity with company verification. |
| Public responses show no-store | Antiforgery forms and personalized shells make blanket public caching unsafe. Retained existing behavior; a deliberately separated anonymous cacheable surface needs its own privacy/revocation design. |
| 10,000-startup load test | Not done in this pass. Demo timing is not production capacity evidence. |
| Safari/Firefox coverage | Not claimed. Browser checks here use Chromium. |

## Additional confirmed fixes

* Replaced the exposed repository field with a protected property and removed the redundant isolation-level conditional. Financial transactions remain Serializable.
* Disabled the Kestrel Server header.
* The fresh dependency scan found [GHSA-47j5-f64q-w7xc / CVE-2026-136581](https://github.com/advisories/GHSA-47j5-f64q-w7xc), an Identity passkey resource-exhaustion issue. RiseUp does not expose passkey flows, but the referenced Identity package was in the affected range. Updated .NET packages and the container runtime to 10.0.16; the repeat package scan reports no known vulnerable dependencies. Runtime patching is also required on non-container hosts.
* Primary-account cookies now reject deleted/suspended users and changed credential/MFA/role state. Previously only team sessions were revalidated.
* No schema migration is required by this patch. MFA challenge/replay records reuse the existing account-token table; indexes and account concurrency controls already exist.

## Verification and limits

Release build and all 206 automated tests passed, including SQL Server integration (139 Facade, 58 HTTP smoke and 9 architecture tests). New tests cover the security changes above, proxy spoofing, persistent keys across hosts, public-name privacy and the normal-browsing rate-limit regression. The final Chromium role/route run passed 89 checks with no browser errors or failed local requests, after explicitly approving the demo member through the member UI. The separate focused UI check passed the updated labels, private greeting, password form, admin queue link and public team visibility. The SQL integration now also exercises real-TOTP bootstrap and challenge/code reuse rejection. EF reports no pending model changes. The repeat dependency scan reports no vulnerable packages in the current NuGet advisory feed.

The browser audit runs against an isolated, freshly migrated SQL Server database with fictional demo users. It does not access the user's localhost database, real mailboxes, live payments or production infrastructure. New-demo team members are private until they approve their own listing; a guest 404 in that state is expected, not a reason to bypass consent. The SQL browser flow independently verifies approval plus founder selection, public list/profile links, unchanged-save persistence, owner hiding/restoring and 390/768/1280-pixel layouts. A rapid-navigation chat poll produced a SQL cancellation log after its client request was canceled; no completed browser request in that pass returned a server error. This does not substitute for a load/soak test.

The most important remaining work before a public launch is a real content-moderation/review path, complete admin trust/suspension and reported-content actions, MFA recovery/additional-admin management, and deployment/provider validation. Broader product gaps listed above remain explicitly open.
