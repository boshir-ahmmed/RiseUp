using Microsoft.AspNetCore.DataProtection;
using RiseUp.Entities.Abstractions;

namespace RiseUp.Web.UI.Infrastructure;

public sealed class BusinessFieldProtection(IDataProtectionProvider provider) : IBusinessFieldProtection
{
    private IDataProtector ForRecord(int id) =>
        provider.CreateProtector("RiseUp.BusinessVerification.Fields.v1", id.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public string Protect(int evidenceId, string json) => ForRecord(evidenceId).Protect(json);
    public string Unprotect(int evidenceId, string protectedFields) => ForRecord(evidenceId).Unprotect(protectedFields);
}
