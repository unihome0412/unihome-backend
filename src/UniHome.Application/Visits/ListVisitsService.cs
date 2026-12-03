using UniHome.Application.Visits.Abstractions;

namespace UniHome.Application.Visits;

/// <summary>
/// EP-M15 (<c>GET /visitas?rol=</c>): visitas de la cuenta como estudiante o
/// como arrendador, más recientes primero, paginadas con cursor. El filtro por
/// cuenta sale del JWT; nunca del cliente.
/// </summary>
public sealed class ListVisitsService
{
    public const int DefaultLimit = 20;
    public const int MaxLimit = 50;

    private readonly IVisitRequestRepository _visits;
    private readonly VisitViewAssembler _views;

    public ListVisitsService(IVisitRequestRepository visits, VisitViewAssembler views)
    {
        _visits = visits;
        _views = views;
    }

    public async Task<VisitPage> ListAsync(
        Guid accountId,
        VisitListRole role,
        VisitCursor? after,
        int? limit,
        CancellationToken cancellationToken = default)
    {
        var size = Math.Clamp(limit ?? DefaultLimit, 1, MaxLimit);

        // Se pide uno de más para saber si hay página siguiente sin otra consulta.
        var visits = await _visits
            .ListAsync(accountId, role, after, size + 1, cancellationToken)
            .ConfigureAwait(false);

        var page = visits.Take(size).ToArray();
        var next = visits.Count > size
            ? new VisitCursor(page[^1].CreatedAt, page[^1].Id)
            : null;

        var items = await _views.BuildAsync(accountId, page, cancellationToken).ConfigureAwait(false);
        return new VisitPage(items, next);
    }
}
