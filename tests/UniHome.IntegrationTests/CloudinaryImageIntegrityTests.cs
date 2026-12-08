using SkiaSharp;
using UniHome.IntegrationTests.TestSupport;

namespace UniHome.IntegrationTests;

public sealed class CloudinaryImageIntegrityTests
{
    [Fact]
    public void MismaImagenReencodeada_EsVisualmenteEquivalente()
    {
        var original = CreatePng(2, 2, SKColors.CornflowerBlue, SKColors.Goldenrod);
        var reencoded = ReencodePng(original);

        Assert.True(CloudinaryImageIntegrity.AreVisuallyEquivalent(original, reencoded));
    }

    [Fact]
    public void PixelesDistintos_NoSonEquivalentes()
    {
        var original = CreatePng(2, 2, SKColors.CornflowerBlue, SKColors.Goldenrod);
        var different = CreatePng(2, 2, SKColors.CornflowerBlue, SKColors.OrangeRed);

        Assert.False(CloudinaryImageIntegrity.AreVisuallyEquivalent(original, different));
    }

    [Fact]
    public void DimensionesDistintas_NoSonEquivalentes()
    {
        var original = CreatePng(2, 2, SKColors.CornflowerBlue, SKColors.Goldenrod);
        var different = CreatePng(3, 2, SKColors.CornflowerBlue, SKColors.Goldenrod);

        Assert.False(CloudinaryImageIntegrity.AreVisuallyEquivalent(original, different));
    }

    [Fact]
    public void ContenidoCorrupto_NoEsEquivalente()
    {
        var original = CreatePng(2, 2, SKColors.CornflowerBlue, SKColors.Goldenrod);

        Assert.False(CloudinaryImageIntegrity.AreVisuallyEquivalent(original, [0x89, 0x50, 0x4E, 0x47]));
        Assert.False(CloudinaryImageIntegrity.AreVisuallyEquivalent([0x00, 0x01, 0x02], original));
    }

    [Fact]
    public void TransparenciaDistinta_NoEsEquivalente()
    {
        var opaque = CreatePng(2, 2, SKColors.CornflowerBlue, SKColors.Goldenrod);
        var transparent = CreateTransparentPng();

        Assert.False(CloudinaryImageIntegrity.AreVisuallyEquivalent(opaque, transparent));
    }

    private static byte[] CreatePng(int width, int height, SKColor first, SKColor second)
    {
        using var bitmap = new SKBitmap(width, height);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                bitmap.SetPixel(x, y, (x + y) % 2 == 0 ? first : second);
            }
        }

        return Encode(bitmap);
    }

    private static byte[] CreateTransparentPng()
    {
        using var bitmap = new SKBitmap(2, 2, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        for (var y = 0; y < 2; y++)
        {
            for (var x = 0; x < 2; x++)
            {
                var color = (x + y) % 2 == 0
                    ? new SKColor(100, 149, 237, 0)
                    : new SKColor(218, 165, 32, 0);
                bitmap.SetPixel(x, y, color);
            }
        }

        return Encode(bitmap);
    }

    private static byte[] ReencodePng(byte[] content)
    {
        using var bitmap = SKBitmap.Decode(content);
        Assert.NotNull(bitmap);
        return Encode(bitmap);
    }

    private static byte[] Encode(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
