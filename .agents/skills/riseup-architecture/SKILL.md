---
name: riseup-architecture
description: Review RiseUp project dependencies and architectural boundaries, plan refactoring, locate misplaced logic and verify separation of MVC, facade, persistence, AI and domain responsibilities.
---

# Architecture review

Compare `ARCHITECTURE.md` with the current project references in `RiseUp.slnx` and `src/*/*.csproj`. Use `tests/RiseUp.Architecture.Tests/LayeringTests.cs` as executable evidence. Account for interfaces whose namespace and physical project differ.

1. Follow a representative route from MVC to the facade interface, implementation, repository contract, persistence implementation and returned DTO. Record both the runtime call path and compile-time dependencies.
2. Check Framework independence, Entities dependencies, MVC model binding and infrastructure access, the AI adapter boundary and repository commit ownership. Locate service registrations and lifetimes. Inspect scheduled jobs for correctly scoped work.
3. For a violation identify the smallest change that restores the boundary. Keep transaction control at the use case. Prefer the existing port when it fits. Preserve public routes, validation and authorization.
4. Run `dotnet test tests/RiseUp.Architecture.Tests -c Release` and the affected feature tests. For an enduring invariant add a focused architecture test when feasible.

Provide a before and after dependency sketch, the concrete source paths, test results and any unresolved trade-off. Keep the existing design and mobile scope unchanged for engineering-only tasks.
