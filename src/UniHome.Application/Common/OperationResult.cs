namespace UniHome.Application.Common;

public enum OperationStatus
{
    Success,
    ValidationFailed,
    NotFound,
    Forbidden,
    Conflict,
    Unprocessable,
    RateLimited
}

public sealed record OperationResult<T>(
    OperationStatus Status,
    T? Value,
    IReadOnlyDictionary<string, string[]> ValidationErrors)
{
    /// <summary>
    /// Código estable y legible por máquina para 409/422 (p. ej.
    /// <c>horario_ocupado</c>). Se publica como extensión <c>code</c> del
    /// ProblemDetails; nunca contiene datos personales.
    /// </summary>
    public string? ErrorCode { get; init; }

    public static OperationResult<T> Success(T value) =>
        new(OperationStatus.Success, value, EmptyErrors);

    public static OperationResult<T> ValidationFailed(
        IReadOnlyDictionary<string, string[]> errors) =>
        new(OperationStatus.ValidationFailed, default, errors);

    public static OperationResult<T> ValidationFailed(string field, string message) =>
        ValidationFailed(new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            [field] = [message]
        });

    public static OperationResult<T> NotFound() =>
        new(OperationStatus.NotFound, default, EmptyErrors);

    public static OperationResult<T> Forbidden() =>
        new(OperationStatus.Forbidden, default, EmptyErrors);

    public static OperationResult<T> Conflict() =>
        new(OperationStatus.Conflict, default, EmptyErrors);

    public static OperationResult<T> Conflict(string errorCode) =>
        new(OperationStatus.Conflict, default, EmptyErrors) { ErrorCode = errorCode };

    public static OperationResult<T> Unprocessable() =>
        new(OperationStatus.Unprocessable, default, EmptyErrors);

    public static OperationResult<T> Unprocessable(string errorCode) =>
        new(OperationStatus.Unprocessable, default, EmptyErrors) { ErrorCode = errorCode };

    public static OperationResult<T> RateLimited() =>
        new(OperationStatus.RateLimited, default, EmptyErrors);

    private static IReadOnlyDictionary<string, string[]> EmptyErrors { get; } =
        new Dictionary<string, string[]>(StringComparer.Ordinal);
}
