using UniHome.Domain.Accounts;

namespace UniHome.UnitTests.Domain;

public sealed class PhoneNumberTests
{
    [Theory]
    [InlineData("+525512345678")]
    [InlineData(" +14155552671 ")]
    [InlineData("+442071838750")]
    public void Create_ConFormatoE164_DevuelveValorNormalizado(string value)
    {
        var phone = PhoneNumber.Create(value);

        Assert.Equal(value.Trim(), phone.Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("5512345678")]
    [InlineData("+52 55 1234 5678")]
    [InlineData("+52-55-1234-5678")]
    [InlineData("+0123456789")]
    [InlineData("+1234567")]
    [InlineData("+1234567890123456")]
    [InlineData("+5255ABC45678")]
    public void Create_ConFormatoInvalido_Lanza(string? value)
    {
        Assert.Throws<ArgumentException>(() => PhoneNumber.Create(value));
    }

    [Fact]
    public void Igualdad_ComparaElValorNormalizado()
    {
        var first = PhoneNumber.Create("+525512345678");
        var second = PhoneNumber.Create(" +525512345678 ");

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }
}
