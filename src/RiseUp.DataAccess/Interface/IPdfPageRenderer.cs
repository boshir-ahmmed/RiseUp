namespace RiseUp.Entities.Abstractions;

public sealed record PdfPagePreview(byte[] Png, int PageCount);

public interface IPdfPageRenderer
{
    void Validate(Stream pdf);
    Task<PdfPagePreview> RenderImageAsync(Stream image, string viewer, DateTime now, CancellationToken ct);
    Task<PdfPagePreview> RenderAsync(Stream pdf, int page, string viewer, DateTime now, CancellationToken ct);
}
