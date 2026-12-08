using SkiaSharp;

namespace UniHome.IntegrationTests.TestSupport;

/// <summary>
/// Compara la representación visual de dos imágenes. Cloudinary puede
/// reencodificar el PNG al aplicar la transformación de entrada
/// fl_strip_profile; el contrato es contenido visual equivalente, no bytes
/// idénticos. No se usa en producción.
/// </summary>
internal static class CloudinaryImageIntegrity
{
    internal static bool AreVisuallyEquivalent(byte[] expected, byte[] actual)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(actual);

        try
        {
            using var expectedBitmap = SKBitmap.Decode(expected);
            using var actualBitmap = SKBitmap.Decode(actual);

            if (expectedBitmap is null || actualBitmap is null)
            {
                return false;
            }

            if (expectedBitmap.Width != actualBitmap.Width ||
                expectedBitmap.Height != actualBitmap.Height)
            {
                return false;
            }

            for (var y = 0; y < expectedBitmap.Height; y++)
            {
                for (var x = 0; x < expectedBitmap.Width; x++)
                {
                    var expectedPixel = expectedBitmap.GetPixel(x, y);
                    var actualPixel = actualBitmap.GetPixel(x, y);

                    if (expectedPixel.Alpha != actualPixel.Alpha ||
                        expectedPixel.Red != actualPixel.Red ||
                        expectedPixel.Green != actualPixel.Green ||
                        expectedPixel.Blue != actualPixel.Blue)
                    {
                        return false;
                    }
                }
            }

            return true;
        }
        catch (Exception)
        {
            // Un PNG truncado, corrupto o con un formato no soportado no puede
            // considerarse visualmente equivalente.
            return false;
        }
    }
}
