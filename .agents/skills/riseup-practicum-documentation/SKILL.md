---
name: riseup-practicum-documentation
description: Prepare evidence-based RiseUp university practicum material, including ERDs, use cases, architecture and sequence diagrams, test traceability, demonstration steps and viva questions.
---

# Practicum documentation

Identify the audience, requested deliverable and Git revision. Start with `README.md`, `ARCHITECTURE.md`, `DATABASE_SETUP.md` and `REQUIREMENTS_TRACEABILITY.md`. Check claims against the current code and executable tests. Mark older QA figures with their scope.

- For an ERD inspect `RiseUpDbContext.cs`, EF configurations, migrations, keys and nullability. Group the model by responsibility. In Mermaid `erDiagram`, label optionality and identify relationships enforced only by application rules. A filtered unique index for pending requests still permits many historical rows.
- For a use case document actor, preconditions, trigger, happy path, alternate outcomes, resulting data and linked requirement IDs.
- For sequence diagrams trace a real HTTP route through the controller, facade, repository and commit. Draw moderation, retry and rollback as alternate paths. Distinguish asynchronous work from immediate results.
- For a viva include one design trade-off, a failure demonstration, a record or assertion proving the outcome and a likely examiner question for each major workflow.

Deliver reproducible desktop demo steps, fixture reset guidance and a small traceability table with source paths. Use fictional identities and redact credentials. Label demo payments, external meetings and provider limitations accurately. Do not claim real deployment, unexecuted tests or interviews.
