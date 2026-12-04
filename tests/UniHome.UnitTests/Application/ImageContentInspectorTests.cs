using UniHome.Application.Common;

namespace UniHome.UnitTests.Application;

public sealed class ImageContentInspectorTests
{
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAFElEQVR42mP4z8DAAMb//0MZUA4Aep8J9x7TI9wAAAAASUVORK5CYII=");

    [Fact]
    public void PngConIend_EsCompleto()
    {
        Assert.True(ImageContentInspector.IsCompletePng(Png));
        Assert.True(ImageContentInspector.IsCompletePng([.. Png, 0x00, 0x01]));
    }

    [Fact]
    public void PngSinIend_EstaTruncado()
    {
        Assert.False(ImageContentInspector.IsCompletePng(
            Png.AsSpan(0, Png.Length - 12)));
        Assert.False(ImageContentInspector.IsCompletePng([]));
    }

    [Fact]
    public void PngConCrcDeIendAlterado_EsRechazado()
    {
        var corrupto = Png.ToArray();
        corrupto[^1] ^= 0xFF;

        Assert.False(ImageContentInspector.IsCompletePng(corrupto));
    }

    [Fact]
    public void JpegConFinDeImagen_EsCompleto()
    {
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0xFF, 0xD9];

        Assert.True(ImageContentInspector.IsCompleteJpeg(jpeg));
        Assert.True(ImageContentInspector.IsCompleteJpeg([.. jpeg, 0x00]));
    }

    [Fact]
    public void JpegSinFinDeImagen_EstaTruncado()
    {
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0];

        Assert.False(ImageContentInspector.IsCompleteJpeg(jpeg));
        Assert.False(ImageContentInspector.IsCompleteJpeg([0xFF, 0xD8]));
    }
}
