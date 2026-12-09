using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RiseUp.Entities.Startups;
using RiseUp.Entities.Investors;
namespace RiseUp.DataAccess.Configurations;
public sealed class NdaAcceptanceConfiguration : IEntityTypeConfiguration<NdaAcceptance>
{
    public void Configure(EntityTypeBuilder<NdaAcceptance> b)
    {
        b.ToTable("NdaAcceptances");
        b.Property(a => a.AgreementVersion).HasMaxLength(40);
        b.HasIndex(a => new { a.StartupId, a.InvestorId, a.AgreementVersion }).IsUnique();
        b.HasOne<Startup>().WithMany().HasForeignKey(a => a.StartupId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<InvestorProfile>().WithMany().HasForeignKey(a => a.InvestorId).OnDelete(DeleteBehavior.Restrict);
    }
}
