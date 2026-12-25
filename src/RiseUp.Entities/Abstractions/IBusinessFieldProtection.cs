namespace RiseUp.Entities.Abstractions;

/// <summary>Protects private business fields for a single checklist record.</summary>
public interface IBusinessFieldProtection
{
    string Protect(int evidenceId, string json);
    string Unprotect(int evidenceId, string protectedFields);
}
