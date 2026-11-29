using MongoDB.Bson;
using UniHome.Application.Identity.Exceptions;
using UniHome.Application.Identity.Sessions;
using UniHome.Domain.Accounts;

namespace UniHome.Infrastructure.Persistence.Mongo;

/// <summary>
/// Mapea las proyecciones mínimas de autorización y falla cerrado si el
/// documento no contiene los campos de seguridad esperados o tienen un tipo
/// distinto. Se usa en el camino de lectura por <c>_id</c> que no ejecuta
/// <c>listIndexes</c>: un esquema incompatible no puede degradar a "sesión no
/// revocada".
/// </summary>
internal static class MongoAccessStateMapper
{
    private const string IdField = "_id";
    private const string SessionAccountIdField = "cuentaId";
    private const string SessionExpiresAtField = "expiraEnUtc";
    private const string SessionRevokedAtField = "revocadaEnUtc";
    private const string AccountStatusField = "estado";
    private const string AccountEmailConfirmedField = "correoConfirmado";

    public static SessionAccessState ToSessionAccessState(BsonDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (!TryGetString(document, IdField, out var id) ||
            !TryGetString(document, SessionAccountIdField, out var accountId) ||
            !TryGetDateTime(document, SessionExpiresAtField, out var expiresAt) ||
            !document.Contains(SessionRevokedAtField))
        {
            throw new StorageUnavailableException();
        }

        if (!Guid.TryParseExact(id, "N", out var sessionId) ||
            !Guid.TryParseExact(accountId, "N", out var accountGuid))
        {
            throw new StorageUnavailableException();
        }

        var revokedValue = document[SessionRevokedAtField];
        DateTimeOffset? revokedAt;

        if (revokedValue.BsonType == BsonType.Null)
        {
            revokedAt = null;
        }
        else if (revokedValue.BsonType == BsonType.DateTime)
        {
            revokedAt = ToDateTimeOffset(revokedValue.AsBsonDateTime.ToUniversalTime());
        }
        else
        {
            throw new StorageUnavailableException();
        }

        return new SessionAccessState(
            sessionId,
            accountGuid,
            ToDateTimeOffset(expiresAt),
            revokedAt);
    }

    public static AccountAccessState ToAccountAccessState(BsonDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (!TryGetString(document, IdField, out var id) ||
            !TryGetString(document, AccountStatusField, out var status) ||
            !document.TryGetValue(AccountEmailConfirmedField, out var confirmed) ||
            confirmed.BsonType != BsonType.Boolean ||
            !Guid.TryParseExact(id, "N", out var accountId) ||
            !Enum.TryParse<AccountStatus>(status, ignoreCase: false, out var accountStatus))
        {
            throw new StorageUnavailableException();
        }

        return new AccountAccessState(
            accountId,
            accountStatus,
            confirmed.AsBoolean);
    }

    private static bool TryGetString(
        BsonDocument document,
        string field,
        out string value)
    {
        if (document.TryGetValue(field, out var element) && element.BsonType == BsonType.String)
        {
            value = element.AsString;
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static bool TryGetDateTime(
        BsonDocument document,
        string field,
        out DateTime value)
    {
        if (document.TryGetValue(field, out var element) && element.BsonType == BsonType.DateTime)
        {
            value = element.AsBsonDateTime.ToUniversalTime();
            return true;
        }

        value = default;
        return false;
    }

    private static DateTimeOffset ToDateTimeOffset(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
