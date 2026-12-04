using UniHome.Application.Units.Photos;

namespace UniHome.UnitTests.Application;

public sealed class UnitPhotoValidatorTests
{
    private static readonly byte[] PngCompleto = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAFElEQVR42mP4z8DAAMb//0MZUA4Aep8J9x7TI9wAAAAASUVORK5CYII=");

    [Fact]
    public void Validate_PngValido_DebeDetectarTipoYHash()
    {
        var result = UnitPhotoValidator.Validate(new UnitPhotoUpload(
            "foto.png",
            "application/octet-stream",
            PngCompleto));

        Assert.Equal("image/png", result.ContentType);
        Assert.Equal(PngCompleto.LongLength, result.SizeBytes);
        Assert.False(string.IsNullOrWhiteSpace(result.Sha256));
    }

    [Fact]
    public void Validate_JpegValido_DebeAceptarse()
    {
        var result = UnitPhotoValidator.Validate(new UnitPhotoUpload(
            "foto.jpg",
            "image/jpeg",
            [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0xFF, 0xD9]));

        Assert.Equal("image/jpeg", result.ContentType);
    }

    [Fact]
    public void Validate_PngTruncado_DebeRechazarse()
    {
        var truncated = PngCompleto[..^12];

        Assert.Throws<ArgumentException>(() =>
            UnitPhotoValidator.Validate(new UnitPhotoUpload(
                "foto.png", "image/png", truncated)));
    }

    [Fact]
    public void Validate_JpegSinMarcadorDeFin_DebeRechazarse()
    {
        Assert.Throws<ArgumentException>(() =>
            UnitPhotoValidator.Validate(new UnitPhotoUpload(
                "foto.jpg", "image/jpeg", [0xFF, 0xD8, 0xFF, 0x00])));
    }

    [Theory]
    [InlineData(new byte[] { 0x00, 0x01 })]
    [InlineData(new byte[] { 0x89, 0x50 })]
    public void Validate_ContenidoNoReconocido_DebeRechazarse(byte[] content)
    {
        Assert.Throws<ArgumentException>(() =>
            UnitPhotoValidator.Validate(new UnitPhotoUpload("foto.jpg", "image/jpeg", content)));
    }

    [Fact]
    public void Validate_Vacio_DebeRechazarse()
    {
        Assert.Throws<ArgumentException>(() =>
            UnitPhotoValidator.Validate(new UnitPhotoUpload("foto.png", "image/png", [])));
    }

    [Fact]
    public void Validate_ExcedeTamano_DebeRechazarse()
    {
        var content = new byte[UnitPhotoValidator.MaxBytesPerPhoto + 1];
        content[0] = 0x89;
        content[1] = 0x50;
        content[2] = 0x4E;
        content[3] = 0x47;
        content[4] = 0x0D;
        content[5] = 0x0A;
        content[6] = 0x1A;
        content[7] = 0x0A;

        Assert.Throws<ArgumentException>(() =>
            UnitPhotoValidator.Validate(new UnitPhotoUpload("foto.png", "image/png", content)));
    }
}
