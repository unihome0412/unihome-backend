namespace UniHome.Application.Common;

/// <summary>
/// Comprueba que una imagen declarada JPEG/PNG esté completa, sin decodificarla
/// ni ejecutar contenido. La firma inicial por sí sola no distingue una imagen
/// truncada de una válida: un archivo cortado conserva los primeros bytes.
/// </summary>
public static class ImageContentInspector
{
    private const int TailWindowBytes = 64 * 1024;

    private static ReadOnlySpan<byte> JpegEndOfImage => [0xFF, 0xD9];

    // "IEND" es el último chunk obligatorio del PNG. Se aceptan bytes de
    // relleno posteriores, igual que un lector tolerante, pero no su ausencia.
    private static ReadOnlySpan<byte> PngEndChunk => [0x49, 0x45, 0x4E, 0x44];

    private static ReadOnlySpan<byte> PngEndChunkCrc => [0xAE, 0x42, 0x60, 0x82];

    public static bool IsCompleteJpeg(ReadOnlySpan<byte> content)
    {
        if (content.Length < 4)
        {
            return false;
        }

        var tail = content[Math.Max(0, content.Length - TailWindowBytes)..];
        return tail.LastIndexOf(JpegEndOfImage) >= 0;
    }

    public static bool IsCompletePng(ReadOnlySpan<byte> content)
    {
        if (content.Length < 12)
        {
            return false;
        }

        var tail = content[Math.Max(0, content.Length - TailWindowBytes)..];
        var endChunk = tail.LastIndexOf(PngEndChunk);

        return endChunk >= 0 &&
               endChunk + 8 <= tail.Length &&
               tail.Slice(endChunk + 4, 4).SequenceEqual(PngEndChunkCrc);
    }
}
