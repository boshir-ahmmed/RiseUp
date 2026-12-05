using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RiseUp.Entities.Connections;
using RiseUp.Entities.Identity;

namespace RiseUp.DataAccess.Configurations;

public sealed class InvestmentRevisionConfiguration : IEntityTypeConfiguration<InvestmentRevision>
{
    public void Configure(EntityTypeBuilder<InvestmentRevision> b)
    {
        b.HasOne<StartupInvestorConnection>().WithMany().HasForeignKey(x => x.ConnectionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.ProposedByAccountId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<UserAccount>().WithMany().HasForeignKey(x => x.DecidedByAccountId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.ConnectionId, x.PreviousRevisionId }).IsUnique();
        b.HasIndex(x => x.ConnectionId).IsUnique().HasFilter("[Decision] = 0");
        b.Property(x => x.EvidenceKey).HasMaxLength(128);
        b.ToTable(t => t.HasCheckConstraint("CK_Investment_Positive", "[AmountPaisa] > 0"));
    }
}
