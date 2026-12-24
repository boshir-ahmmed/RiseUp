---
name: riseup-business-logic
description: Define, check or change RiseUp rules for verification, pitch and invitation eligibility, request deadlines, welcome credits, cooldowns, promotions and meeting decisions.
---

# Business rules

Read the relevant rows in `REQUIREMENTS_TRACEABILITY.md`, the feature specifications and `src/RiseUp.Framework/Constants/BusinessRules.cs`. Make a decision table with actor, current state, action, next state, charge or quota delta, notification and denial reason.

- For a pitch follow `ConnectionRequestFacade.SendPitchAsync` through draft, eligibility, moderation, fresh eligibility check, transaction and ledger. A replay must never debit twice. Verify that a failed safety check preserves the draft. Keep pitch authorship with the founder.
- For invitations verify the ten-per-Dhaka-day quota, pledge and recipient eligibility. Exercise both directions of the single pending pair rule. Turning off pitch intake affects incoming pitches separately from invitations.
- For expiry test immediately before, exactly at and immediately after the original 14-day deadline. Use the test clock in `tests/RiseUp.Facade.Tests/TestHost.cs`. Compare requests, pitch room and sent history with the worker delayed. Test early decline and later resend.
- For verification compare first approval with re-verification. Validate the one-time 20-credit grant against wallet and ledger. Separate an ordinary lapse from a suspension.

Check the actual implementation against the table and preserve intentional exceptions. Add regressions next to `BusinessRuleTests` or the relevant feature tests. Report discrepancies with the requirement ID and observed state change.
