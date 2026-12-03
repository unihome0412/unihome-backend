using System.Text.Json.Serialization;

namespace UniHome.Api.Contracts.Profiles;

/// <summary>
/// EP-M02 (PATCH /perfil/mi-perfil): edición parcial del perfil propio.
/// Un campo omitido conserva su valor; <c>telefono: null</c> elimina el
/// teléfono y <c>nombreCompleto: null</c> no es válido porque el nombre es
/// obligatorio. El cuerpo nunca acepta un identificador de cuenta: el titular
/// se obtiene exclusivamente del JWT.
/// </summary>
public sealed class ActualizarMiPerfilRequest
{
    private string? _nombreCompleto;
    private bool _nombreCompletoSpecified;
    private string? _telefono;
    private bool _telefonoSpecified;

    /// <summary>Nombre completo nuevo. Si se omite, no cambia.</summary>
    [JsonPropertyName("nombreCompleto")]
    public string? NombreCompleto
    {
        get => _nombreCompleto;
        set
        {
            _nombreCompleto = value;
            _nombreCompletoSpecified = true;
        }
    }

    /// <summary>
    /// Teléfono internacional E.164. Si se omite, no cambia; null lo elimina.
    /// </summary>
    [JsonPropertyName("telefono")]
    public string? Telefono
    {
        get => _telefono;
        set
        {
            _telefono = value;
            _telefonoSpecified = true;
        }
    }

    [JsonIgnore]
    public bool NombreCompletoSpecified => _nombreCompletoSpecified;

    [JsonIgnore]
    public bool TelefonoSpecified => _telefonoSpecified;
}
