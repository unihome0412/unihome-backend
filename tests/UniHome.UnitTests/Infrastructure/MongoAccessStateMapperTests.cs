using MongoDB.Bson;
using UniHome.Application.Identity.Exceptions;
using UniHome.Domain.Accounts;
using UniHome.Infrastructure.Persistence.Mongo;
using UniHome.Infrastructure.Persistence.Mongo.Accounts;
using UniHome.Infrastructure.Persistence.Mongo.Sessions;

namespace UniHome.UnitTests.Infrastructure;

/// <summary>
/// El camino de autorización por _id omite listIndexes; estos campos son el
/// contrato mínimo que impide que un esquema incompatible se interprete como
/// sesión no revocada o cuenta habilitada.
/// </summary>
public sealed class MongoAccessStateMapperTests
{
    private static readonly Guid SessionId = Guid.NewGuid();
    private static readonly Guid AccountId = Guid.NewGuid();
    private static readonly DateTime ExpiresAt =
        new(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime RevokedAt =
        new(2026, 1, 15, 11, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void SesionSinRevocar_MapeaEstadoValido()
    {
        var document = SessionDocument(
            revokedAt: BsonNull.Value);

        var state = MongoAccessStateMapper.ToSessionAccessState(document);

        Assert.Equal(SessionId, state.SessionId);
        Assert.Equal(AccountId, state.AccountId);
        Assert.Equal(new DateTimeOffset(ExpiresAt), state.ExpiresAt);
        Assert.Null(state.RevokedAt);
    }

    [Fact]
    public void SesionRevocada_MapeaRevokedAt()
    {
        var document = SessionDocument(
            revokedAt: new BsonDateTime(RevokedAt));

        var state = MongoAccessStateMapper.ToSessionAccessState(document);

        Assert.Equal(new DateTimeOffset(RevokedAt), state.RevokedAt);
    }

    [Fact]
    public void SesionSinCampoRevocadaEnUtc_FallaCerrado()
    {
        var document = SessionDocument(revokedAt: BsonNull.Value);
        document.Remove("revocadaEnUtc");

        Assert.Throws<StorageUnavailableException>(
            () => MongoAccessStateMapper.ToSessionAccessState(document));
    }

    [Fact]
    public void SesionConRevocadaEnUtcDeTipoInvalido_FallaCerrado()
    {
        var document = SessionDocument(
            revokedAt: new BsonString("no-es-fecha"));

        Assert.Throws<StorageUnavailableException>(
            () => MongoAccessStateMapper.ToSessionAccessState(document));
    }

    [Theory]
    [InlineData("cuentaId")]
    [InlineData("expiraEnUtc")]
    public void SesionSinCampoObligatorio_FallaCerrado(string field)
    {
        var document = SessionDocument(revokedAt: BsonNull.Value);
        document.Remove(field);

        Assert.Throws<StorageUnavailableException>(
            () => MongoAccessStateMapper.ToSessionAccessState(document));
    }

    [Fact]
    public void CuentaActivaConfirmada_MapeaEstadoValido()
    {
        var document = AccountDocument("Active", true);

        var state = MongoAccessStateMapper.ToAccountAccessState(document);

        Assert.Equal(AccountId, state.AccountId);
        Assert.Equal(AccountStatus.Active, state.Status);
        Assert.True(state.IsEmailConfirmed);
    }

    [Fact]
    public void CuentaSinCorreoConfirmado_FallaCerrado()
    {
        var document = AccountDocument("Active", true);
        document.Remove("correoConfirmado");

        Assert.Throws<StorageUnavailableException>(
            () => MongoAccessStateMapper.ToAccountAccessState(document));
    }

    [Theory]
    [InlineData("Inactive")]
    [InlineData("")]
    public void CuentaConEstadoDesconocido_FallaCerrado(string status)
    {
        var document = AccountDocument(status, true);

        Assert.Throws<StorageUnavailableException>(
            () => MongoAccessStateMapper.ToAccountAccessState(document));
    }

    [Fact]
    public void DocumentoDeSesionSerializado_CoincideConElContratoDelMapper()
    {
        var document = new RefreshSessionDocument
        {
            Id = SessionId.ToString("N"),
            AccountId = AccountId.ToString("N"),
            ExpiresAtUtc = ExpiresAt,
            RevokedAtUtc = null
        }.ToBsonDocument();

        var state = MongoAccessStateMapper.ToSessionAccessState(document);

        Assert.Equal(SessionId, state.SessionId);
        Assert.Equal(AccountId, state.AccountId);
        Assert.Null(state.RevokedAt);
    }

    [Fact]
    public void DocumentoDeCuentaSerializado_CoincideConElContratoDelMapper()
    {
        var document = new AccountDocument
        {
            Id = AccountId.ToString("N"),
            Status = AccountStatus.Suspended.ToString(),
            EmailConfirmed = true
        }.ToBsonDocument();

        var state = MongoAccessStateMapper.ToAccountAccessState(document);

        Assert.Equal(AccountId, state.AccountId);
        Assert.Equal(AccountStatus.Suspended, state.Status);
        Assert.True(state.IsEmailConfirmed);
    }

    private static BsonDocument SessionDocument(BsonValue revokedAt) =>
        new()
        {
            ["_id"] = SessionId.ToString("N"),
            ["cuentaId"] = AccountId.ToString("N"),
            ["expiraEnUtc"] = new BsonDateTime(ExpiresAt),
            ["revocadaEnUtc"] = revokedAt
        };

    private static BsonDocument AccountDocument(string status, bool confirmed) =>
        new()
        {
            ["_id"] = AccountId.ToString("N"),
            ["estado"] = status,
            ["correoConfirmado"] = confirmed
        };
}
