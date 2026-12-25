using System.Text.RegularExpressions;

namespace RiseUp.AI;

internal static partial class SubmissionRules
{
    [GeneratedRegex(@"guarantee[ds]?\s+(return|profit)|risk[- ]?free|double your money|no risk|100%\s*return|\bscam\b|whatsapp me", RegexOptions.IgnoreCase)]
    private static partial Regex Misleading();

    [GeneratedRegex(@"guarantee[ds]?(return|profit)|riskfree|doubleyourmoney|norisk|100return|whatsappme|contactusonwhatsapp", RegexOptions.IgnoreCase)]
    private static partial Regex ObfuscatedClaim();

    internal static string? Reason(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Trim().Length < 20) return "insufficient_content";
        return Misleading().IsMatch(text) || ObfuscatedClaim().IsMatch(string.Concat(text.Normalize().Where(char.IsLetterOrDigit)))
            ? "misleading_financial_claim" : null;
    }
}
