using UniHome.Api.Contracts.Exploration;
using UniHome.Application.Ai;
using UniHome.Application.Ai.Abstractions;
using UniHome.Domain.Properties;
using UniHome.Domain.Units;

namespace UniHome.Api.Contracts.Ai;

public sealed record BusquedaIaRequest(
    string? Consulta,
    Guid? UniversidadId = null,
    int? Page = null,
    int? PageSize = null);

public sealed record FiltrosIaAplicadosResponse(
    Guid UniversidadId,
    string UniversidadNombre,
    decimal? DistanciaMaxKm,
    decimal? PrecioMaxMxn,
    bool? SoloIndividual,
    ForWhom? ParaQuien)
{
    public static FiltrosIaAplicadosResponse FromView(AiAppliedFiltersView view) =>
        new(
            view.UniversidadId,
            view.UniversidadNombre,
            view.DistanciaMaxKm,
            view.PrecioMaxMxn,
            view.SoloIndividual,
            view.ParaQuien);
}

public sealed record BusquedaIaResponse(
    string Resumen,
    FiltrosIaAplicadosResponse FiltrosAplicados,
    IReadOnlyList<UnidadTarjetaResponse> Resultados,
    long Total)
{
    public static BusquedaIaResponse FromView(AiSearchView view) =>
        new(
            view.Resumen,
            FiltrosIaAplicadosResponse.FromView(view.FiltrosAplicados),
            view.Resultados.Select(UnidadTarjetaResponse.FromView).ToArray(),
            view.Total);
}

public sealed record RedaccionEspacioRequest(
    PropertyType TipoPropiedad = PropertyType.Casa,
    string? Colonia = null,
    Guid? UniversidadId = null,
    string? NotasZona = null,
    string? NotasReglas = null);

public sealed record RedaccionEspacioResponse(
    string InformacionZona,
    string ReglasConvivencia)
{
    public static RedaccionEspacioResponse FromSuggestion(ListingDraftSuggestion suggestion) =>
        new(suggestion.ZoneInfo, suggestion.Rules);
}
