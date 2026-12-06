using System.Text;
using UglyToad.PdfPig;
using UniHome.Domain.Verification;
using UniHome.Infrastructure.Configuration;

namespace UniHome.Infrastructure.Analysis;

internal sealed record PdfInspection(
    string? ExtractedText,
    string? Producer,
    string? Creator,
    bool TextLayerAvailable);

/// <summary>
/// Inspección de PDF con PdfPig: capa de texto (sin ejecutar contenido activo) y
/// metadatos de creación. Un PDF escaneado sin capa de texto se marca como no
/// disponible para OCR; no se inventa un nombre.
/// </summary>
internal static class PdfInspector
{
    public static PdfInspection Inspect(
        byte[] content,
        DocumentAnalysisOptions? options = null)
    {
        var maxPages = Math.Clamp(options?.PdfInspectionMaxPages ?? 3, 1, 10);
        var maxTextCharacters = Math.Clamp(
            options?.PdfInspectionMaxTextCharacters ?? 200_000,
            1_000,
            2_000_000);
        using var document = PdfDocument.Open(content);
        var information = document.Information;
        var builder = new StringBuilder(Math.Min(maxTextCharacters, 16_384));

        foreach (var page in document.GetPages().Take(maxPages))
        {
            var pageText = page.Text;

            if (string.IsNullOrWhiteSpace(pageText))
            {
                continue;
            }

            if (builder.Length >= maxTextCharacters)
            {
                break;
            }

            if (builder.Length > 0)
            {
                builder.Append('\n');
            }

            var remaining = maxTextCharacters - builder.Length;

            builder.Append(pageText.Length <= remaining
                ? pageText
                : pageText[..remaining]);
        }

        var text = builder.ToString();

        return new PdfInspection(
            string.IsNullOrWhiteSpace(text) ? null : text,
            information.Producer,
            information.Creator,
            !string.IsNullOrWhiteSpace(text));
    }
}
