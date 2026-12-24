---
name: riseup-role-permissions
description: Check RiseUp permissions across guests, founders, investors, assigned team members and separate administrator roles. Use for access changes, document sharing, suspension, verification or ownership transitions.
---

# Permission matrix

Build a matrix of actor, resource owner, relationship, account state, operation, expected result and observed result. Use seeded fixtures or isolated test accounts. Read `src/RiseUp.Facade/Common/Actor.cs`, `ConversationAccess.cs`, the controller policy and the facade's current resource lookup.

- Compare the owner with a different founder, the receiving investor with an unrelated investor, and an assigned teammate with a removed teammate. Verify that a conversation membership cannot substitute for a confidential document grant.
- Check a team member before and after reassignment or deactivation. Separate ordinary expiry, administrative suspension, blocking and deletion. Check open sessions after a permission change.
- Compare verification administrator, moderator, finance and super administrator using `Areas/Admin`. Confirm report-scoped inspection and audit entries. Check both visible navigation and the server's decision.
- Verify expected denials leave records, downloads, notifications and balances unchanged. Include the equivalent allowed operation to detect a broken fixture.

Run the relevant cases in `PermissionTests`, `AccountLifecycleTests` and `CrossRoleJourneyTests`. Record the policy, runtime decision, HTTP result and protected effect. Keep examples free of private evidence.
