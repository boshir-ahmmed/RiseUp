# Functional and flow audit review — 10 December 2026

Reviewed the 14-page **RiseUp functional and flow audit** against the application, existing requirements and tests. The document's recommendations are proposals; they do not override the owner's privacy, consent or early-stage eligibility decisions. This follows the [earlier security and usability review](claude-audit-review.md).

## Findings and disposition

| Finding | Verification and action |
| --- | --- |
| B1: Uploaded deck replaced by template slides | Confirmed and fixed. The room displays the uploaded PDF's actual pages, rasterized on the server after adding the viewer/account/date watermark. Each page rechecks access and scan state; recipients cannot fetch the original PDF through the media URL. Uploads no longer create placeholder slides. Written slides remain an alternative when no PDF is attached. New deck uploads require an unencrypted PDF, 1–20 pages and ≤20 MB. Existing PowerPoint uploads prompt their owner to export to PDF. |
| B2: Invisible draft startup, misleading publication messages | Confirmed and fixed. Dashboard and Pitch Studio explain private status and link to publication. Sending requires a published page, with the note saved and no credit charged on rejection. Approved posts on draft startups are described as saved and waiting for startup publication, including their library badges. Paid promotion is blocked until publication, and active campaigns pause while the startup is private. Identity verification remains required; business documents, traction metrics and videos remain optional. |
| B3: Acceptance opens the wrong chat | Confirmed and fixed for both the request list and pitch room. Successful acceptance resolves the connection belonging to that request and redirects to its exact conversation. Connection notifications use the same destination. |
| B4: Spaced financial claims bypass demo moderation | Confirmed for the sandbox adapter. It now recognizes compacted spacing/punctuation in common misleading claims. This is still a deterministic development filter, not production-grade moderation. The earlier change disabling sandbox moderation in production remains in effect. A production provider is still required. |
| B5: Invalid package form loses edits | Confirmed and fixed for ask, written slides and story forms. Failed submissions render the submitted values, including invalid numeric input, without replacing saved data. |
| B6: Founder name defaults to “Founder” | Intentional privacy behavior, not a defect to solve by exposing legal names. Registration no longer promises a legal-name fallback. The private dashboard greeting was fixed in the earlier review. Public names remain optional; legal names remain private. |
| B7: Raw error codes in flash messages | Confirmed and fixed. The visible flash banner contains the human-readable message only. Structured API error codes are retained. |
| B8: Phone validation/normalization | Partly confirmed. Short numbers were accepted at registration; they are now rejected. Registration and phone verification share normalization for local Bangladesh numbers, Bengali digits, country-code variants and international numbers. The claim that formatting variants bypass uniqueness was not reproduced: canonical database uniqueness already existed and remains covered by SQL Server tests. No existing phone records are silently rewritten. |
| B9: Rejection reason codes instead of guidance | Confirmed and fixed. Pitch/post feedback explains insufficient text and misleading return claims, with a safe generic explanation for unknown reasons. |
| B10: Decline wording and missing reasons | Fixed the request, sent-pitch and room labels to “Declined”. The room offers optional stage, sector, ticket and timing reasons. Decision notes are limited to 500 characters and displayed to the participants. Quick decline from the request list remains available without a reason. |
| B11: Invented founding year and confusing package version | New registrations no longer invent a founding year. The existing UI already handles an unknown year. Package counters remain revision counters because they detect package edits after sending; visible labels now say “revision”. |
| B12: Downloading identity documents for admin review | Confirmed and fixed. The authorized POST review action displays watermarked PNG pages for PDFs and images, with no-store responses and CSRF protection. Original evidence is not delivered by that action. Existing subject, reviewer, scan, retention and access-audit checks remain. Screenshots cannot be prevented. |

## Flow recommendations

| Flow | Decision |
| --- | --- |
| 1. Founder onboarding | Added a short ordered setup section and a publication-aware primary action. Did not make logos, metrics, videos or business documents mandatory: that would exclude idea-stage startups contrary to the agreed rules. A dynamic multi-step progress component remains optional future work. |
| 2. Duplicate deck/team/document editing | Confirmed separate stores and editors. Deferred consolidation: merging these requires migration and explicit decisions about per-pitch attachments versus post-connection grants. Do not automatically import unapproved team members into public listings or discard existing files. |
| 3. Verification badge meaning | Pitch room and startup cards now say “Founder identity verified”; the shared investor tick says “Investor identity verified”. Existing business-document percentages remain separate. Also found and closed an eligibility gap: investor affiliation approval is now required for receiving new pitches and accepting pending pitches. No affiliation approval is fabricated for existing accounts. A universal explanatory popover remains future work. |
| 4. Fit warnings | The investor profile already explains preference overlap. A send-page/room comparison and extra “send anyway” interaction are deferred; there is no new restriction on pitching outside preferences. Founder-reported metrics remain excluded from verification and eligibility. |
| 5. Investor onboarding | Added setup links for identity, affiliation review, preferences and receiving pitches; empty recommendations explain how to proceed. Verification comes before accepting pitches. A canonical sector picker and alternate discovery ranking remain future work. |
| 6. Connection and meetings | Fixed the wrong-chat redirect. Existing meeting proposal/calendar controls remain. Meeting-link fields, reminders and a new conversation starter panel are deferred. |
| 7. Notifications | Connection notifications now target the correct conversation; document-sharing notifications identify the startup/file and link to its library row. Notification emails preserve valid same-origin internal destinations and fall back to the dashboard for unsafe/absent links. A full rewrite of every meeting/report notification is deferred. Legal names remain private. |
| 8. Waiting states | Library scan badges and grant controls now refresh without reloading or discarding forms. Admin evidence is scanned on opening before preview, with the existing background retry path retained. Eager scanning of every verification upload is deferred; approving without a clean result remains prohibited. |
| 9. Verification queue | Added private evidence viewing. The larger Applications/Portraits/Transfers tab redesign and transfer-status copy pass are deferred. |

## Validation

- Release build: no warnings or errors.
- 222 automated tests passed: 152 facade/infrastructure (including live SQL Server), 61 HTTP and 9 architecture checks; no skipped tests.
- New regression coverage: three actual PDF pages, page bounds, recipient authorization, original-source denial, revocation and pending scans; paid promotion pause/resume around publication; admin PDF/image preview access; unpublished startup pitch blocking; exact conversation resolution and redirects; form preservation; phone formats; affiliation approval; obfuscated demo moderation.
- SQL Server browser checks: 89 general route, role, form and responsive checks passed without JavaScript errors or failed local requests. Team approval/visibility/profile navigation passed at 390, 768 and 1280 pixels.
- Focused browser checks verify uploaded PDF navigation, watermark rendering, invalid ask preservation, recipient access and admin evidence review. Desktop and mobile screenshots were inspected. Library scan refresh was verified to enable sharing while preserving a selected upload.

## Operations and remaining limits

No data migration or live deployment is included. Poppler's `pdftoppm` must be on the application process PATH; Docker and CI install it. Local Windows/Visual Studio users must install Poppler and restart their process after updating PATH. The renderer uses private temporary files, two concurrent rendering slots and a 15-second child-process timeout. Preview errors fail closed. Keep Poppler patched alongside the application runtime.

The document consolidation, fit comparison, meeting reminders and larger admin navigation changes above remain a separate product pass. This review does not claim that deterministic sandbox moderation is ready for production, or that identity verification guarantees a business or investment.
