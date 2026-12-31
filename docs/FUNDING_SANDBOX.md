# Investor funding practicum

Run RiseUp in Development against a separate demo database. Use fictional amounts, bank references and files only. This exercise has no live investment gateway, real bank destination or custody of funds. The existing investment record remains the place to record an external investment. Its publication rules, pitch tokens and wallet ledger are unchanged.

## Eligibility

| Action | Who can proceed | If a check fails |
| --- | --- | --- |
| Propose or accept terms | Connected investor and founder with current identity, affiliation and published startup | Renew verification or withdraw the proposal |
| Choose payment, submit evidence, match or confirm | Same participants and assigned Finance reviewer at their respective steps, with all business checks current | Complete the legal structure checklist, including any additional required evidence |
| Handle a late provider response | Server lookup of a saved order | Hold a paid result if eligibility changed |
| Correct or close a case | Participants can withdraw unused terms or report a problem. Assigned Finance can request corrections or close review | No payment or wallet effect |

For a new demo startup, declare its legal structure and complete **Verification** with a verification administrator before the payment step. An unregistered startup can still pitch and agree on terms. The full fictional network includes example approvals. A smaller or previously edited demo may need a reviewer to complete the checklist.

## After pulling the changes

1. Stop the running app in Visual Studio, pull the latest main branch and rebuild the solution.
2. Launch the same Development profile and database. With initialization enabled, SQL Server applies the pending migrations and SQLite upgrades the existing demo tables. Back up your local demo before upgrading.
3. Check the startup business status in **Verification**. If no legal structure is declared, use **Settings → Legal structure** and complete the required checks. The verification administrator confirms the checklist and reviews the evidence. The Finance account handles transfers separately.
4. Open an existing confirmed bank case from **Funding activity** in each participant account. The original preview choices did not grant publication permission. Both people must save **List this relationship**. Optional amount sharing is per transfer. See **Invested in** and **Investment history** on the investor profile.
5. A validated SSLCOMMERZ test receipt remains a gateway exercise. Use the bank example below to rehearse portfolio updates.

## Rehearse with three desktop sessions

Use separate browser profiles for Sadia, Farhan and Kamal. Sign in with the seeded demo credentials. The Finance administrator also completes the demo MFA challenge.

1. As Sadia Haque, open **Connections → Nodi Freight → Start funding**. Choose an investment type and funding round. Enter a fictional agreement reference, date, purpose and amount. Submit the terms.
2. As Farhan Kabir, open **Funding activity → Your turn**. Compare the terms and demo account, then confirm. Either party can withdraw before a transfer is submitted.
3. As Sadia, reopen the case in **Funding activity**. Try the two examples below in separate cases. The same connection may have one active case at a time.

### Example A — Test checkout

Use ৳5,00,000. Select **Open sandbox checkout**. The browser should open sandbox.sslcommerz.com. Use the [provider's test payment details](https://sandbox.sslcommerz.com/docs#payment-process-environment). RiseUp sends fictional billing details. It never asks for card credentials or OTPs.

Only a provider lookup can validate a test payment. If the browser closes, open the case and choose **Check payment status**. A pending order cannot be paid again. A failed or cancelled test can retry with a fresh order or switch to a bank example. If the provider cannot resolve the order, report a problem for Finance to close. A validated test receipt adds zero to all balances and investment totals.

Each order has a separate entry in **Checkout history**. The investor can check earlier unsuccessful attempts again. A late success for a superseded order pauses further payment actions for Finance review. Finance records a reason for resolving the discrepancy. This preserves any newer case activity and cannot increase investment or wallet balances. The FundingPaymentHistory migration reconstructs earlier orders from the original checkout request events.

### Example B — Bank evidence

Use ৳12,00,000. The gateway is unavailable above the cap. Select **View bank instructions**. Never transfer real money.

1. As Sadia, enter a unique fictional reference such as RT-2026-0031 and a value date. Use the built-in sample entry or attach a redacted fictional PDF up to 5 MB.
2. As Farhan, use your separate sample credit advice. RiseUp hides the sender reference until you enter your own. Check the credit independently and submit the matching entry or a separate credit advice. To rehearse a discrepancy, report a problem or enter a partial amount.
3. As Kamal, open **Funding review → Review → Assign to me**. Inspect both entries. Ask for a correction if necessary. A hold requires a correction and fresh review or closure without confirmation. Only the uploader and the assigned Finance reviewer can download each original. File access is audited.
4. Mark the entries matched. As Sadia, approve the proposed cumulative total. As Farhan, confirm the same total. Repeat with a different bank reference to demonstrate accumulation. The previous total includes only confirmed bank examples for this connection.
5. Each party can choose listing and amount disclosure separately. Both accounts must save their choices for each confirmed transfer. Old preview choices remain private. The investor history shows each listed transfer and only its individually approved amount. The demo profiles group shared transfers by connection and display the combined amount only if both parties disclosed every listed transfer. The private funding dashboard includes all confirmed transfers. Disabling the sandbox removes simulated profile entries.

## Agreements

The investor may attach one fictional agreement PDF up to 5 MB. Both participants and the assigned reviewer can download it. Bank evidence stays restricted to the uploader and assigned reviewer. Every installment links to the same protected agreement PDF. A blank payment date means the agreement is open-ended. Each case still has workflow deadlines. A specified payment date uses Dhaka time. It limits new submissions while allowing later review and corrections. To revise unused terms, withdraw them and create a replacement. Each version retains its own case reference, history and private file.

For installments, enter the amount of the first transfer and a larger agreement total. After confirmation open the same case and select **Propose another installment**. Each subsequent transfer has its own evidence, confirmation and disclosure preferences. Unused cancelled proposals and test receipts release their allocation. A refunded or reversed transfer still uses its original allocation. Use a separate agreement for replacements or new rounds.

## Deadlines and disputes

The demo uses elapsed time from the most recent case action. Unused terms expire after seven days. A pending checkout escalates after 24 hours. Missing credit evidence and Finance reviews escalate after three calendar days. Corrections and final confirmations escalate after seven days. A hold never implies receipt or refund. Finance can release a case with a reason. Overdue assigned holds and disputes return to the queue for another reviewer. Closing an unconfirmed case releases its matched bank reference and preserves its evidence history.

Finance resolves each flagged gateway order separately with a reason. A flagged checkout blocks new proposals, installments and payments for that investor–startup connection, even after withdrawal or when a late result arrives after replacement terms were accepted. Other connections remain independent. After the final flag is resolved, Finance loses access to the case and its private files unless an ongoing bank review still requires the assignment. An assigned gateway review returns to the queue after three days even on a closed or completed case. Resolving one order does not restart that deadline.

Either participant may dispute a completed bank example. It leaves the profile and confirmed total immediately. Assigned Finance can uphold it, record a partial or full simulated refund, or record a reversal. A partial refund requires current eligibility and a reason. It restores only the remaining balance to confirmed funding. Either participant can dispute that balance again. A later full refund or reversal removes the remainder once. The original agreement allocation stays unchanged. Participants can appeal a refund or reversal once. Reinstated transfers need new sharing consent. A changed prior balance requires fresh approval of the next total.

## Funding dashboards

Open Funding activity from the sidebar or dashboard. Founders and investors get five tabs: **Overview** (next step, totals, trend), **Cases**, **Investors** or **Startups**, **Agreements** and **Activity**. Finance gets **Review queue** and **My decisions**. Every tab has its own address, such as `/funding?view=agreements`, and older links such as `/funding#agreements` still open the right tab. Selecting a case opens a summary panel with a link to the full case.

The totals cover all accessible cases. Agreed unpaid amounts are accepted transfers awaiting a payment method or evidence. Pending includes submitted bank evidence, corrections and approvals. Proposed terms, holds, disputes and gateway tests do not reduce the remaining goal. The projection assumes accepted unpaid and pending bank transfers both succeed. Net raised or invested sums each currently confirmed transfer once. A reversal or refund leaves that sum immediately. Shared startup progress sums only jointly disclosed net amounts, even when other installments are private, and is visible only when the viewer can see the funding goal.

Open **Export → Statement (print or PDF)** for your accessible cases, or select **View or print acknowledgment** in a completed case. Use **Print or save PDF** to keep a dated copy. Both pages omit bank references and file contents. Review the live case before relying on a past status. RiseUp sends in-app notifications for workflow decisions.

### Managing everything from Funding

Use the **Startups** or **Investors** tab to propose terms, check a waiting case or respond to an external investment update. Only participants can open external records. Leave the agreement number blank for an automatically generated reference. The agreement ID keeps different agreements separate even when labels match.

| Step | Who acts | Result | If something changes |
| --- | --- | --- | --- |
| Offer | Connected investor | Founder receives review request | One active case per connection. Disputes and unresolved gateway results block new offers. |
| Accept | Founder | Approve or decline, with an optional shared explanation | Both parties can cancel unused terms. Agreements can have a payment date or remain open-ended. |
| Transfer | Investor | Select a route, submit sample bank evidence or check a hosted test | An earlier payment deadline overrides the regular workflow date for new payments. The test route ends with a separate receipt. |
| Receive | Founder | Enter independent evidence | A reference-only mismatch permits two retries. Ask the investor to recheck or escalate. A third mismatch, duplicate, different amount or value date goes to Finance. |
| Verify and confirm | Assigned Finance, investor, founder | Review proof, then obtain two approvals on the same cumulative total | Only the assigned reviewer sees both original entries during comparison. A changed prior balance requires fresh approval. |

No step debits wallet credits or transfers money. Action notifications go to the other participants and the assigned reviewer. An overdue case can change state when the next action runs. Check the resulting case message before retrying.

- Open the **Agreements** tab to see allocations and resume under existing terms. **Private documents** links to your uploads and shared agreements through the existing audited access check.
- Review proposals, net balances, outstanding approvals, statuses, deadlines, receipt links and approval visibility from the **Cases** tab. Search or combine filters. The summary always covers all accessible cases.
- The chart groups signed changes by the decision date in Dhaka. Opening a dispute removes that transfer. Reinstatement adds its remaining balance on the resolution date. Select monthly, quarterly or yearly periods.
- **Statement (print or PDF)** and **Excel** in the Export menu cover private simulations. A pending external revision appears separately on the Overview and in the Startups or Investors tab. Finance sees a restricted queue and a log of its own decisions without continued access to finished evidence.

### Optional classroom history

Use a separate Development demo database. Stop the app and run this in Visual Studio Package Manager Console with your configured SQL Server connection.

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
Update-Database -Project RiseUp.DataAccess -StartupProject RiseUp.Web.UI -Context RiseUpDbContext -Args '--seed-demo --funding-examples'
```

This runs the existing full demo installer plus up to 60 private examples on eligible fixture connections without prior funding cases. The installer rejects non-demo databases. For a disposable SQLite demo set `Seed__IncludeFundingExamples=true` at startup. The seed records a one-time marker and leaves public consents off. Skip this command to keep the current database unchanged. These dashboard changes require no new migration.

## Engineering notes

- The feature is enabled only in Development. Set `Funding:Enabled` to false to hide it. `Funding:GatewayCapBdt` defaults to 500000. The effective ceiling cannot exceed that number. A configured lower limit wins. The gateway minimum is ৳10. Actual provider and bank restrictions still apply.
- Use the Development default `Payments:Gateway=SSLCOMMERZSandbox` for hosted checkout. Other gateway modes cannot initiate funding unless they explicitly report hosted test mode. Funding uses the existing test adapter with independent RF- orders, synthetic billing details, /funding/return and /funding/sslcommerz/ipn. Localhost uses browser return and manual server lookup because the provider cannot deliver an IPN to loopback.
- FundingCases holds agreed terms, participant IDs, paisa amounts, decisions, concurrency version and reviewer assignment. FundingEvents records transitions and replacement evidence. FundingDocuments contains protected PDF bytes. Keep the ASP.NET Core Data Protection keys available for the lifetime of the demo. Use disposable demo stores and remove them after rehearsal. The development scanner is a signature check. Do not upload personal documents.
- SQL Server uses the FundingSandbox, FundingPaymentHistory, FundingAgreements and FundingRecovery migrations. Run `Update-Database -Project RiseUp.DataAccess -StartupProject RiseUp.Web.UI -Context RiseUpDbContext` against your configured demo database before opening funding. SQLite demo startup adds missing tables and indexes without resetting the database. A filtered unique index, unique request key, bank reference and order constraints, and optimistic updates protect against replay. The admin review records evidence matching only. It cannot establish settlement or issue equity.
- This implements a simulated workflow within UR-22, SR-29, FR-133 and NFR-30. Production investment collection would require separate scope, legal and bank approvals, provider onboarding, verified settlement destinations, retention controls, independent reconciliation and reversal procedures.
