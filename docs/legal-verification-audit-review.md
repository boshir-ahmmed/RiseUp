# Legal verification audit review — 10 December 2026

Reviewed all 20 pages of **RiseUp startup legal verification and trust score.pdf** against the application, the previously agreed profile decisions, automated tests and browser flows. The document combines defects with a proposed product redesign. Its proposed weights, statutory requirements and implementation plan were evaluated as proposals, not instructions overriding the user's decisions.

## Confirmed defects corrected

- A manually created one-document checklist could show 100% despite missing the rest of the business evidence. Registered structures now have typed baseline requirements, and a reviewer must confirm the complete applicable checklist before a percentage appears. Missing baseline rows count in the denominator even before they are materialized.
- Approvals were not bound to the reviewed business identity. Approval now records the legal name, reviewer, time and source checked. Legal name, structure and country changes invalidate business approvals without cancelling founder identity verification. Ownership changes invalidate the checklist and prevent the former owner from viewing or submitting company evidence; the new owner must obtain fresh review.
- The review form could remove a required item while approving it. Requirement changes now have a separate audited workflow. Baseline requirements cannot be retired; additional or legacy requirements can be retired with a reason, preserving their files and requiring fresh scope confirmation.
- Private profile evidence was exposed to authorized reviewers as a raw file response. Review now uses scanned, watermarked PDF/image previews with no-store responses. The raw HTTP route was removed. Failed rendering does not satisfy the requirement to open evidence before approval.
- Long review/scope notes could exceed the shared audit table's 500-character reason limit. Private audit details are retained in numbered parts rather than failing the SQL Server save.
- Public profiles now explain the percentage with document statuses and check/expiry dates. The completion badge explicitly says **Required business documents verified**, includes the structure, and requires current founder identity plus every required approval and a confirmed checklist. Pitch rooms show the same live percentage and renewal information.
- Evidence screens and previews use the normal constrained page layout on desktop and mobile. Website validation now explains the required http(s) format instead of displaying a generic condition failure.

## Baseline and review policy

This is **RiseUp evidence policy version 1**, not a claim that the application has established every statutory obligation in every jurisdiction. The audit's legal citations and registry availability were not independently verified. Reviewers must assess jurisdiction, tax/VAT, local operations, representation and regulated activities, add applicable requirements, and record their findings before confirming scope.

| Declared structure | Baseline |
| --- | --- |
| Unregistered | No business checklist or business percentage |
| Sole proprietorship | Trade licence; tax registration/e-TIN |
| Partnership | Sole-proprietor baseline plus partnership deed |
| One person company | Trade licence; tax registration; incorporation; memorandum/articles |
| Private or public limited | One-person-company baseline plus current shareholder/director record |
| Foreign entity | Home-country registration; authority to represent |

OnePersonCompany and PublicLimited were appended to the enum without renumbering existing values. Baseline types have a unique index per startup and legal structure. Free-text additional requirements remain available. Changes to required rows, owner, legal name, country, structure or industry invalidate the scope fingerprint. Industry changes require a fresh applicability assessment; they do not automatically create purported legal obligations.

Approvers must explicitly confirm the current legal entity and record the registry/source or a justified visual check. Legal-name normalization ignores case and surrounding whitespace but does not strip suffixes such as Ltd or OPC. A printed trade-licence expiry is required; the application does not invent a fixed one-year expiry. Source outages do not automatically approve evidence or schedule a recheck. Reviewers must record an adequate alternative check or request correction.

## PDF proposal dispositions

| Proposal | Decision and implementation boundary |
| --- | --- |
| Four weighted pillars, trust levels, unregistered 40% cap | Not adopted. Preserve the agreed exact business-document percentage and underlying counts; 100% means all required documents approved. |
| Points for traction, profile completion, posting or good standing | Not adopted. Founder-reported metrics remain unverified and do not change verification or matching. No ratings were introduced. |
| Founder identity badge vs “Verified Startup” | The misleading pitch-room wording was already corrected in the preceding functional-audit change. Business verification now has separate, narrower wording. |
| Per-structure checklist; OPC/public limited | Implemented as the baseline and manual scope confirmation above. |
| Automatic sector/VAT requirements; editable catalogue table | Manual additional requirements supported. Automated legal applicability, VAT declaration logic and catalogue administration deferred pending a maintained policy source. |
| Identity and legal-name matching; registry evidence | Explicit name/source checks and private audit records implemented. No automated registry scraping, name-difference algorithm, fixed official-link directory or registry screenshot attachments. |
| Document/issuer/issue-date/number fields | Only the typed document category, review source, legal-name snapshot and review timestamps added. No new structured TIN, BIN or bank-number collection; encrypted number storage and duplicate-number detection deferred. Existing private uploads may contain such information. |
| File privacy and inline reviewer access | Watermarked, scanned, authorized previews implemented; original files, references and review notes are excluded from public status DTOs. Investors receive status, not private registry references or files. |
| Renewal replacement and 14-day grace | Preserved. A pending or rejected replacement retains the prior approval only through its original expiry plus grace; approval of a new document sets its new expiry. Expiry is evaluated on reads, without needing a scheduled score job. |
| Business badge and public freshness dates | Implemented with current founder identity, confirmed scope and all required approvals. Deleted/suspended startups do not expose business status. No new “suspicious” state was added. |
| Founder checklist and next-best-step points | Required rows and optional evidence are separated at `/profile-evidence`, linked from Settings and the owner’s startup page. No point-based recommendations or four-pillar wizard. |
| Separate admin queue, SLA age and review history UI | Existing evidence page enhanced with scope preparation/confirmation, previews and review controls. Audited decisions retained; separate queue/SLA dashboard and full history browser deferred. |
| Daily reminders, BIN/bank/address rechecks | Deferred. No automatic 30/7-day reminders, six-month registry check or twelve-month recheck job is claimed. |
| Duplicate detection; suspicious locks; fraud-based pitch blocking | Deferred. Existing moderation/suspension remains; there is no new automatic fraud determination or legal-document pitch gate. |
| Score-change history | Existing private action audit records decisions and checklist changes. No materialized score history or public score timeline. |
| Search sorting/filtering, directory/spotlight score chips | Deferred; public startup and pitch-room presentation implemented. |
| Reviewer conflicts beyond self-review | Self-review and owner review are blocked. Detecting every outside relationship or investment conflict requires a separate conflict-of-interest policy and data model. |
| Appeals and different-reviewer escalation | Deferred; no new appeal workflow in this change. |
| Connected-investor document request | Existing financial/legal NDA library remains separate. No automatic transfer of private verification evidence into that library. |
| High-value pitch threshold | Not adopted. Business registration, business documents, traction and a pitch video are not prerequisites for identity-verified founders to pitch from a published startup. |
| Seed trust levels and sample scores | Not added because weighted levels were not adopted. Browser fixtures use fictional evidence in a disposable audit database. |

The existing team-consent, co-founder identity, investor-affiliation, investment-publication and NDA rules remain in force. This is not an implementation of every feature proposed by Claude.

## Database upgrade

Apply `20261210102734_BusinessChecklistReview` through the normal EF migration process. Alternatively, `database/RiseUp_BusinessChecklistReview.sql` is an idempotent **incremental** SQL Server script for databases already migrated through `20261209180609_FounderTeamVisibility`; it is not a fresh-schema installer. Older databases should apply the full EF migration chain first. SQLite development databases use the repeatable automatic upgrade.

Existing evidence, references and files are retained. Legacy rows become `Other`; no legal-name approval snapshots or scope confirmations are invented. Consequently, previous business approvals must be reviewed again before contributing to a percentage. Prepare the baseline, retire duplicate legacy requirements with a recorded reason when appropriate, submit/review the typed rows, and confirm the complete applicable scope. Personal identity and investor affiliation approvals are not reset by this migration.

The change has not been merged or deployed to production.

## Validation

- Release build: zero warnings and errors.
- 237 automated tests passed with live SQL Server enabled: 167 facade, 61 HTTP smoke and 9 architecture tests, no skips.
- New cases cover all six registered structures at zero/partial/complete, repeat-safe preparation, legacy one-of-one inflation, required-item demotion, name/source and self-review guards, requirement retirement, ownership changes, private-data exclusion, legal identity changes and repeatable legacy SQLite upgrades. Existing tests cover the exact grace cutoff and renewal behavior.
- Browser flows exercised founder uploads, admin scope confirmation, watermarked multi-page PDF preview, long review notes on SQL Server, required name/source checks, public 0/50/100 percentages, completion badge, pending/rejected renewals, legal-name changes and reversion, and 390px owner/admin/public layouts. No browser JavaScript errors. Public HTML excludes private reference URLs, filenames and review notes.
- Inspected rendered public verification and private-preview screenshots.
- EF reports no pending model changes. The SQL script upgraded a database at the previous migration, retained a legacy evidence row without inventing approval snapshots, and succeeded when repeated. The live SQL Server integration suite also passes its migration and persistence checks.
