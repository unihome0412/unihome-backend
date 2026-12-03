using UniHome.Infrastructure.Configuration;

namespace UniHome.UnitTests.Infrastructure;

public sealed class PasswordRecoveryOptionsTests
{
    [Fact]
    public void TryBuildResetUrl_ConHttpsValida_ConstruyeUrlConTokenEscapado()
    {
        var options = new PasswordRecoveryOptions
        {
            ResetLinkBaseUrl = " https://app.unihome.test/recuperacion/ "
        };

        var built = options.TryBuildResetUrl("abc.def_-", out var url);

        Assert.True(built);
        Assert.Equal("https://app.unihome.test/recuperacion?token=abc.def_-", url);
    }

    [Fact]
    public void TryBuildResetUrl_ConPuenteHttpsDeLandingEnProduccion_EsValidaSinEsquemaAndroid()
    {
        var options = new PasswordRecoveryOptions
        {
            ResetLinkBaseUrl = "https://unihome0412.github.io/unihome-landing-page/restablecer"
        };

        Assert.True(options.IsValid());
        Assert.True(options.HasValidResetLinkBaseUrl);
        Assert.True(options.TryBuildResetUrl("0123456789abcdef0123456789abcdef.AbCdEf0123456789_-", out var url));
        Assert.Equal(
            "https://unihome0412.github.io/unihome-landing-page/restablecer?token=0123456789abcdef0123456789abcdef.AbCdEf0123456789_-",
            url);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("app.unihome.test/recuperacion")]
    [InlineData("http://app.unihome.test/recuperacion")]
    [InlineData("https://user:pass@app.unihome.test/recuperacion")]
    [InlineData("https://app.unihome.test/recuperacion?x=1")]
    [InlineData("https://app.unihome.test/recuperacion#fragmento")]
    public void HasValidResetLinkBaseUrl_RechazaConfiguracionesInseguras(string? value)
    {
        var options = new PasswordRecoveryOptions { ResetLinkBaseUrl = value };

        Assert.False(options.HasValidResetLinkBaseUrl);
    }

    [Fact]
    public void HasValidResetLinkBaseUrl_AdmiteHttpLoopbackSoloConFlagDeDesarrollo()
    {
        var options = new PasswordRecoveryOptions
        {
            ResetLinkBaseUrl = "http://localhost:3000/recuperacion",
            AllowLoopback = true
        };

        Assert.True(options.HasValidResetLinkBaseUrl);
        Assert.True(options.TryBuildResetUrl("token", out var url));
        Assert.StartsWith("http://localhost:3000/recuperacion?token=", url, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("http://localhost:3000/recuperacion")]
    [InlineData("https://localhost:3000/recuperacion")]
    [InlineData("http://127.0.0.1:5088/restablecer")]
    [InlineData("https://[::1]:5088/restablecer")]
    public void HasValidResetLinkBaseUrl_RechazaLoopbackFueraDeDesarrollo(string value)
    {
        var options = new PasswordRecoveryOptions
        {
            ResetLinkBaseUrl = value
        };

        Assert.False(options.HasValidResetLinkBaseUrl);
        Assert.False(options.TryBuildResetUrl("token", out _));
        Assert.False(options.IsValid());
    }

    [Fact]
    public void TryBuildResetUrl_ConEsquemaAndroidConfigurado_ConstruyeDeepLink()
    {
        var options = new PasswordRecoveryOptions
        {
            ResetLinkBaseUrl = "unihome://recuperacion",
            AndroidAppScheme = "unihome"
        };

        Assert.True(options.IsValid());
        Assert.True(options.TryBuildResetUrl("abc.def_-", out var url));
        Assert.Equal("unihome://recuperacion?token=abc.def_-", url);
    }

    [Theory]
    [InlineData("unihome://recuperacion", null)]
    [InlineData("unihome://recuperacion", "otraapp")]
    [InlineData("javascript://recuperacion", "javascript")]
    [InlineData("unihome://recuperacion?token=previo", "unihome")]
    [InlineData("unihome://recuperacion#fragmento", "unihome")]
    [InlineData("unihome://", "unihome")]
    public void EsquemaAndroid_RechazaConfiguracionesNoAutorizadas(
        string baseUrl,
        string? configuredScheme)
    {
        var options = new PasswordRecoveryOptions
        {
            ResetLinkBaseUrl = baseUrl,
            AndroidAppScheme = configuredScheme
        };

        Assert.False(options.IsValid());
        Assert.False(options.TryBuildResetUrl("token", out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1unihome")]
    [InlineData("uni home")]
    [InlineData("https")]
    [InlineData("unihome/recuperacion")]
    public void AndroidAppScheme_Invalido_NoEsValido(string scheme)
    {
        var options = new PasswordRecoveryOptions
        {
            ResetLinkBaseUrl = "unihome://recuperacion",
            AndroidAppScheme = scheme
        };

        Assert.False(options.IsValid());
    }
}
