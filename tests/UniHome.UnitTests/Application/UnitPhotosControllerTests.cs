using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using UniHome.Api.Controllers;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Identity.Sessions;
using UniHome.Application.OccupancyLinks.Abstractions;
using UniHome.Application.Reparaciones.Abstractions;
using UniHome.Application.Units.Abstractions;
using UniHome.Application.Units.Photos;
using UniHome.Domain.Accounts;
using UniHome.Domain.OccupancyLinks;
using UniHome.Domain.Properties;
using UniHome.Domain.Reparaciones;
using UniHome.Domain.Units;

namespace UniHome.UnitTests.Application;

/// <summary>
/// Prueba unitaria directa del controlador que sirve fotos. La integración sigue
/// cubriendo la ruta HTTP completa; aquí se fijan las decisiones de autorización
/// y caché que antes solo se verificaban de punta a punta.
/// </summary>
public sealed class UnitPhotosControllerTests
{
    private static readonly Guid OwnerId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid OtherId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private const string StorageKey = "test-photo-key";

    [Fact]
    public async Task FotoPublica_SinSesion_SeEntregaConCachePublicaYNosniff()
    {
        var storage = new FakePhotoStorage(StorageKey);
        var controller = CreateController(
            storage,
            PublicUnit(OwnerId),
            new FakeAccountRepository(AccountStatus.Active),
            accountId: null,
            photoRef: PhotoReference.Encode(StorageKey));

        var result = await controller.Read(PhotoReference.Encode(StorageKey), CancellationToken.None);

        var file = Assert.IsType<FileStreamResult>(result);
        using var memory = new MemoryStream();
        await file.FileStream.CopyToAsync(memory);
        Assert.Equal([1, 2, 3], memory.ToArray());
        Assert.Contains(
            "public",
            controller.Response.Headers.CacheControl.ToString(),
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal("nosniff", controller.Response.Headers.XContentTypeOptions.ToString());
        Assert.Equal(1, storage.ReadCalls);
    }

    [Fact]
    public async Task FotoDeBorrador_SinSesion_DebeResponder401SinLeerElBinario()
    {
        var storage = new FakePhotoStorage(StorageKey);
        var controller = CreateController(
            storage,
            DraftUnit(OwnerId),
            new FakeAccountRepository(AccountStatus.Active),
            accountId: null,
            photoRef: PhotoReference.Encode(StorageKey));

        var result = await controller.Read(PhotoReference.Encode(StorageKey), CancellationToken.None);

        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status401Unauthorized, problem.StatusCode);
        Assert.Equal(0, storage.ReadCalls);
    }

    [Fact]
    public async Task FotoDeBorrador_DeOtroUsuario_DebeResponder404SinLeerElBinario()
    {
        var storage = new FakePhotoStorage(StorageKey);
        var controller = CreateController(
            storage,
            DraftUnit(OwnerId),
            new FakeAccountRepository(AccountStatus.Active),
            accountId: OtherId,
            photoRef: PhotoReference.Encode(StorageKey));

        var result = await controller.Read(PhotoReference.Encode(StorageKey), CancellationToken.None);

        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status404NotFound, problem.StatusCode);
        Assert.Equal(0, storage.ReadCalls);
    }

    [Fact]
    public async Task FotoDeBorrador_DelPropietario_SeEntregaConCachePrivada()
    {
        var storage = new FakePhotoStorage(StorageKey);
        var controller = CreateController(
            storage,
            DraftUnit(OwnerId),
            new FakeAccountRepository(AccountStatus.Active),
            accountId: OwnerId,
            photoRef: PhotoReference.Encode(StorageKey));

        var result = await controller.Read(PhotoReference.Encode(StorageKey), CancellationToken.None);

        Assert.IsType<FileStreamResult>(result);
        Assert.Contains(
            "no-store",
            controller.Response.Headers.CacheControl.ToString(),
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, storage.ReadCalls);
    }

    [Fact]
    public async Task FotoPublica_DePropietarioSuspendido_DebeOcultarseComo404()
    {
        var storage = new FakePhotoStorage(StorageKey);
        var controller = CreateController(
            storage,
            PublicUnit(OwnerId),
            new FakeAccountRepository(AccountStatus.Suspended),
            accountId: null,
            photoRef: PhotoReference.Encode(StorageKey));

        var result = await controller.Read(PhotoReference.Encode(StorageKey), CancellationToken.None);

        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status404NotFound, problem.StatusCode);
        Assert.Equal(0, storage.ReadCalls);
    }

    [Fact]
    public async Task ReferenciaInvalida_DebeResponder404SinConsultarRepositorios()
    {
        var storage = new FakePhotoStorage(StorageKey);
        var units = new FakeUnitRepository(null);
        var controller = CreateController(
            storage,
            units,
            new FakeAccountRepository(AccountStatus.Active),
            accountId: null,
            photoRef: "no-es-base64-###");

        var result = await controller.Read("no-es-base64-###", CancellationToken.None);

        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status404NotFound, problem.StatusCode);
        Assert.Equal(0, units.FindByPhotoCalls);
        Assert.Equal(0, storage.ReadCalls);
    }

    [Fact]
    public async Task FotoInexistente_EnUnidadExistente_DebeResponder404()
    {
        var storage = new FakePhotoStorage("otra-clave");
        var controller = CreateController(
            storage,
            PublicUnit(OwnerId),
            new FakeAccountRepository(AccountStatus.Active),
            accountId: null,
            photoRef: PhotoReference.Encode(StorageKey));

        var result = await controller.Read(PhotoReference.Encode(StorageKey), CancellationToken.None);

        var problem = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status404NotFound, problem.StatusCode);
        Assert.Equal(1, storage.ReadCalls);
    }

    private static UnitPhotosController CreateController(
        FakePhotoStorage storage,
        Unit unit,
        FakeAccountRepository accounts,
        Guid? accountId,
        string photoRef) =>
        CreateController(storage, new FakeUnitRepository(unit), accounts, accountId, photoRef);

    private static UnitPhotosController CreateController(
        FakePhotoStorage storage,
        FakeUnitRepository units,
        FakeAccountRepository accounts,
        Guid? accountId,
        string photoRef)
    {
        var context = new DefaultHttpContext();

        if (accountId is not null)
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("sub", accountId.Value.ToString("N"))],
                authenticationType: "Test"));
        }

        return new UnitPhotosController(
            units,
            storage,
            new FakeReparacionRepository(),
            new FakeOccupancyLinkRepository(),
            accounts)
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };
    }

    private static Unit PublicUnit(Guid ownerId) =>
        CreateUnit(ownerId, PublicationState.Aprobada, UnitAvailability.Disponible);

    private static Unit DraftUnit(Guid ownerId) =>
        CreateUnit(ownerId, PublicationState.Borrador, UnitAvailability.Disponible);

    private static Unit CreateUnit(
        Guid ownerId,
        PublicationState state,
        UnitAvailability availability)
    {
        var now = DateTimeOffset.UtcNow;

        return Unit.Restore(
            Guid.NewGuid(),
            Guid.NewGuid(),
            ownerId,
            Guid.NewGuid(),
            UnitType.Habitacion,
            Occupancy.Individual,
            1,
            3500m,
            14m,
            ForWhom.Mixto,
            BathroomType.Privado,
            FurnitureType.Amueblado,
            ["Cama"],
            null,
            "Zona",
            "Reglas",
            [],
            [new UnitPhoto(StorageKey, "image/png", 3, "hash", 0, true, now)],
            state,
            now,
            availability);
    }

    private sealed class FakePhotoStorage : IUnitPhotoStorage
    {
        private readonly string? _availableKey;

        public FakePhotoStorage(string? availableKey)
        {
            _availableKey = availableKey;
        }

        public int ReadCalls { get; private set; }

        public Task<StoredUnitPhoto> SaveAsync(
            Stream content,
            string contentType,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task DeleteAsync(
            string storageKey,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<UnitPhotoContent?> ReadAsync(
            string storageKey,
            CancellationToken cancellationToken = default)
        {
            ReadCalls++;

            return Task.FromResult<UnitPhotoContent?>(
                storageKey == _availableKey
                    ? new UnitPhotoContent(
                        new MemoryStream([1, 2, 3], writable: false),
                        "image/png",
                        3)
                    : null);
        }

        public string GetReadUrl(string storageKey) =>
            throw new NotSupportedException();
    }

    private sealed class FakeUnitRepository : IUnitRepository
    {
        private readonly Unit? _unit;

        public FakeUnitRepository(Unit? unit)
        {
            _unit = unit;
        }

        public int FindByPhotoCalls { get; private set; }

        public Task<Unit?> FindByPhotoStorageKeyAsync(
            string storageKey,
            CancellationToken cancellationToken = default)
        {
            FindByPhotoCalls++;
            return Task.FromResult(
                _unit?.Photos.Any(photo => photo.StorageKey == storageKey) == true
                    ? _unit
                    : null);
        }

        public Task AddAsync(Unit unit, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Unit?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Unit?> FindFirstOwnedAsync(
            Guid ownerAccountId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Unit>> ListByOwnerAsync(
            Guid ownerAccountId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> TryTransitionPublicationStateAsync(
            Guid id,
            Guid ownerAccountId,
            PublicationState expected,
            PublicationState next,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> TrySubmitForReviewAsync(
            Guid id,
            Guid ownerAccountId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Unit>> FindByIdsAsync(
            IReadOnlyCollection<Guid> ids,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Unit>> ListPublicCandidatesAsync(
            Guid universityId,
            decimal? maxPriceMxn,
            bool onlyIndividual,
            ForWhom? forWhom,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> UpdateServicesAsync(
            Guid id,
            Guid propertyId,
            IReadOnlyList<ServiceCharge> services,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> UpdateZoneRulesAsync(
            Guid id,
            Guid propertyId,
            string? zoneInfo,
            string? rules,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> TryAppendPhotosAsync(
            Guid id,
            Guid propertyId,
            int expectedPhotoCount,
            IReadOnlyList<UnitPhoto> photos,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> UpdateAvailabilityAsync(
            Guid id,
            Guid propertyId,
            UnitAvailability availability,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int?> TryReserveSlotAsync(
            Guid id,
            Guid propertyId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> ReleaseSlotAsync(
            Guid id,
            Guid propertyId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeReparacionRepository : IReparacionRepository
    {
        public Task AddAsync(Reparacion reparacion, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Reparacion?> FindByIdAsync(
            Guid id,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Reparacion>> ListByUnitAsync(
            Guid unitId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task SaveAsync(Reparacion reparacion, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Reparacion?> FindByPhotoStorageKeyAsync(
            string storageKey,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<Reparacion?>(null);
    }

    private sealed class FakeOccupancyLinkRepository : IOccupancyLinkRepository
    {
        public Task<OccupancyLink?> FindAsync(
            Guid tenantAccountId,
            Guid unitId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<OccupancyLink?>(null);

        public Task<bool> TryActivateAsync(
            OccupancyLink link,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> TryEndActiveAsync(
            Guid tenantAccountId,
            Guid unitId,
            OccupancyEndReason reason,
            DateTimeOffset endedAt,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> HasActiveLinkAsync(
            Guid tenantAccountId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<OccupancyLink>> ListActiveByUnitAsync(
            Guid unitId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<OccupancyLink>> ListActiveByTenantAsync(
            Guid tenantAccountId,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeAccountRepository : IAccountRepository
    {
        private readonly AccountStatus _status;

        public FakeAccountRepository(AccountStatus status)
        {
            _status = status;
        }

        public Task<AccountAccessState?> FindAccessStateAsync(
            Guid id,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<AccountAccessState?>(
                new AccountAccessState(id, _status, IsEmailConfirmed: true));

        public Task AddAsync(Account account, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Account?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<Account?> FindByEmailAsync(
            EmailAddress email,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task UpdateAsync(Account account, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<bool> TryChangePasswordAsync(
            Guid accountId,
            string expectedPasswordHash,
            string newPasswordHash,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Account>> SearchAsync(
            string? query,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlySet<Guid>> ListBlockedIdsAsync(
            IReadOnlyCollection<Guid> accountIds,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
