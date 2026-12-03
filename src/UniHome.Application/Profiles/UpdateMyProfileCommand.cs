namespace UniHome.Application.Profiles;

/// <summary>
/// Edición parcial del perfil propio. Los indicadores <see cref="HasFullName"/>
/// y <see cref="HasPhone"/> distinguen un campo omitido (no se modifica) de un
/// campo enviado explícitamente. Para el teléfono, un valor null lo elimina.
/// </summary>
public sealed record UpdateMyProfileCommand(
    bool HasFullName,
    string? FullName,
    bool HasPhone,
    string? Phone);
