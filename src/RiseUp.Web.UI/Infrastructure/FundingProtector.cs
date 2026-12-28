using Microsoft.AspNetCore.DataProtection;
using RiseUp.Facade.Investments;

namespace RiseUp.Web.UI.Infrastructure;

public sealed class FundingProtector(IDataProtectionProvider provider) : IFundingProtector
{
    private readonly IDataProtector protector = provider.CreateProtector("RiseUp.Funding.Sandbox.Pdf.v1");
    public byte[] Protect(byte[] pdf) => protector.Protect(pdf);
    public byte[] Unprotect(byte[] pdf) => protector.Unprotect(pdf);
}
