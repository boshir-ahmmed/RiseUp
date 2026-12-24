---
name: riseup-backend
description: Implement or repair RiseUp ASP.NET Core MVC actions, DTOs, validation, facade decisions, notifications and repository operations without changing the approved interface unnecessarily.
---

# Backend changes

Trace one real action from the Razor form and its request fields to `src/RiseUp.Web.UI/Controllers` or `Areas/Admin/Controllers`. Check the HTTP method, antiforgery handling, policy and actor source. Validate malformed, missing and oversized values before conversion or persistence.

- Put use-case decisions in `src/RiseUp.Facade/Implementation`. Maintain the corresponding interface, DTOs and validators. Preserve rejected input and provide an actionable error.
- Use the repository interfaces in `src/RiseUp.DataAccess/Interface`. Keep EF queries in DataAccess implementations. Follow the existing dependency registration in each layer's `DependencyInjection.cs`.
- Recheck ownership and applicable state before a write, especially after asynchronous moderation. Keep related writes together via the unit of work. Queue alerts through `ActivityRecorder` when the use case requires them.
- Check cancellation, conflict translation and duplicate submissions. Inspect the database after failure. Never log uploaded evidence, credentials or private messages.

Run a focused facade test and a matching MVC test using real form fields, followed by architecture checks. Report the contract, changed state, error behavior and evidence.
