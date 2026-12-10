using System.Text.RegularExpressions;

namespace RiseUp.Framework.Constants;

public static partial class ContactPhone
{
    public const string Guidance = "Enter a valid Bangladesh mobile number (for example 01712345678), or an international number with its country code.";
    public static string? Normalize(string? input)
    {
        var text = (input ?? "").Trim();
        text = string.Concat(text.Select(c => c is >= '০' and <= '৯' ? (char)('0' + c - '০') : c));
        if (text.Any(c => !char.IsAsciiDigit(c) && c != '+' && !char.IsWhiteSpace(c) && c is not ('(' or ')' or '.' or '-'))) return null;
        text = string.Concat(text.Where(c => !char.IsWhiteSpace(c) && c is not ('(' or ')' or '.' or '-')));
        if (text.StartsWith("00", StringComparison.Ordinal)) text = "+" + text[2..];
        if (text.StartsWith("01", StringComparison.Ordinal)) text = "+88" + text;
        else if (text.StartsWith("880", StringComparison.Ordinal)) text = "+" + text;
        return (text.StartsWith("+880", StringComparison.Ordinal) ? Bangladesh().IsMatch(text) : International().IsMatch(text)) ? text : null;
    }
    [GeneratedRegex(@"^\+8801[3-9][0-9]{8}$")] private static partial Regex Bangladesh();
    [GeneratedRegex(@"^\+[1-9][0-9]{7,14}$")] private static partial Regex International();
}
