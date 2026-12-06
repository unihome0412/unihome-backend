using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkiaSharp;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Universities.Abstractions;
using UniHome.Application.Verification.Abstractions;
using UniHome.Domain.Accounts;
using UniHome.Domain.Properties;
using UniHome.Domain.Publications;
using UniHome.Domain.Units;
using UniHome.Domain.Universities;
using UniHome.Domain.Verification;

namespace UniHome.IntegrationTests;

public sealed class VerificationAutoDecisionEndpointTests
{
    private sealed class ControllableClock : ISystemClock
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
    }

    private sealed class AutoDecisionApiFactory : UniHomeApiFactory
    {
        public ControllableClock Clock { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);

            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Verification:AutoDecision:Enabled"] = "true",
                    ["Verification:AutoDecision:FallbackTimeoutSeconds"] = "180",
                    ["Verification:AutoDecision:PollIntervalSeconds"] = "300",
                    ["Verification:AutoDecision:RejectOnSuspiciousSignals"] = "true"
                });
            });

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<ISystemClock>();
                services.AddSingleton<ISystemClock>(Clock);
            });
        }
    }

    [Fact]
    public async Task EnvioConMlLimpio_ApruebaYPublicaUnidadInmediatamenteConPerfilVerificado()
    {
        using var factory = new AutoDecisionApiFactory();
        var (account, client) = await CreateApplicantAsync(factory);
        using var clientScope = client;
        var universityId = await SeedFirstPublicationAsync(factory, account);

        factory.DocumentAnalyzer.ResultFactory = _ => new DocumentAnalysisResult(
            "Ana Pérez López",
            EstadoAnalisisDocumento.Completado,
            EstadoAnalisisDocumento.Completado,
            EditionDetected: false,
            EditionSignals: [],
            ElaAvailable: true,
            MetadataAvailable: true,
            UnavailableDetail: null);

        using var ine = await UploadAsync(client, "mi-expediente/ine", CreatePng(120, 80), "ine.png");
        Assert.Equal(HttpStatusCode.OK, ine.StatusCode);

        using var proof = await UploadAsync(client, "mi-expediente/comprobante", CreatePng(130, 90), "comprobante.png");
        Assert.Equal(HttpStatusCode.OK, proof.StatusCode);

        using var submit = await client.PostAsync("/api/v1/publicaciones/primera/enviar", null);
        Assert.Equal(HttpStatusCode.OK, submit.StatusCode);
        using var submitDoc = JsonDocument.Parse(await submit.Content.ReadAsStringAsync());
        Assert.Equal("Aprobada", submitDoc.RootElement.GetProperty("estado").GetString());

        using var expediente = await client.GetAsync("/api/v1/expedientes/mi-expediente");
        Assert.Equal(HttpStatusCode.OK, expediente.StatusCode);
        using var expDoc = JsonDocument.Parse(await expediente.Content.ReadAsStringAsync());
        Assert.Equal("Aprobado", expDoc.RootElement.GetProperty("estado").GetString());
        Assert.False(expDoc.RootElement.GetProperty("decisionPendiente").GetBoolean());

        using var profile = await client.GetAsync("/api/v1/perfil/mi-perfil");
        Assert.Equal(HttpStatusCode.OK, profile.StatusCode);
        using var profileDoc = JsonDocument.Parse(await profile.Content.ReadAsStringAsync());
        Assert.Equal("ConEspaciosPublicados", profileDoc.RootElement.GetProperty("etiquetaCuenta").GetString());
        Assert.Equal("Aprobada", profileDoc.RootElement.GetProperty("estadoPrimeraPublicacion").GetString());

        using var explore = await client.GetAsync($"/api/v1/exploracion/lista?universidadId={universityId}");
        Assert.Equal(HttpStatusCode.OK, explore.StatusCode);
        using var exploreDoc = JsonDocument.Parse(await explore.Content.ReadAsStringAsync());
        var unit = Assert.Single(exploreDoc.RootElement.EnumerateArray());
        Assert.True(unit.GetProperty("arrendadorVerificado").GetBoolean());
    }

    [Fact]
    public async Task EnvioConEdicionDetectada_RechazaConMotivoYPermiteReenviarHastaAprobar()
    {
        using var factory = new AutoDecisionApiFactory();
        var (account, client) = await CreateApplicantAsync(factory);
        using var clientScope = client;
        await SeedFirstPublicationAsync(factory, account);

        factory.DocumentAnalyzer.ResultFactory = type => new DocumentAnalysisResult(
            "Ana Pérez López",
            EstadoAnalisisDocumento.Completado,
            EstadoAnalisisDocumento.Completado,
            EditionDetected: type == TipoDocumentoVerificacion.Ine,
            EditionSignals: type == TipoDocumentoVerificacion.Ine
                ? ["Metadatos indican software de edición."]
                : [],
            ElaAvailable: true,
            MetadataAvailable: true,
            UnavailableDetail: null);

        using var ineEdited = await UploadAsync(client, "mi-expediente/ine", CreatePng(120, 80), "ine-edit.png");
        Assert.Equal(HttpStatusCode.OK, ineEdited.StatusCode);
        using var proof = await UploadAsync(client, "mi-expediente/comprobante", CreatePng(130, 90), "comprobante.png");
        Assert.Equal(HttpStatusCode.OK, proof.StatusCode);

        using var submit = await client.PostAsync("/api/v1/publicaciones/primera/enviar", null);
        Assert.Equal(HttpStatusCode.OK, submit.StatusCode);

        using var rejected = await client.GetAsync("/api/v1/expedientes/mi-expediente");
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        using var rejDoc = JsonDocument.Parse(await rejected.Content.ReadAsStringAsync());
        Assert.Equal("Rechazado", rejDoc.RootElement.GetProperty("estado").GetString());
        var reason = rejDoc.RootElement.GetProperty("decision").GetProperty("motivo").GetString();
        Assert.False(string.IsNullOrWhiteSpace(reason));
        Assert.Contains("edición", reason!, StringComparison.OrdinalIgnoreCase);

        // El arrendador vuelve a subir una INE original limpia.
        factory.DocumentAnalyzer.ResultFactory = _ => new DocumentAnalysisResult(
            "Ana Pérez López",
            EstadoAnalisisDocumento.Completado,
            EstadoAnalisisDocumento.Completado,
            EditionDetected: false,
            EditionSignals: [],
            ElaAvailable: true,
            MetadataAvailable: true,
            UnavailableDetail: null);

        factory.Clock.UtcNow = factory.Clock.UtcNow.AddSeconds(5);
        using var ineClean = await UploadAsync(client, "mi-expediente/ine", CreatePng(140, 95), "ine-limpia.png");
        Assert.Equal(HttpStatusCode.OK, ineClean.StatusCode);

        using var submitAgain = await client.PostAsync("/api/v1/publicaciones/primera/enviar", null);
        Assert.Equal(HttpStatusCode.OK, submitAgain.StatusCode);
        using var approved = await client.GetAsync("/api/v1/expedientes/mi-expediente");
        using var appDoc = JsonDocument.Parse(await approved.Content.ReadAsStringAsync());
        Assert.Equal("Aprobado", appDoc.RootElement.GetProperty("estado").GetString());
    }

    [Fact]
    public async Task AnalisisInconcluso_TrasTresMinutosSiguePendienteSinEvidenciaSuficiente()
    {
        using var factory = new AutoDecisionApiFactory();
        var (account, client) = await CreateApplicantAsync(factory);
        using var clientScope = client;
        var universityId = await SeedFirstPublicationAsync(factory, account);

        factory.DocumentAnalyzer.ResultFactory = _ => new DocumentAnalysisResult(
            DetectedName: null,
            EstadoAnalisisDocumento.NoDisponible,
            EstadoAnalisisDocumento.NoDisponible,
            EditionDetected: false,
            EditionSignals: [],
            ElaAvailable: false,
            MetadataAvailable: false,
            UnavailableDetail: "OCR no disponible.");

        using var ine = await UploadAsync(client, "mi-expediente/ine", CreatePng(120, 80), "ine.png");
        Assert.Equal(HttpStatusCode.OK, ine.StatusCode);
        using var proof = await UploadAsync(client, "mi-expediente/comprobante", CreatePng(130, 90), "comprobante.png");
        Assert.Equal(HttpStatusCode.OK, proof.StatusCode);

        using var submit = await client.PostAsync("/api/v1/publicaciones/primera/enviar", null);
        Assert.Equal(HttpStatusCode.OK, submit.StatusCode);

        // A los 2 minutos 59 segundos sigue EnRevision.
        factory.Clock.UtcNow = factory.Clock.UtcNow.AddSeconds(179);
        using var before = await client.GetAsync("/api/v1/expedientes/mi-expediente");
        using var beforeDoc = JsonDocument.Parse(await before.Content.ReadAsStringAsync());
        Assert.Equal("EnRevision", beforeDoc.RootElement.GetProperty("estado").GetString());
        Assert.True(beforeDoc.RootElement.GetProperty("decisionPendiente").GetBoolean());

        // Al cumplirse los 3 minutos exactos, el OCR no disponible no es
        // evidencia suficiente: el expediente sigue pendiente de revisión humana.
        factory.Clock.UtcNow = factory.Clock.UtcNow.AddSeconds(2);
        using var after = await client.GetAsync("/api/v1/expedientes/mi-expediente");
        using var afterDoc = JsonDocument.Parse(await after.Content.ReadAsStringAsync());
        Assert.Equal("EnRevision", afterDoc.RootElement.GetProperty("estado").GetString());
        Assert.True(afterDoc.RootElement.GetProperty("decisionPendiente").GetBoolean());

        using var explore = await client.GetAsync($"/api/v1/exploracion/lista?universidadId={universityId}");
        using var exploreDoc = JsonDocument.Parse(await explore.Content.ReadAsStringAsync());
        Assert.Empty(exploreDoc.RootElement.EnumerateArray());
    }

    private static async Task<(Account Account, HttpClient Client)> CreateApplicantAsync(
        AutoDecisionApiFactory factory)
    {
        var email = AuthTestHelpers.UniqueEmail();
        var account = await AuthTestHelpers.SeedAccountAsync(factory, email);
        var client = factory.CreateClient();
        using var login = await AuthTestHelpers.LoginAsync(client, email);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        return (account, client);
    }

    private static async Task<Guid> SeedFirstPublicationAsync(
        AutoDecisionApiFactory factory,
        Account owner)
    {
        var now = factory.Clock.UtcNow;
        var university = University.Restore(
            Guid.NewGuid(), $"Uni Auto {Guid.NewGuid():N}", true, now);
        await factory.Universities.AddAsync(university);
        factory.Universities.SetLocation(university.Id, new GeoCoordinate(19.33, -99.18));

        var property = Property.Create(
            owner.Id,
            "Casa Auto",
            "Calle 1",
            "Copilco",
            PropertyType.Casa,
            university.Id,
            19.331,
            -99.18,
            null,
            null,
            now);
        await factory.Properties.AddAsync(property);

        var unit = Unit.Restore(
            Guid.NewGuid(),
            property.Id,
            owner.Id,
            university.Id,
            UnitType.Habitacion,
            Occupancy.Individual,
            1,
            3600m,
            14m,
            ForWhom.Mixto,
            BathroomType.Privado,
            FurnitureType.Amueblado,
            ["Cama"],
            null,
            "Zona tranquila",
            "Sin ruido",
            [],
            [new UnitPhoto("foto-auto", "image/png", 10, "hash-auto", 0, true, now)],
            PublicationState.Borrador,
            now,
            UnitAvailability.Disponible);
        await factory.Units.AddAsync(unit);

        await factory.Terms.AddAsync(TermsAcceptance.Create(owner.Id, "2026-11", now));

        return university.Id;
    }

    private static async Task<HttpResponseMessage> UploadAsync(
        HttpClient client,
        string path,
        byte[] content,
        string fileName)
    {
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(content);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(fileContent, "archivo", fileName);
        return await client.PostAsync($"/api/v1/expedientes/{path}", form);
    }

    private static byte[] CreatePng(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.White);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
