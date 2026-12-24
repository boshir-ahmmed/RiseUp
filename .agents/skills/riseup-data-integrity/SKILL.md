---
name: riseup-data-integrity
description: Verify RiseUp transactions, unique constraints, duplicate submissions, concurrency, rollback, idempotency and financial consistency across wallets, requests, conversations and notifications.
---

# Data integrity checks

Define a measurable invariant for each operation. Map each to both the business rule and the EF configuration or transaction that enforces it. Use independent scopes and a disposable database. Read back committed state in a fresh scope.

| Operation | Evidence to collect |
|---|---|
| Pitch delivery | Wallet bucket delta, ledger key and amount, pending request count, draft disposition |
| Invitation | Count for the correct Dhaka date and one pending request across both directions |
| Acceptance | One connection, one conversation, correct current memberships and notices |
| Payment confirmation | Provider event and order state, one credit entry for the actual approved order |
| Verification | First welcome grant, balance after re-verification and current evidence state |

Trace `src/RiseUp.DataAccess/Implementation/UnitOfWork.cs`, relevant EF configurations and `src/RiseUp.Facade/Common/ActivityRecorder.cs`. Verify failure before commit leaves no partial state. Separate a retried key from competing fresh keys. Exercise stale reads and rollback, then verify a legitimate retry can succeed. Distinguish persistent outbox entries from delivery by an external provider.

Use `SqlServerCommerceTests` for provider evidence and `CrossRoleJourneyTests` for duplicate form submissions. Report skipped SQL tests explicitly. Never adjust real balances or send a real payment to demonstrate a test.
