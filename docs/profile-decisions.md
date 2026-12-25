# Profile and trust decisions

Implemented from the profile discussion on 9 December 2026. This file records the agreed behavior and where to continue later.

## Startup profiles

- Publication has Draft, Published and Hidden states, separate from verification.
- Publishing requires a name, tagline, description, industry, product stage, city and country. An unregistered business can publish.
- Founder legal names remain private. Public names are optional, with “Founder” as the fallback.
- A raising badge appears only when the founder selects Currently raising.
- Founders can publish dated traction figures from Settings. These are labelled founder-reported, require no admin approval, and do not enter verification or matching scores.
- Existing profile photos, covers, professional history, links, publications and product demos remain available.

## Identity and business evidence

- Founders and investors use the same manual government ID plus selfie review. Business registration is not a prerequisite for identity approval or pitching.
- Public team listings require the member's own approval in their profile. Co-founder listings also require manual identity approval. Founder edits to a member clear listing approval, and a name change clears identity approval.
- Advisor and mentor team roles are unavailable.
- Business documents have a separate required checklist, selected by RiseUp for each startup's legal structure at `/profile-evidence`.
- The public percentage is approved required documents divided by all required documents, displayed to two decimal places with the underlying counts. Optional documents do not count. 100% means all current requirements are approved.
- Unregistered businesses show “Not registered.” Registered businesses without a checklist show “Checklist awaiting review.”
- Expiry is the end of the entered date in Asia/Dhaka. Structured business approvals stop counting at expiry. Legacy file/link approvals count for 14 more days with a renewal warning. Pending or rejected replacements never extend the previous cutoff. See the [business verification walkthrough](business-verification.md) for the desktop workflow, access and storage details.
- A versioned RiseUp baseline prepares typed requirements for each registered structure. A reviewer must assess jurisdiction, tax/VAT, representation and sector applicability, add any additional requirements, and confirm the complete scope before a percentage appears. This is a platform evidence policy, not a statutory-compliance guarantee.
- Business approvals are tied to the current legal entity. Legal name, country, structure and owner changes require fresh business review; founder identity is separate. Requirement changes require fresh scope confirmation. See [the legal verification audit review](legal-verification-audit-review.md) for the baseline, limitations and upgrade instructions.
- Investor organization and role claims remain private until manual review of submitted files or official references. The approved organization-and-role label is public. General editable headlines are not used to bypass that review.

## Investor preferences and investment records

- Accepting pitches requires identity and affiliation approval, investor type, industries, stages, and the no-fee pledge. Any industry and Any stage are valid choices.
- The pledge is also required before sending invitations.
- Ticket ranges are optional and visible to identity-verified founders before pitching, regardless of business registration.
- Public response statistics and ratings are not shown.
- Investment confirmation is separate from publication. Both parties approve the public listing. Investment amounts require another explicit approval from each party.
- Every corrected investment revision requires fresh publication approval. Old claims without company publication approval remain private.
- These approval controls are in the investment record reached from an accepted connection.

## Documents and contact sharing

- Financial and legal library documents are PDF-only and require explicit investor access grants plus acceptance of the current startup-specific NDA version.
- Both previews and downloads are watermarked with viewer identity, investor account reference and access time. Originals are preserved. Access is checked on every request and revoked grants stop future access.
- Existing supporting PDFs can be classified as financial or legal from the library. Other library categories do not require an NDA.
- The agreement text and version live in `src/RiseUp.Facade/DTOs/NdaAgreement.cs`. Its initial confidentiality wording should be reviewed before production publication.
- Accepted connections automatically share email. Phone sharing can be disabled from the profile page.

## Upgrade and continuation notes

- SQL Server migration: `20261209044429_ProfileTrustAndPublication`.
- SQLite demo upgrades are idempotent and preserve previously visible profiles. They do not fabricate team consent, affiliation approval, no-fee pledges or investment publication approval for existing real accounts.
- Existing users may need to complete new profile fields, submit affiliation evidence, approve team listings, accept the pledge, or classify older documents.
- The core demo and automated tests use fictional data. No production database or deployment is changed by this implementation.
- Further visual enrichment, additional optional profile content, and any remaining product choices can be discussed in the next pass.

## Validation completed

- Release build succeeded.
- 165 automated tests passed with SQL Server enabled and no skipped tests. The SQL Server fixture explicitly completes investor preferences, accepts the no-fee pledge, and obtains both parties' publication and amount approvals.
- 87 browser checks passed across public pages, workspaces, administration, authentication and mobile layouts.
- Additional browser flows passed for publication, dated traction, business percentages, affiliation approval, NDA acceptance, preview/download watermarking and access revocation.
- Extracted PDF text confirms the investor name, account reference and timestamp appear in both preview and downloaded copies.
- Repeated SQLite upgrades preserved existing record counts and valid foreign keys without inventing consents.
- EF reports no pending model changes. SQL Server migrations passed on a fresh database and through the integration test's populated-database downgrade/upgrade sequence. The upgrade preserves existing data without inventing pledge consent.

## Founder-controlled team visibility

- Each team account has a founder-controlled “Show on startup page” setting, available on the startup page and in Team accounts. New and existing accounts default to selected; this does not grant member consent.
- The founder sees all non-deleted team members on their own startup page, including private previews and reasons for pending/hidden listings. Visitors receive only active, selected, member-approved listings; co-founders also require current identity verification.
- Hidden listings also have private individual profile pages. Members and their startup’s owner retain preview access.
- Changing visibility alone preserves member approval. Changing name, designation, co-founder status or the founder-provided LinkedIn link requires fresh approval.
- SQL Server migration: `20261209180609_FounderTeamVisibility`. SQLite’s repeatable local upgrade adds the same setting without resetting later choices.

## Legal verification audit update

- SQL Server migration: `20261210102734_BusinessChecklistReview`; SQLite upgrades automatically. Existing business evidence is retained but needs a one-time review under the new legal-name and scope checks before counting.
- Validation for this update: 237 passing automated tests with live SQL Server, focused browser workflows and mobile layouts, repeatable SQL Server/SQLite upgrades, and no pending EF model changes. See the linked audit review for deferred proposals.
