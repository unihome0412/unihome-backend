namespace UniHome.Infrastructure.Configuration;

/// <summary>
/// Análisis documental local. El OCR usa el ejecutable Tesseract si está
/// disponible; si falta, el resultado se marca NoDisponible y nunca se simula.
/// ELA y metadatos se ejecutan en proceso con ImageSharp.
/// </summary>
public sealed class DocumentAnalysisOptions
{
    public const string SectionName = "DocumentAnalysis";
    public const int MaxAllowedPixels = 40_000_000;

    public int MaxImagePixels { get; set; } = 20_000_000;

    public double ElaJpegQuality { get; set; } = 90;

    public double ElaMeanDifferenceThreshold { get; set; } = 8.0;

    public double ElaHighDifferenceRatioThreshold { get; set; } = 0.18;

    public int ElaHighDifferenceLevel { get; set; } = 24;

    public string TesseractExecutablePath { get; set; } = "tesseract";

    public string TesseractLanguage { get; set; } = "spa+eng";

    public int TesseractTimeoutSeconds { get; set; } = 30;

    public int TesseractPageSegmentationMode { get; set; } = 6;

    /// <summary>
    /// Tope de caracteres que se conservan de la salida OCR. Una salida mayor se
    /// marca como fallida en vez de ocupar memoria sin límite. El proceso se
    /// drena por completo para que no quede bloqueado escribiendo en la tubería.
    /// </summary>
    public int MaxOcrOutputCharacters { get; set; } = 200_000;

    /// <summary>
    /// Directorio base para archivos temporales de OCR/PDF. Vacío usa el
    /// directorio temporal del sistema. Cada operación crea un subdirectorio
    /// único y lo elimina en <c>finally</c>.
    /// </summary>
    public string TempDirectory { get; set; } = string.Empty;

    /// <summary>
    /// Poppler `pdftoppm` para rasterizar PDF escaneados y miniaturas. Es local y
    /// gratuito; si falta, el PDF sin capa de texto queda NoDisponible.
    /// </summary>
    public string PdftoppmExecutablePath { get; set; } = "pdftoppm";

    public int PdfRasterTimeoutSeconds { get; set; } = 30;

    public int PdfRasterDpi { get; set; } = 200;

    public int PdfRasterMaxPages { get; set; } = 3;

    /// <summary>Tope de bytes por página rasterizada antes de pasarla a OCR.</summary>
    public int MaxRasterPageBytes { get; set; } = 25 * 1024 * 1024;

    /// <summary>Páginas que PdfPig inspecciona para buscar una capa de texto.</summary>
    public int PdfInspectionMaxPages { get; set; } = 3;

    /// <summary>Tope de caracteres extraídos de la capa de texto de un PDF.</summary>
    public int PdfInspectionMaxTextCharacters { get; set; } = 200_000;

    public bool IsValid() =>
        MaxImagePixels is > 0 and <= MaxAllowedPixels &&
        ElaJpegQuality is >= 50 and <= 100 &&
        ElaMeanDifferenceThreshold is >= 0 and <= 255 &&
        ElaHighDifferenceRatioThreshold is >= 0 and <= 1 &&
        ElaHighDifferenceLevel is >= 1 and <= 255 &&
        TesseractTimeoutSeconds is >= 5 and <= 120 &&
        TesseractPageSegmentationMode is >= 0 and <= 13 &&
        MaxOcrOutputCharacters is >= 1_000 and <= 2_000_000 &&
        !string.IsNullOrWhiteSpace(TesseractExecutablePath) &&
        !string.IsNullOrWhiteSpace(TesseractLanguage) &&
        PdfRasterTimeoutSeconds is >= 5 and <= 120 &&
        PdfRasterDpi is >= 72 and <= 300 &&
        PdfRasterMaxPages is >= 1 and <= 5 &&
        MaxRasterPageBytes is >= 1_048_576 and <= 100 * 1024 * 1024 &&
        PdfInspectionMaxPages is >= 1 and <= 10 &&
        PdfInspectionMaxTextCharacters is >= 1_000 and <= 2_000_000 &&
        IsValidTempDirectory(TempDirectory) &&
        !string.IsNullOrWhiteSpace(PdftoppmExecutablePath);

    /// <summary>Raíz temporal efectiva; nunca acepta una ruta relativa ambigua.</summary>
    public string GetTempRoot()
    {
        var configured = TempDirectory?.Trim();

        return string.IsNullOrEmpty(configured)
            ? Path.GetTempPath()
            : Path.GetFullPath(configured);
    }

    private static bool IsValidTempDirectory(string? value) =>
        string.IsNullOrWhiteSpace(value) ||
        (Path.IsPathRooted(value) &&
         value.IndexOfAny(['\0', '\r', '\n']) < 0);
}
