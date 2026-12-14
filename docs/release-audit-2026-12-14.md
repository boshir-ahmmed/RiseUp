# RiseUp release audit · 14 December 2026

The baseline is merged main at `ea116e7` including PR 61. The release assessment is **hold public launch**. The production configuration cannot moderate new posts or pitches. Real provider validation and deployment checks are outstanding.

## Findings before changes

| Priority | Finding | User impact and recommended action |
| --- | --- | --- |
| Critical | Production moderation only supports disabled mode. The sandbox is correctly restricted. | Every new pitch and post fails closed. Provide a bounded, opt-in service integration. Require an approved provider and a staging acceptance run before launch. |
| High | The library checks investor verification and grants on open, but overlooks the originating startup's deletion or suspension. Lists and NDA acceptance use different checks. | Stop serving inactive shares, check current ownership on changes and keep revocation available. Preserve the explicit grant, NDA and watermark rules. |
| High | The pitch transaction reuses tracked preflight entities after a potentially slow content check. | A user who pauses pitches or changes verification during review can see the earlier state applied. Read fresh eligibility before charging. |
| High | A private message report lacks the normal membership check. Resolved reports can be inspected or decided again. The chat UI has no reporting action. | Require active membership and a matching message, provide reporting in chat and restrict inspection to open reports with recorded reasons. |
| High | Profile evidence cleanup misses individually deleted team accounts and the new approved legal name and registry fields. | Extend scheduled erasure and close access to deleted subjects. Keep investigation holds for identity applications intact. |
| High | Finance searches filter only the latest 100 rows. The overview counts every non-paid row in that subset as requiring review. Long adjustment reasons exceed the ledger column. | Filter before limiting, count actual review cases across all rows and validate finance entries. No automatic refund workflow was found. |
| Medium | Startup cards use the stored verification flag past its deadline. Owner workspace requests call the public detail procedure and can inflate profile views. | Apply the same deadline as the detail page and exclude owner activity. |
| Medium | The seeded site names omit the protocol required by Settings. Saving unrelated edits can fail. | Display safe legacy hostnames as HTTPS addresses in the editor and fix seed defaults. |
| Medium | The founder library loads up to 500 investors per document, then queries each grant separately. Discovery also queries relationships per candidate. | Batch grants and relationship lookups. Avoid hiding grants for investors outside the first 500 or whose verification lapsed. |
| Medium | The moderator resolution field lacks an accessible name. Several admin notes can exceed the database limit. | Label inputs, constrain lengths on both sides and return useful validation messages. |
| Low | Development ownership transfer lacks incoming consent and provisioning screens. | Label its limitations. Keep real transfer actions disabled until both steps exist. |

## Coverage and release evidence

- With a disposable SQL Server 2022 database, Chromium passed 89 guest, user, admin, media and form checks. The checks included registration/email confirmation, investor shortlisting and pitch room, sandbox credits, team messaging and the four admin roles. A separate 390px pass completed 58 route and sign-in checks. No browser errors or failed local requests appeared. The checks overlap.
- The team workflow covered founder selection, member approval, removing and restoring visibility, private founder identity and working individual profiles at 390, 768 and 1280 pixels. Mobile screenshots of the library, finance and Settings were reviewed.
- A SQL Server copy-only backup with checksum restored into a separate database. DBCC CHECKDB returned no errors. Recovery contained 209 startups and 339 primary accounts after test registration. This exercise covers database recovery only. Private file storage and key recovery still need a coordinated deployment rehearsal.
- Reviewed role policies, verification, consent, investment publication, document grants, requests, promotion pauses, wallet ledger, hosted settlement checks, background jobs, production startup and previous audit dispositions. Browser runs use simulated payments and demo email. Automated checks cover the 14-day grace period, NDA, watermarking, revocation, amount consent, payment replay and promotion charging.
- These checks sample primary journeys and representative data. They do not establish that every button works, certify accessibility or measure production capacity. Live mail, SMS, payment settlement/refunds, content review, scanner, storage permissions and legal terms need operator validation. No real customer traffic or production data was used.

## Changes and decision after review

**Keep the release on hold pending a staging rehearsal.** The application now has an opt-in HTTPS connection for an operator-approved text moderation service. No service was selected, contacted or enabled. Without configuration, production keeps drafts and does not debit a credit when moderation is unavailable.

| Area | Changes in this review | Remaining limits |
| --- | --- | --- |
| Pitching and publishing | Read fresh startup, investor and credit eligibility inside the transaction after moderation. Preserve unpublished drafts and the existing fail-closed decision rules. | Test provider policy quality, timeouts and end-to-end charging in staging. Only text is screened. |
| Documents and privacy | Check current ownership for library changes. Hide and deny access to inactive startup shares, including NDA acceptance. Show old grants for revocation when an investor is missing from the connection list. Remove deleted team evidence and legal-name/source fields during erasure. Exclude inactive subjects from reviewer queues. | A suspension temporarily disables access. Explicit grants resume if the startup is reinstated. Prior downloaded copies remain outside the app. Scheduled erasure requires working jobs and storage. |
| Chat and moderation | Add a report action on received messages, verify membership and the message relationship, constrain inspection and resolution to open reports and label moderator fields. | Inspection covers reported message text. Reviewing attachments, appeals and full investor suspension controls remain separate work. |
| Finance | Search by order or provider reference across history before returning up to 100 matches. Link the review count to the matching status. Reject invalid credit types, excessive amounts and overlong audit notes. | No bank refund or dispute processing was added. A compensating credit entry only changes the platform wallet. |
| Startup experience | Remove expired verification from directory cards, stop counting owner activity as views, accept existing demo hostnames in Settings and label the limited transfer demo. | No historical view counts were rewritten. Ownership provisioning and additional administrator recovery remain outstanding. |
| Performance | Use one grant lookup for a startup, a joined eligibility query for shared documents and batched connection/block exclusions for discovery. | Discovery still selects from a bounded pool. The audit did not measure concurrent load or capacity beyond the seeded demo. |
| Database and consent | No schema changes. Existing identity, 14-day grace, document percentage, team consent, investment visibility and NDA decisions remain in force. | Earlier migration requirements still apply to older databases. |

## Moderation setup for a staging operator

Use an approved service that implements the following contract. The service must evaluate RiseUp policy, including misleading investment claims. The adapter does not contain a classifier.

1. Configure `Ai__ContentSafetyProvider=Http`, `Ai__ModerationEndpoint` with the full HTTPS endpoint and `Ai__ModerationToken` through the deployment secret manager. The URL cannot contain credentials, a query or a fragment. The token is sent as a bearer credential. Avoid logging request bodies and credentials.
2. The service receives a JSON POST containing only `purpose` (`pitch` or `post`) and `text` (the pitch note or post title and body). Review the provider's handling of personal information entered in free text. The application does not attach chat history, files or account records.
3. Return HTTP 200 and one JSON object such as `{"decision":"approve","modelVersion":"policy-v1"}` or `{"decision":"reject","modelVersion":"policy-v1","reasonCode":"misleading_financial_claim"}`. The version must contain 1–40 characters. The optional reason code is limited to 60 characters. The client uses an eight-second timeout, an 8 KiB response limit and no redirects.
4. Rehearse approval, rejection, service outage and a simultaneous investor pause using fictional accounts. Check the recipient inbox, saved draft, wallet and ledger. Only a delivered pitch should consume one credit. Exercise rejected post edits and verify the last approved version stays live. Switch the provider to `Disabled` if review must be paused.

## Release checks that still require a deployment

- **Platform owner** — choose the moderation service and confirm policy, content handling and escalation coverage. Review the draft legal terms and NDA before inviting real users.
- **Operations** — verify delivery of account links and notifications, malware scanning, scheduled jobs, persistent keys and private storage under the actual deployment identity. Restore a coordinated backup of SQL, files and keys into an isolated environment and open a retained file.
- **Finance** — reconcile a test purchase and duplicate callback against provider and wallet records. Establish the refund and dispute process before enabling live payments.
- **Product and support** — exercise account recovery and moderation escalation with designated staff. Plan for unfinished ownership transfer, additional administrator provisioning and appeals. Confirm acceptable load times with realistic concurrent traffic.

## Results after fixes

- All 251 automated checks passed in Release mode with SQL Server enabled. The 181 business and persistence tests include 14 new cases. All 61 HTTP tests and 9 architecture tests passed. No tests were skipped.
- Both Chromium sweeps passed again (89 general and 58 mobile checks). The 390px sweep found no horizontal overflow, duplicate IDs or visibly unlabelled form inputs on the sampled pages after the moderator label fix.
- An additional browser run retrieved a historical paid order by lower-case provider reference, saved a startup with a legacy website entry, submitted a chat report, inspected it from the moderator queue and confirmed that resolving the report removed the inspection controls.
- A separate SQL Server browser run exercised the revised evidence queue with a real three-page fixture, watermarked review, private notes, public 0%, 50% and 100% states, pending/rejected renewals, legal-name changes and mobile layouts. These flows use fictional records.
- Regression tests simulate the content service decision contract and switching off pitch receipt while moderation is in progress. Live provider availability and decision quality remain unverified.
