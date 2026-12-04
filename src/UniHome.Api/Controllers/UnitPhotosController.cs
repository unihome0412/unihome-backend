using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.OccupancyLinks.Abstractions;
using UniHome.Application.Reparaciones.Abstractions;
using UniHome.Application.Units.Abstractions;
using UniHome.Application.Units.Photos;
using UniHome.Domain.Accounts;
using UniHome.Domain.OccupancyLinks;
using UniHome.Domain.Properties;
using UniHome.Domain.Units;

namespace UniHome.Api.Controllers;

[ApiController]
[Route("api/v1/fotos")]
public sealed class UnitPhotosController : AuthenticatedControllerBase
{
    private readonly IUnitRepository _units;
    private readonly IUnitPhotoStorage _storage;
    private readonly IReparacionRepository _reparaciones;
    private readonly IOccupancyLinkRepository _links;
    private readonly IAccountRepository _accounts;

    public UnitPhotosController(
        IUnitRepository units,
        IUnitPhotoStorage storage,
        IReparacionRepository reparaciones,
        IOccupancyLinkRepository links,
        IAccountRepository accounts)
    {
        _units = units;
        _storage = storage;
        _reparaciones = reparaciones;
        _links = links;
        _accounts = accounts;
    }

    /// <summary>
    /// Entrega autorizada de una fotografía. Las unidades públicas pueden
    /// entregarse sin sesión; los borradores solo a su propietario. La URL de
    /// Cloudinary y las credenciales nunca salen del backend.
    /// </summary>
    [HttpGet("{photoRef}")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Read(
        string photoRef,
        CancellationToken cancellationToken)
    {
        if (!PhotoReference.TryDecode(photoRef, out var storageKey))
        {
            return CreateProblemResult(
                StatusCodes.Status404NotFound,
                "La fotografía no existe.");
        }

        var unit = await _units
            .FindByPhotoStorageKeyAsync(storageKey, cancellationToken)
            .ConfigureAwait(false);

        if (unit is not null)
        {
            return await ReadUnitPhotoAsync(unit, storageKey, cancellationToken).ConfigureAwait(false);
        }

        var reparacion = await _reparaciones
            .FindByPhotoStorageKeyAsync(storageKey, cancellationToken)
            .ConfigureAwait(false);

        if (reparacion is not null)
        {
            return await ReadReparacionPhotoAsync(reparacion.UnitId, storageKey, cancellationToken)
                .ConfigureAwait(false);
        }

        return CreateProblemResult(
            StatusCodes.Status404NotFound,
            "La fotografía no existe.");
    }

    private async Task<IActionResult> ReadUnitPhotoAsync(
        Unit unit,
        string storageKey,
        CancellationToken cancellationToken)
    {
        var isPublic = unit.PublicationState == PublicationState.Aprobada &&
                       unit.Availability == UnitAvailability.Disponible;

        if (isPublic)
        {
            // Una cuenta suspendida/eliminada saca sus unidades del contenido
            // público; la foto no debe seguir siendo una excepción anónima.
            var owner = await _accounts
                .FindAccessStateAsync(unit.OwnerAccountId, cancellationToken)
                .ConfigureAwait(false);

            if (owner is null || owner.Status != AccountStatus.Active)
            {
                return CreateProblemResult(
                    StatusCodes.Status404NotFound,
                    "La fotografía no existe.");
            }
        }

        if (!isPublic)
        {
            if (!TryGetAccountId(out var accountId))
            {
                return CreateProblemResult(
                    StatusCodes.Status401Unauthorized,
                    "La sesión no es válida.");
            }

            if (unit.OwnerAccountId != accountId)
            {
                return CreateProblemResult(
                    StatusCodes.Status404NotFound,
                    "La fotografía no existe.");
            }
        }

        var photo = await _storage
            .ReadAsync(storageKey, cancellationToken)
            .ConfigureAwait(false);

        if (photo is null)
        {
            return CreateProblemResult(
                StatusCodes.Status404NotFound,
                "La fotografía no existe.");
        }

        Response.Headers.CacheControl = isPublic
            ? "public, max-age=300"
            : "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";

        return File(photo.Content, photo.ContentType, enableRangeProcessing: false);
    }

    /// <summary>
    /// Las fotos de reparaciones nunca son públicas: solo el titular de la
    /// unidad o un inquilino con vínculo activo pueden descargarlas, igual que
    /// crear el reporte (<c>CreateReparacionService.HasUnitAccessAsync</c>).
    /// </summary>
    private async Task<IActionResult> ReadReparacionPhotoAsync(
        Guid unitId,
        string storageKey,
        CancellationToken cancellationToken)
    {
        if (!TryGetAccountId(out var accountId))
        {
            return CreateProblemResult(
                StatusCodes.Status401Unauthorized,
                "La sesión no es válida.");
        }

        var unit = await _units.FindByIdAsync(unitId, cancellationToken).ConfigureAwait(false);

        if (unit is null)
        {
            return CreateProblemResult(
                StatusCodes.Status404NotFound,
                "La fotografía no existe.");
        }

        var isOwner = unit.OwnerAccountId == accountId;
        var hasActiveLink = !isOwner && await _links
            .FindAsync(accountId, unitId, cancellationToken)
            .ConfigureAwait(false) is { Status: OccupancyStatus.Activo };

        if (!isOwner && !hasActiveLink)
        {
            return CreateProblemResult(
                StatusCodes.Status404NotFound,
                "La fotografía no existe.");
        }

        var photo = await _storage
            .ReadAsync(storageKey, cancellationToken)
            .ConfigureAwait(false);

        if (photo is null)
        {
            return CreateProblemResult(
                StatusCodes.Status404NotFound,
                "La fotografía no existe.");
        }

        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";

        return File(photo.Content, photo.ContentType, enableRangeProcessing: false);
    }
}
