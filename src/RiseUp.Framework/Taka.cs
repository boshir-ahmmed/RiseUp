using System.Globalization;

namespace RiseUp.Framework;

public static class Taka
{
    private static readonly NumberFormatInfo FormatInfo = new()
    {
        NumberGroupSizes = [3, 2],
        NumberGroupSeparator = ",",
        NumberDecimalSeparator = "."
    };

    public static string Number(decimal amount) => amount.ToString("#,##0.##", FormatInfo);
    public static string Format(decimal amount) => "৳" + Number(amount);
}
