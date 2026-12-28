using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Common;
using RiseUp.Entities.Governance;
using RiseUp.Entities.Identity;
using RiseUp.Entities.Investors;
using RiseUp.Entities.Startups;
using RiseUp.Entities.Verification;
using RiseUp.Framework.Time;

namespace RiseUp.DataAccess.Seed;

public sealed partial class DemoDataSeeder
{
    private const string TrustEdition = "seed:trust:v1";
    private sealed record DemoCompany(int Number, Startup Startup, UserAccount Founder);

    // Older demo databases got false/null defaults when the profile trust columns were added.
    // Only restore the original fictional fixtures. Never infer consent from verification alone.
    private async Task UpgradeDemoPitchIntakeAsync(CancellationToken ct)
    {
        const string formerlyPaused = "NUSRAT@MEGHNACAP.EXAMPLE";
        var fixtures = new Dictionary<string, (string Name, string Firm)>
        {
            ["SADIA@PADMAVC.EXAMPLE"] = ("Sadia Haque", "Padma Ventures (demo)"),
            ["IMRAN@ANGEL.EXAMPLE"] = ("Imran Chowdhury", "Independent angel"),
            [formerlyPaused] = ("Nusrat Jahan", "Meghna Capital (demo)"),
            ["ARIF@BENGALANGELS.EXAMPLE"] = ("Arif Hossain", "Bengal Angels Network (demo)"),
            ["TANVIR@DELTAGP.EXAMPLE"] = ("Tanvir Alam", "Delta Growth Partners (demo)")
        };
        for (var n = 0; n < InvestorCount; n++)
            fixtures.Add(DemoEmail("investor", n).ToUpperInvariant(),
                (PersonName(FounderCount + n), $"{Brands[n % Brands.Length]} Capital"));

        var now = clock.UtcNow;
        var candidates = await (from i in db.InvestorProfiles
            join u in db.UserAccounts on i.AccountId equals u.Id
            where u.PrimaryRole == PrimaryRole.Investor && !u.IsSuspended && u.DeletedAtUtc == null
               && i.UpdatedAtUtc == null && !i.IsDeleted && !i.IsSuspended
               && i.VerificationStatus == VerificationStatus.Verified && i.VerifiedUntilUtc > now
               && ((!i.AffiliationVerified && i.NoFeePledgeAcceptedAtUtc == null) ||
                   (!i.ReceivePitches && u.NormalizedEmail == formerlyPaused))
               && !db.Set<ProfileEvidence>().Any(e => e.InvestorId == i.Id)
            select new { Investor = i, u.NormalizedEmail, u.FullName }).ToListAsync(ct);

        foreach (var row in candidates)
        {
            var i = row.Investor;
            if (!fixtures.TryGetValue(row.NormalizedEmail, out var fixture) || row.FullName != fixture.Name ||
                i.DisplayName != fixture.Name || i.Affiliation != fixture.Firm) continue;
            if (!i.AffiliationVerified && i.NoFeePledgeAcceptedAtUtc == null)
            {
                i.AffiliationVerified = true;
                i.NoFeePledgeAcceptedAtUtc = now;
            }
            if (row.NormalizedEmail == formerlyPaused && i.CanAcceptPitches) i.ReceivePitches = true;
        }
        if (candidates.Count > 0) await db.SaveChangesAsync(ct);
    }

    private async Task SeedTrustExamplesAsync(CancellationToken ct)
    {
        // Separate edition for upgrading an already populated demo. Never reset a completed edition.
        if (await db.AdminAudit.AnyAsync(a => a.CorrelationId == TrustEdition, ct)) return;
        db.ChangeTracker.Clear();
        var now = clock.UtcNow;
        var featured = new[] { "Nodi Freight", "Taka Ledger", "Shasthyo Link", "Pathshala Byte",
            "Sobuj Grid", "Haat Bazar Direct", "Jute Loop" };
        var names = Enumerable.Range(0, FounderCount).Select(n => $"{Brands[n / Ventures.Length]} {Ventures[n % Ventures.Length].Product}")
            .Concat(featured).ToArray();
        var emails = Enumerable.Range(0, FounderCount).Select(n => DemoEmail("founder", n))
            .Concat(Portraits.Take(featured.Length).Select(p => p.Email)).ToArray();
        var backers = Enumerable.Range(0, InvestorCount).Select(n => DemoEmail("investor", n))
            .Concat(Portraits.Skip(8).Take(5).Select(p => p.Email)).ToArray();
        var allowed = emails.Concat(backers).Append("verify@riseup.example").Select(e => e.ToUpperInvariant()).ToArray();
        var users = await db.UserAccounts.AsNoTracking().Where(u => allowed.Contains(u.NormalizedEmail) &&
            !u.IsSuspended && u.DeletedAtUtc == null).ToDictionaryAsync(u => u.NormalizedEmail, ct);
        var ids = users.Values.Select(u => u.Id).ToArray();
        var startups = await db.Startups.Where(s => ids.Contains(s.OwnerAccountId) && s.PublicationStatus == PublicationStatus.Published)
            .ToDictionaryAsync(s => s.OwnerAccountId, ct);
        var investors = await db.InvestorProfiles.AsNoTracking().Where(i => ids.Contains(i.AccountId)).ToDictionaryAsync(i => i.AccountId, ct);
        var companies = new List<DemoCompany>();
        for (var n = 0; n < emails.Length; n++)
        {
            if (users.TryGetValue(emails[n].ToUpperInvariant(), out var founder) && founder.PrimaryRole == PrimaryRole.Founder &&
                startups.TryGetValue(founder.Id, out var s) && s.Name == names[n] && s.IsActiveVerifiedAt(now))
                companies.Add(new(n, s, founder));
        }

        // Do not change a user-edited checklist or invent approvals for accounts outside the fixtures.
        if (users.TryGetValue("VERIFY@RISEUP.EXAMPLE", out var reviewer) && reviewer.AdminRole == AdminRole.VerificationAdmin)
            await SeedBusinessChecksAsync(companies, reviewer.Id, now, ct);

        var investorIdsWithEvidence = await db.Set<ProfileEvidence>().Where(e => e.InvestorId != null)
            .Select(e => e.InvestorId!.Value).ToHashSetAsync(ct);
        var partners = new Dictionary<int, InvestorProfile>();
        for (var n = 0; n < backers.Length; n++)
        {
            if (users.TryGetValue(backers[n].ToUpperInvariant(), out var user) && user.PrimaryRole == PrimaryRole.Investor &&
                investors.TryGetValue(user.Id, out var investor) && investor.IsActiveVerifiedAt(now) &&
                investor.AffiliationVerified && investor.NoFeePledgeAcceptedAtUtc.HasValue && !investorIdsWithEvidence.Contains(investor.Id))
                partners.Add(n, investor);
        }
        db.ChangeTracker.Clear();
        await SeedRelationshipsAsync(companies, partners, now, ct);
        db.AdminAudit.Add(new AdminActionAudit { ActorRole = "Development seeder", Action = "Installed fictional verification and investment examples",
            Target = networkEdition, Reason = "Business checks, investor connections, private discussions and publication decisions.", CorrelationId = TrustEdition });
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
    }

    private async Task SeedBusinessChecksAsync(List<DemoCompany> companies, int reviewerId, DateTime now, CancellationToken ct)
    {
        var existing = await db.Set<ProfileEvidence>().Where(e => e.StartupId != null).Select(e => e.StartupId!.Value).ToHashSetAsync(ct);
        var prepared = new List<(Startup Company, List<ProfileEvidence> Rows)>();
        foreach (var (n, s, _) in companies)
        {
            if (existing.Contains(s.Id) || s.BusinessChecklistConfirmedAtUtc != null || s.LegalStructure != LegalStructure.Unregistered) continue;
            // Keep examples of self-declaration, no registration, partial review and an expired licence.
            var scenario = n % 20;
            s.LegalStructure = scenario switch
            {
                19 => LegalStructure.Unregistered,
                1 or 4 or 9 or 11 => LegalStructure.SoleProprietorship,
                3 or 6 or 16 => LegalStructure.Partnership,
                8 or 14 => LegalStructure.OnePersonCompany,
                _ => LegalStructure.PrivateLimited
            };
            if (s.LegalStructure == LegalStructure.Unregistered) continue;
            var types = BusinessChecklist.Required(s.LegalStructure).ToList();
            if (scenario is 0 or 5 or 10) types.Add(BusinessDocumentType.VatRegistration);
            var rows = new List<ProfileEvidence>();
            foreach (var type in types)
            {
                var check = new ProfileEvidence
                {
                    AccountId = s.OwnerAccountId, StartupId = s.Id, DocumentType = type, Label = BusinessChecklist.Label(type),
                    LegalStructure = s.LegalStructure, Required = true, AwaitingReview = false, CreatedAtUtc = now.AddDays(-29)
                };
                rows.Add(check);
                if (scenario == 18 || scenario == 17 && type == BusinessDocumentType.Incorporation ||
                    scenario is 2 or 7 or 12 && type == types.Last()) continue;
                var reviewed = now.AddDays(-24 + rows.Count);
                var pdf = MinimalPdf("Fictional business check", [s.Name, check.Label, "Practicum sample only. No official record or legal effect."]);
                check.FileName = $"Demo-{type}.pdf";
                check.StorageKey = check.ApprovedStorageKey = await SavePrivateAsync(new MemoryStream(pdf), check.FileName, ct);
                check.Decision = BusinessDecision.Approved;
                check.Approved = true;
                check.ReviewedAtUtc = check.ApprovedAtUtc = reviewed;
                check.SubmittedAtUtc = reviewed.AddDays(-1);
                check.ReviewerAccountId = check.OpenedByAccountId = reviewerId;
                check.RegistrySource = "Fictional practicum document";
                check.ReviewNote = "Demo review completed against the sample document.";
                check.ApprovedLegalName = BusinessChecklist.LegalName(s.Name);
                if (type == BusinessDocumentType.TradeLicence)
                {
                    var days = scenario switch { 9 => -16, 11 => -3, _ => 90 + n % 160 };
                    check.ExpiresAtUtc = DhakaTime.FromDhaka(DhakaTime.ToDhakaDate(now).AddDays(days).ToDateTime(TimeOnly.MinValue));
                }
            }
            db.Set<ProfileEvidence>().AddRange(rows);
            if (scenario != 18) prepared.Add((s, rows));
        }
        // The shared fingerprint includes the generated evidence IDs.
        await db.SaveChangesAsync(ct);
        foreach (var (s, rows) in prepared)
        {
            s.BusinessChecklistFingerprint = BusinessChecklist.Fingerprint(s, rows);
            s.BusinessChecklistConfirmedByAccountId = reviewerId;
            s.BusinessChecklistConfirmedAtUtc = now.AddDays(-28);
        }
        await db.SaveChangesAsync(ct);
    }
}
