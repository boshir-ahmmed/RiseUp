using System.Diagnostics;
using PdfSharp.Pdf.IO;
using PdfSharp.Pdf;
using PdfSharp.Drawing;
using RiseUp.Entities.Abstractions;
using RiseUp.Framework.Constants;

namespace RiseUp.DataAccess.Services;

/// <summary>Bounded, private PDF rasterization. The only bytes delivered to a reader are watermarked pages.</summary>
public sealed class PdfPageRenderer(IPdfWatermarker watermark) : IPdfPageRenderer, IDisposable
{
    private readonly SemaphoreSlim slots = new(2);
    public void Dispose() => slots.Dispose();

    public void Validate(Stream pdf)
    {
        using var document = PdfReader.Open(pdf, PdfDocumentOpenMode.Import);
        if (document.PageCount is < 1 or > BusinessRules.DeckSlidesMax)
            throw new InvalidDataException("Upload an unencrypted PDF of 1 to 20 pages.");
    }

    public async Task<PdfPagePreview> RenderImageAsync(Stream image, string viewer, DateTime now, CancellationToken ct)
    {
        using var bitmap = XImage.FromStream(image);
        if (bitmap.PixelWidth > 12000 || bitmap.PixelHeight > 12000 || (long)bitmap.PixelWidth * bitmap.PixelHeight > 40_000_000)
            throw new InvalidDataException("The evidence image is too large to preview.");
        using var document = new PdfDocument();
        var page = document.AddPage();
        using (var graphics = XGraphics.FromPdfPage(page))
        {
            var ratio = Math.Min((page.Width.Point - 40) / bitmap.PixelWidth, (page.Height.Point - 70) / bitmap.PixelHeight);
            graphics.DrawImage(bitmap, 20, 20, bitmap.PixelWidth * ratio, bitmap.PixelHeight * ratio);
        }
        using var pdf = new MemoryStream();
        document.Save(pdf, closeStream: false);
        pdf.Position = 0;
        return await RenderAsync(pdf, 1, viewer, now, ct);
    }

    public async Task<PdfPagePreview> RenderAsync(Stream pdf, int page, string viewer, DateTime now, CancellationToken ct)
    {
        await slots.WaitAsync(ct);
        var directory = Path.Combine(Path.GetTempPath(), "riseup-pdf-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var source = new MemoryStream();
            await pdf.CopyToAsync(source, ct);
            source.Position = 0;
            int count;
            using (var document = PdfReader.Open(source, PdfDocumentOpenMode.Import)) count = document.PageCount;
            if (count is < 1 or > BusinessRules.DeckSlidesMax || page < 1 || page > count)
                throw new InvalidDataException("Choose a page in a PDF of up to 20 pages.");
            source.Position = 0;
            using var stamped = watermark.Apply(source, viewer, now);
            if (OperatingSystem.IsWindows()) Directory.CreateDirectory(directory);
            else Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            var input = Path.Combine(directory, "document.pdf");
            await using (var output = File.Create(input)) await stamped.CopyToAsync(output, ct);
            var prefix = Path.Combine(directory, "page");
            var info = new ProcessStartInfo("pdftoppm") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (var argument in new[] { "-f", page.ToString(), "-l", page.ToString(), "-singlefile", "-scale-to", "1600", input, prefix }) info.ArgumentList.Add(argument);
            using var process = Process.Start(info) ?? throw new IOException("PDF preview is unavailable.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
                var stdout = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, timeout.Token);
                await process.WaitForExitAsync(timeout.Token);
                await Task.WhenAll(stderr, stdout);
            }
            catch
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
                throw;
            }
            if (process.ExitCode != 0) throw new InvalidDataException("The PDF could not be rendered.");
            // Poppler's own PNG output spends seconds compressing a photo, so take the raw page and compress it here.
            return new(PngEncoder.FromPpm(await File.ReadAllBytesAsync(prefix + ".ppm", ct)), count);
        }
        finally
        {
            try { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
            finally { slots.Release(); }
        }
    }
}
