namespace UniHome.Domain.Accounts;

/// <summary>
/// Teléfono de contacto opcional en formato internacional E.164. Se acepta
/// únicamente el prefijo "+" seguido de 8 a 15 dígitos, sin espacios, guiones
/// ni paréntesis. La normalización consiste en recortar los extremos; no se
/// inventan prefijos nacionales.
/// </summary>
public sealed class PhoneNumber : IEquatable<PhoneNumber>
{
    public const int MinDigits = 8;
    public const int MaxDigits = 15;
    public const int MaxLength = MaxDigits + 1;

    private PhoneNumber(string value)
    {
        Value = value;
    }

    public string Value { get; }

    public static PhoneNumber Create(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException(
                "El teléfono no puede estar vacío. Omita el campo para conservarlo o envíe null para eliminarlo.",
                nameof(value));
        }

        var normalized = value.Trim();

        if (normalized.Length is < MinDigits + 1 or > MaxLength ||
            normalized[0] != '+')
        {
            throw new ArgumentException(
                $"El teléfono debe usar formato internacional E.164: + y entre {MinDigits} y {MaxDigits} dígitos.",
                nameof(value));
        }

        var digits = normalized.AsSpan(1);

        if (digits[0] == '0')
        {
            throw new ArgumentException(
                $"El teléfono debe usar formato internacional E.164: + y entre {MinDigits} y {MaxDigits} dígitos.",
                nameof(value));
        }

        foreach (var character in digits)
        {
            if (character is < '0' or > '9')
            {
                throw new ArgumentException(
                    $"El teléfono debe usar formato internacional E.164: + y entre {MinDigits} y {MaxDigits} dígitos.",
                    nameof(value));
            }
        }

        return new PhoneNumber(normalized);
    }

    public bool Equals(PhoneNumber? other) =>
        other is not null && string.Equals(Value, other.Value, StringComparison.Ordinal);

    public override bool Equals(object? obj) => Equals(obj as PhoneNumber);

    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    public override string ToString() => Value;
}
