namespace UniHome.Api.Contracts.Devices;

/// <summary>Body de <c>POST /api/v1/dispositivos/push-token</c>.</summary>
public sealed record RegistrarPushTokenRequest(string? Token, string? Plataforma);

/// <summary>Body de <c>DELETE /api/v1/dispositivos/push-token</c>.</summary>
public sealed record EliminarPushTokenRequest(string? Token);
