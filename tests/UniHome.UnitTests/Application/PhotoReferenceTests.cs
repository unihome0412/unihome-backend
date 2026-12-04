using UniHome.Application.Units.Photos;

namespace UniHome.UnitTests.Application;

public sealed class PhotoReferenceTests
{
    [Fact]
    public void EncodeYDecode_SonReversiblesSinExponerElSeparadorBase64()
    {
        var reference = PhotoReference.Encode("unihome/unidades/foto 01+ñ");

        Assert.DoesNotContain('+', reference);
        Assert.DoesNotContain('/', reference);
        Assert.DoesNotContain('=', reference);
        Assert.True(PhotoReference.TryDecode(reference, out var key));
        Assert.Equal("unihome/unidades/foto 01+ñ", key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("%%%")]
    [InlineData("AAAA!")]
    public void ReferenciasInvalidas_SeRechazan(string? reference)
    {
        Assert.False(PhotoReference.TryDecode(reference, out var key));
        Assert.Empty(key);
    }

    [Fact]
    public void ReferenciaDemasiadoLarga_SeRechazaSinDecodificar()
    {
        var reference = new string('A', 513);

        Assert.False(PhotoReference.TryDecode(reference, out _));
    }

    [Fact]
    public void Base64DeEspacios_NoProduceClaveUtilizable()
    {
        var reference = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("   "));

        Assert.False(PhotoReference.TryDecode(reference, out _));
    }
}
