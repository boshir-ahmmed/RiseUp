using Microsoft.EntityFrameworkCore;
using RiseUp.DataAccess;
using RiseUp.Entities.Common;
using RiseUp.Entities.Verification;

internal static class FundingFixture
{
    internal static async Task<int> VerifyAsync(RiseUpDbContext db)
    {
        var startup = await db.Startups.SingleAsync(s => s.Id == 1);
        startup.LegalStructure = LegalStructure.Partnership;
        var rows = BusinessChecklist.Required(startup.LegalStructure).Select(type => new ProfileEvidence
        {
            StartupId = startup.Id, AccountId = startup.OwnerAccountId, LegalStructure = startup.LegalStructure,
            DocumentType = type, Label = BusinessChecklist.Label(type), Required = true,
            Approved = true, AwaitingReview = false, ApprovedAtUtc = DateTime.UtcNow,
            ApprovedLegalName = BusinessChecklist.LegalName(startup.Name)
        }).ToList();
        db.AddRange(rows);
        await db.SaveChangesAsync();
        startup.BusinessChecklistFingerprint = BusinessChecklist.Fingerprint(startup, rows);
        startup.BusinessChecklistConfirmedAtUtc = DateTime.UtcNow;
        return await db.SaveChangesAsync();
    }
}
