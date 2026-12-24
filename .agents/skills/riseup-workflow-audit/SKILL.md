---
name: riseup-workflow-audit
description: Trace complete RiseUp user journeys across accounts, screens and persistent state. Use for broken transitions, unreachable actions, misleading success messages and desktop demonstration rehearsals.
---

# Cross-role workflow audit

Start with the relevant scenario in `tests/RiseUp.Web.SmokeTests/CrossRoleJourneyTests.cs` or `AccountLifecycleWebTests.cs`. Use a fresh seeded database and separate clients or browser contexts for each participant.

1. Trace registration, email confirmation, profile creation, evidence submission, reviewer decision, correction and re-review. Check the action visible to the applicant after every result.
2. For the fundraising journey start with eligible unconnected parties. Follow the founder from Pitch Studio through review and send. Switch to the investor for information requests and acceptance. Return to the founder to check answers, delivery history, credit balance and a shared conversation.
3. Continue with a message, meeting proposal, other-side confirmation and calendar export. Test an assigned team member's visibility and subsequent removal. Test confidential document grants independently.
4. For any affected step retry, cancel, refresh, sign out and resume. Compare the rendered next action to persisted state, notifications and the other participant's view. Include blocked and expired cases.

Focus on the requested path and desktop viewport. Use fictional recipients and isolated data. Record actor, starting conditions, route, action, expected and observed result, and a repeatable reproduction for every failure. Never represent an external call or money transfer as performed by the demo.
