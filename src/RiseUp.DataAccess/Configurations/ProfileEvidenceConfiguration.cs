using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RiseUp.Entities.Verification;
using RiseUp.Entities.Identity;
using RiseUp.Entities.Startups;
using RiseUp.Entities.Investors;
namespace RiseUp.DataAccess.Configurations;

public sealed class ProfileEvidenceConfiguration : IEntityTypeConfiguration<ProfileEvidence>
{
    public void Configure(EntityTypeBuilder<ProfileEvidence> b)
    {
        b.ToTable("ProfileEvidence");
        b.Property(e => e.ApprovedLegalName).HasMaxLength(100);
        b.Property(e => e.RegistrySource).HasMaxLength(500);
        b.HasIndex(e => e.StartupId);
        b.HasIndex(e => new { e.StartupId, e.LegalStructure, e.DocumentType }).IsUnique().HasFilter("[StartupId] IS NOT NULL AND [DocumentType] <> 0");
        b.Property(e => e.Label).HasMaxLength(150);
        b.Property(e => e.ReferenceUrl).HasMaxLength(200);
        b.Property(e => e.FileName).HasMaxLength(200);
        b.Property(e => e.ReviewNote).HasMaxLength(1000);
        b.Property(e => e.Version).IsConcurrencyToken();
        b.HasOne<TeamAccount>().WithMany().HasForeignKey(e => e.TeamAccountId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<UserAccount>().WithMany().HasForeignKey(e => e.AccountId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Startup>().WithMany().HasForeignKey(e => e.StartupId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<InvestorProfile>().WithMany().HasForeignKey(e => e.InvestorId).OnDelete(DeleteBehavior.Restrict);
    }
}
