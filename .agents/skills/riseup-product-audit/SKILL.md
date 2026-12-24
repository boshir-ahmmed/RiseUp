---
name: riseup-product-audit
description: Audit RiseUp feature completeness against requirement IDs and current UI, service, persistence and test evidence. Use for gap reports, missing features and practicum scope reviews.
---

# Product audit

1. From the repository root, run `python3 .agents/skills/riseup-product-audit/register.py`. Use `--open` for the recorded gaps or pass IDs such as `FR-097 FR-099`. For a full review work through each family, including previously tested rows. The historical baseline contains 253 IDs.
2. Read the relevant specification in `docs/` and inspect the running Razor path in `src/RiseUp.Web.UI`. Separate prototype-only screens from MVC behavior. If a requirement is truncated or differs from a later decision, quote the two sources and flag the ambiguity.
3. For each ID, locate the role's visible entry point, controller and policy, facade decision, repository effect and test. Search by behavior as well as ID. Verify both the positive and the denied path before assigning tested status.
4. Capture which version, database provider and demo accounts you used. Separate sandbox services from actual external delivery. Do not promote a requirement based solely on a screen, test name or old QA report.

Return a table of ID, actor, expected behavior, observed result, source paths, executed test and gap. Prioritize loss of data, unauthorized access and incorrect charges before cosmetic issues. Keep uncertain cases explicit and preserve the register's original numbering.
