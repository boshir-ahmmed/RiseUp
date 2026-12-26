# Business verification on desktop

## Walkthrough

1. As a founder, open **Verification**. The business panel at `/verification` shows the checks for your saved legal structure. If you are unregistered, you can continue with founder identity and pitching without business documents. Use **Set legal structure** or **Change legal structure** to open the field in **Startup profile**. Save the profile and return to **Verification** to see the updated checklist. Changing structure requires a fresh business review. The same checklist and optional evidence are available at `/profile-evidence`.
2. Open a check. Save a draft or submit the fields without a file. For a Bangladesh private limited company, the baseline covers the trade licence, e-TIN, RJSC registration, constitution and ownership/authority. Add VAT/BIN when applicable for six checks. Other structures retain the [structure-specific baseline](legal-verification-audit-review.md).
3. As a verification administrator or super administrator with MFA, open **Business and affiliation checks**. Select the company, verify local and sector applicability, and confirm scope. If more evidence categories apply, add them and reconfirm. Confirmation alone grants no approvals.
4. Compare the submitted values with an authorized source outside RiseUp. Check each matching field, confirm the legal entity, enter the private source, and give the founder a message. A trade licence needs the printed valid-through date. A director listing by itself cannot establish signing authority.
5. If proof is needed, name the exact gap and document in **Request proof**. The founder sees the request and can resubmit with a PDF, JPEG or PNG up to 10 MB. Preview the scanned document and return to the current review to make the decision.
6. As an investor, open the startup profile or follow the business checks link from the pitch room. The public result shows counts, scope, verified outcomes and dates. Drafts, pending reasons, registration numbers, files, private sources and reviewer messages stay out of the public result.

## Decisions and access

| Actor and condition | Action | Result |
| --- | --- | --- |
| Current founder, editable check | Save draft | Text is private to the founder. Files are submitted separately with a requested resubmission. |
| Current founder, complete form | Submit | Locks this submission for review. A proof request requires a new file. |
| Reviewer, missing or inconsistent details | Request changes or decline | Sends a private notification and permits revision. The public view gives no rejection reason. |
| Reviewer, information unavailable | Request proof | Opens the file input for this check. A decision cannot approve the file until that reviewer opens it. |
| Reviewer, all fields checked | Approve | Updates the approved snapshot and sends a notification. Approval requires a legal-entity match and a recorded source. |
| Reviewer or founder, stale version | Write | Refuses the stale write. Reload the current record. |
| All applicable checks approved | Confirm scope | The badge additionally requires active founder identity. There is no credit grant, balance change or change to pitch eligibility. |

Structured approvals expire at the end of the printed day in Dhaka. A replacement in review does not extend the prior approval. Old file/link approvals retain the existing 14-day counting window, with a renewal warning instead of a current badge. Optional evidence never increases the percentage. A confirmed scope is required before displaying a percentage.

## Storage and operation

Apply the SQL Server migration `20261225032704_BusinessVerificationForms` using the normal RiseUp migration process before upgrading the web application. It adds nullable snapshots and submission time plus a decision defaulting to zero on existing evidence. Existing file and reference records remain readable. SQLite demo startup adds the columns idempotently. Rolling back the migration drops the new snapshots and decision columns.

The web host uses its ASP.NET Core Data Protection key ring to protect draft, submitted and approved field snapshots, scoped to the evidence ID. Keep the production key directory private, persistent, backed up and shared across instances. Retain keys needed to decrypt older rows. Keep private document storage and the production scanner configured. Use fictional data in Development. Never put identifiers in public custom check labels.

Source verification is manual. There is no automated access to RJSC, NBR or municipal systems. The listed fields and requirements represent RiseUp workflow choices. Actual registry access, tax applicability and legal sufficiency require human assessment.

## Repeatable checks

Run the following with .NET 10 and the project's preview renderer dependencies installed.

```sh
dotnet build RiseUp.slnx -c Release
dotnet test RiseUp.slnx -c Release --no-build --filter 'FullyQualifiedName~BusinessForm|FullyQualifiedName~BusinessChecklist|FullyQualifiedName~ProfileTrust|FullyQualifiedName~Architecture'
```
