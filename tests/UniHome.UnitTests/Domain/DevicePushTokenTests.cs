using UniHome.Domain.Devices;

namespace UniHome.UnitTests.Domain;

public sealed class DevicePushTokenTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("ExponentPushToken[xxxxxxxxxxxxxxxxxxxxxx]")]
    [InlineData("ExpoPushToken[AbC123_-z]")]
    [InlineData("ExponentPushToken[a]")]
    public void IsValidToken_FormatoDeExpo_EsValido(string token)
    {
        Assert.True(DevicePushToken.IsValidToken(token));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ExponentPushToken[]")]
    [InlineData("ExponentPushToken[abc")]
    [InlineData("exponentpushtoken[abc]")]
    [InlineData("ExponentPushToken[abc] ")]
    [InlineData("ExponentPushToken[ab c]")]
    [InlineData("ExponentPushToken[<script>]")]
    [InlineData("https://evil.example/ExponentPushToken[abc]")]
    [InlineData("fcm-token-sin-envoltura-de-expo")]
    public void IsValidToken_FormatoAjeno_EsInvalido(string? token)
    {
        Assert.False(DevicePushToken.IsValidToken(token));
    }

    [Fact]
    public void IsValidToken_IdentificadorDeMasDe200Caracteres_EsInvalido()
    {
        Assert.True(DevicePushToken.IsValidToken($"ExponentPushToken[{new string('a', 200)}]"));
        Assert.False(DevicePushToken.IsValidToken($"ExponentPushToken[{new string('a', 201)}]"));
    }

    [Theory]
    [InlineData("android", PushPlatform.Android)]
    [InlineData("ANDROID", PushPlatform.Android)]
    [InlineData(" ios ", PushPlatform.Ios)]
    [InlineData("iOS", PushPlatform.Ios)]
    public void TryParsePlatform_ValoresAceptados(string value, PushPlatform expected)
    {
        Assert.True(DevicePushToken.TryParsePlatform(value, out var platform));
        Assert.Equal(expected, platform);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("web")]
    [InlineData("0")]
    public void TryParsePlatform_ValorNoSoportado_EsFalso(string? value)
    {
        Assert.False(DevicePushToken.TryParsePlatform(value, out _));
    }

    [Fact]
    public void Create_DatosValidos_ConservaLosValores()
    {
        var accountId = Guid.NewGuid();

        var token = DevicePushToken.Create("ExponentPushToken[abc]", accountId, PushPlatform.Ios, Now);

        Assert.Equal("ExponentPushToken[abc]", token.Token);
        Assert.Equal(accountId, token.AccountId);
        Assert.Equal(PushPlatform.Ios, token.Platform);
        Assert.Equal(Now, token.UpdatedAt);
    }

    [Fact]
    public void Create_TokenInvalidoOCuentaVacia_Lanza()
    {
        Assert.Throws<ArgumentException>(() =>
            DevicePushToken.Create("no-es-expo", Guid.NewGuid(), PushPlatform.Android, Now));
        Assert.Throws<ArgumentException>(() =>
            DevicePushToken.Create("ExponentPushToken[abc]", Guid.Empty, PushPlatform.Android, Now));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            DevicePushToken.Create("ExponentPushToken[abc]", Guid.NewGuid(), (PushPlatform)99, Now));
    }
}
