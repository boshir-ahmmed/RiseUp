using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RiseUp.Entities.Connections;
using RiseUp.Entities.Identity;

namespace RiseUp.DataAccess.Configurations;

public sealed class FundingConfiguration : IEntityTypeConfiguration<FundingCase>, IEntityTypeConfiguration<FundingEvent>, IEntityTypeConfiguration<FundingPaymentAttempt>, IEntityTypeConfiguration<FundingAgreement>
{
    public void Configure(EntityTypeBuilder<FundingCase> b)
    {
        b.HasOne<StartupInvestorConnection>().WithMany().HasForeignKey(x => x.ConnectionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.FounderId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.SenderId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.ReviewerId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.RequestKey).IsUnique();
        b.HasIndex(x => x.ConnectionId).IsUnique().HasFilter("[Active] = 1");
        b.HasIndex(x => x.OrderNumber).IsUnique().HasFilter("[OrderNumber] IS NOT NULL");
        b.HasIndex(x => x.ProviderReference).IsUnique().HasFilter("[ProviderReference] IS NOT NULL");
        b.HasIndex(x => x.MatchedReference).IsUnique().HasFilter("[MatchedReference] IS NOT NULL");
        b.Property(x => x.Agreement).HasMaxLength(64);
        b.Property(x => x.Purpose).HasMaxLength(160);
        b.Property(x => x.Beneficiary).HasMaxLength(256);
        b.Property(x => x.OrderNumber).HasMaxLength(30);
        b.Property(x => x.ProviderReference).HasMaxLength(100);
        b.Property(x => x.PartialRefundPaisa).HasDefaultValue(0L);
        b.ToTable(t => t.HasCheckConstraint("CK_Funding_PartialRefund", "[PartialRefundPaisa] >= 0 AND [PartialRefundPaisa] < [AmountPaisa]"));
        b.Property(x => x.MatchedReference).HasMaxLength(64);
        b.ToTable(t => t.HasCheckConstraint("CK_Funding_Amount", "[AmountPaisa] BETWEEN 1 AND 99999999999 AND [PriorPaisa] >= 0"));
    }

    public void Configure(EntityTypeBuilder<FundingAgreement> b)
    {
        b.ToTable("FundingAgreements");
        b.HasMany(a => a.Transfers).WithOne(f => f.Contract).HasForeignKey(f => f.ContractId).OnDelete(DeleteBehavior.Restrict);
        b.Property(a => a.InvestmentType).HasMaxLength(32);
        b.Property(a => a.Round).HasMaxLength(32);
        b.ToTable(t => t.HasCheckConstraint("CK_FundingAgreement_Total", "[TotalPaisa] BETWEEN 1 AND 99999999999"));
    }

    public void Configure(EntityTypeBuilder<FundingPaymentAttempt> b)
    {
        b.HasOne<FundingCase>().WithMany(f => f.Attempts).HasForeignKey(a => a.FundingCaseId);
        b.Property(a => a.OrderNumber).HasMaxLength(30);
        b.Property(a => a.ProviderReference).HasMaxLength(100);
        b.HasIndex(a => a.OrderNumber).IsUnique();
    }

    public void Configure(EntityTypeBuilder<FundingEvent> b)
    {
        b.Property(x => x.Action).HasMaxLength(80);
        b.Property(x => x.Note).HasMaxLength(400);
        b.Property(x => x.Reference).HasMaxLength(64);
        b.Property(x => x.Fingerprint).HasMaxLength(64);
        b.HasIndex(x => x.Reference);
        b.HasIndex(x => x.Fingerprint);
        b.HasOne(x => x.Document).WithOne().HasForeignKey<FundingDocument>(x => x.FundingEventId);
    }
}
