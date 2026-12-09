using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf.IO;
using RiseUp.Entities.Abstractions;
namespace RiseUp.DataAccess.Services;

public sealed class PdfWatermarker : IPdfWatermarker
{
    static PdfWatermarker() => GlobalFontSettings.FontResolver ??= new WatermarkFontResolver();

    public Stream Apply(Stream input, string viewer, DateTime accessedAtUtc)
    {
        using var document = PdfReader.Open(input, PdfDocumentOpenMode.Modify);
        var font = new XFont("RiseUpWatermark", 9);
        var stamp = $"RiseUp • {viewer} • {accessedAtUtc:yyyy-MM-dd HH:mm} UTC";
        foreach (var page in document.Pages)
        {
            using var graphics = XGraphics.FromPdfPage(page, XGraphicsPdfPageOptions.Append);
            graphics.DrawRectangle(new XSolidBrush(XColor.FromArgb(230, 255, 255, 255)), 8, page.Height.Point - 27, page.Width.Point - 16, 21);
            graphics.DrawString(stamp, font, XBrushes.DarkSlateGray, new XRect(12, page.Height.Point - 25, page.Width.Point - 24, 18), XStringFormats.Center);
        }
        var output = new MemoryStream();
        document.Save(output, false);
        output.Position = 0;
        return output;
    }

    private sealed class WatermarkFontResolver : IFontResolver
    {
        public FontResolverInfo ResolveTypeface(string familyName, bool bold, bool italic) => new("RiseUpWatermark");
        public byte[] GetFont(string faceName)
        {
            using var source = typeof(PdfWatermarker).Assembly.GetManifestResourceStream("RiseUp.DataAccess.Assets.DejaVuSans.ttf")!;
            using var output = new MemoryStream();
            source.CopyTo(output);
            return output.ToArray();
        }
    }
}
