using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UniHome.Application.Ai.Abstractions;
using UniHome.Domain.Properties;
using UniHome.Domain.Units;
using UniHome.Infrastructure.Ai;
using UniHome.Infrastructure.Configuration;

namespace UniHome.UnitTests.Infrastructure;

public sealed class GeminiGenerativeAiClientTests
{
    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(_handler(request));
        }
    }

    [Fact]
    public async Task InterpretSearchAsync_EnviaClaveSoloEnHeaderYParseaJsonEstructurado()
    {
        var universityId = Guid.NewGuid();
        var modelJson = JsonSerializer.Serialize(new
        {
            universidadId = universityId.ToString(),
            distanciaMaxKm = 1.5,
            precioMaxMxn = 4500,
            soloIndividual = true,
            paraQuien = "SoloMujeres",
            resumenFiltro = "Cuarto individual para mujeres cerca del campus"
        });

        var handler = new StubHttpMessageHandler(_ => GeminiOkResponse(modelJson));
        using var http = new HttpClient(handler);
        using var client = new GeminiGenerativeAiClient(
            Options.Create(new GenerativeAiOptions
            {
                ApiKey = "test-key-never-in-url",
                Model = "gemini-3.5-flash-lite",
                BaseUrl = "https://generativelanguage.googleapis.com/v1beta"
            }),
            NullLogger<GeminiGenerativeAiClient>.Instance,
            http);

        var result = await client.InterpretSearchAsync(
            new AiSearchPromptContext(
                "cuarto privado solo mujeres maximo 4500 caminando",
                universityId,
                [new AiUniversityOption(universityId, "UNAM CU")]));

        Assert.NotNull(result);
        Assert.Equal(universityId, result.UniversityId);
        Assert.Equal(1.5m, result.MaxDistanceKm);
        Assert.Equal(4500m, result.MaxPriceMxn);
        Assert.True(result.SoloIndividual);
        Assert.Equal(ForWhom.SoloMujeres, result.ForWhom);

        Assert.NotNull(handler.LastRequest);
        Assert.DoesNotContain("test-key-never-in-url", handler.LastRequest.RequestUri!.ToString(), StringComparison.Ordinal);
        Assert.True(handler.LastRequest.Headers.TryGetValues("x-goog-api-key", out var headerValues));
        Assert.Equal("test-key-never-in-url", Assert.Single(headerValues));
    }

    [Fact]
    public async Task GenerateListingDraftAsync_DevuelvePropuestaRecortadaYValida()
    {
        var modelJson = JsonSerializer.Serialize(new
        {
            informacionZona = "Zona tranquila con acceso a transporte público y tiendas.",
            reglasConvivencia = "- Respetar horario de silencio después de las 22:00.\n- Mantener limpias áreas comunes."
        });

        var handler = new StubHttpMessageHandler(_ => GeminiOkResponse(modelJson));
        using var http = new HttpClient(handler);
        using var client = new GeminiGenerativeAiClient(
            Options.Create(new GenerativeAiOptions { ApiKey = "test-key-2" }),
            NullLogger<GeminiGenerativeAiClient>.Instance,
            http);

        var result = await client.GenerateListingDraftAsync(
            new ListingDraftPromptContext(
                PropertyType.Casa,
                "Copilco",
                "UNAM CU",
                "Cerca del metro",
                "No fumar"));

        Assert.NotNull(result);
        Assert.Contains("transporte público", result.ZoneInfo, StringComparison.Ordinal);
        Assert.Contains("horario de silencio", result.Rules, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SinApiKeyConfigurada_DevuelveNullSinHacerLlamadaHttp()
    {
        var called = false;
        var handler = new StubHttpMessageHandler(_ =>
        {
            called = true;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var http = new HttpClient(handler);
        using var client = new GeminiGenerativeAiClient(
            Options.Create(new GenerativeAiOptions { ApiKey = "" }),
            NullLogger<GeminiGenerativeAiClient>.Instance,
            http);

        Assert.False(client.IsConfigured);
        Assert.Null(await client.GenerateListingDraftAsync(
            new ListingDraftPromptContext(PropertyType.Casa, "Centro", null, null, null)));
        Assert.False(called);
    }

    [Fact]
    public async Task ErrorHttpDelProveedor_DevuelveNullSinLanzarExcepcion()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        using var http = new HttpClient(handler);
        using var client = new GeminiGenerativeAiClient(
            Options.Create(new GenerativeAiOptions { ApiKey = "test-key-3" }),
            NullLogger<GeminiGenerativeAiClient>.Instance,
            http);

        var result = await client.GenerateListingDraftAsync(
            new ListingDraftPromptContext(PropertyType.Departamento, "Centro", null, null, null));

        Assert.Null(result);
    }

    [Fact]
    public async Task InterpretSearchAsync_SinApiKeyConfigurada_DevuelveNullSinLlamarHttp()
    {
        var called = false;
        var handler = new StubHttpMessageHandler(_ =>
        {
            called = true;
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var http = new HttpClient(handler);
        using var client = new GeminiGenerativeAiClient(
            Options.Create(new GenerativeAiOptions { ApiKey = "" }),
            NullLogger<GeminiGenerativeAiClient>.Instance,
            http);

        var result = await client.InterpretSearchAsync(
            new AiSearchPromptContext("cuarto barato", null, []));

        Assert.Null(result);
        Assert.False(called);
    }

    [Fact]
    public async Task InterpretSearchAsync_OmitePartesThoughtYLimpiaBloqueMarkdownYValoresFueraDeRango()
    {
        var validUni = Guid.NewGuid();
        var unknownUni = Guid.NewGuid();
        var longSummary = new string('x', 350);
        var fencedJson =
            "```json\n" +
            JsonSerializer.Serialize(new
            {
                universidadId = unknownUni.ToString(),
                distanciaMaxKm = "2.556",
                precioMaxMxn = "3800.5",
                soloIndividual = false,
                paraQuien = "NoExiste",
                resumenFiltro = longSummary
            }) +
            "\n```";

        var envelope = JsonSerializer.Serialize(new
        {
            candidates = new[]
            {
                new
                {
                    content = new
                    {
                        parts = new object[]
                        {
                            new { thought = true, text = "razonamiento interno" },
                            new { text = fencedJson }
                        }
                    }
                }
            }
        });

        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(envelope, Encoding.UTF8, "application/json")
        });
        using var http = new HttpClient(handler);
        using var client = new GeminiGenerativeAiClient(
            Options.Create(new GenerativeAiOptions { ApiKey = "test-key-4" }),
            NullLogger<GeminiGenerativeAiClient>.Instance,
            http);

        var result = await client.InterpretSearchAsync(
            new AiSearchPromptContext(
                "cuarto cerca",
                null,
                [new AiUniversityOption(validUni, "BUAP")]));

        Assert.NotNull(result);
        Assert.Null(result.UniversityId);
        Assert.Equal(2.56m, result.MaxDistanceKm);
        Assert.Equal(3800.5m, result.MaxPriceMxn);
        Assert.False(result.SoloIndividual);
        Assert.Null(result.ForWhom);
        Assert.Equal(280, result.SummaryNote!.Length);
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("[]")]
    public async Task InterpretSearchAsync_ConJsonInvalidoONoObjeto_DevuelveNull(string inner)
    {
        var handler = new StubHttpMessageHandler(_ => GeminiOkResponse(inner));
        using var http = new HttpClient(handler);
        using var client = new GeminiGenerativeAiClient(
            Options.Create(new GenerativeAiOptions { ApiKey = "test-key-5" }),
            NullLogger<GeminiGenerativeAiClient>.Instance,
            http);

        var result = await client.InterpretSearchAsync(
            new AiSearchPromptContext("cuarto cerca", null, []));

        Assert.Null(result);
    }

    [Theory]
    [InlineData("{\"informacionZona\":\"Solo zona\"}")]
    [InlineData("[]")]
    [InlineData("{malformed")]
    public async Task GenerateListingDraftAsync_ConJsonIncompletoOInvalido_DevuelveNull(string inner)
    {
        var handler = new StubHttpMessageHandler(_ => GeminiOkResponse(inner));
        using var http = new HttpClient(handler);
        using var client = new GeminiGenerativeAiClient(
            Options.Create(new GenerativeAiOptions { ApiKey = "test-key-6" }),
            NullLogger<GeminiGenerativeAiClient>.Instance,
            http);

        var result = await client.GenerateListingDraftAsync(
            new ListingDraftPromptContext(PropertyType.Casa, "Centro", null, null, null));

        Assert.Null(result);
    }

    [Fact]
    public async Task GenerateJsonAsync_ConErrorDeRedJsonMalformadoOCandidatosVacios_DevuelveNull()
    {
        var netHandler = new StubHttpMessageHandler(_ => throw new HttpRequestException("red caída"));
        using (var http = new HttpClient(netHandler))
        using (var client = new GeminiGenerativeAiClient(
            Options.Create(new GenerativeAiOptions { ApiKey = "test-key-7" }),
            NullLogger<GeminiGenerativeAiClient>.Instance,
            http))
        {
            Assert.Null(await client.InterpretSearchAsync(new AiSearchPromptContext("cuarto", null, [])));
        }

        var badJsonHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{invalido", Encoding.UTF8, "application/json")
        });
        using (var http = new HttpClient(badJsonHandler))
        using (var client = new GeminiGenerativeAiClient(
            Options.Create(new GenerativeAiOptions { ApiKey = "test-key-8" }),
            NullLogger<GeminiGenerativeAiClient>.Instance,
            http))
        {
            Assert.Null(await client.InterpretSearchAsync(new AiSearchPromptContext("cuarto", null, [])));
        }

        var emptyCandidatesHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"candidates\":[{}]}", Encoding.UTF8, "application/json")
        });
        using (var http = new HttpClient(emptyCandidatesHandler))
        using (var client = new GeminiGenerativeAiClient(
            Options.Create(new GenerativeAiOptions { ApiKey = "test-key-9" }),
            NullLogger<GeminiGenerativeAiClient>.Instance,
            http))
        {
            Assert.Null(await client.InterpretSearchAsync(new AiSearchPromptContext("cuarto", null, [])));
        }
    }

    [Fact]
    public async Task GenerateJsonAsync_TimeoutDelProveedor_DevuelveNullYCancelacionDelLlamadorSePropaga()
    {
        var timeoutHandler = new StubHttpMessageHandler(_ => throw new TaskCanceledException("timeout"));
        using (var http = new HttpClient(timeoutHandler))
        using (var client = new GeminiGenerativeAiClient(
            Options.Create(new GenerativeAiOptions { ApiKey = "test-key-10" }),
            NullLogger<GeminiGenerativeAiClient>.Instance,
            http))
        {
            Assert.Null(await client.InterpretSearchAsync(new AiSearchPromptContext("cuarto", null, [])));
        }

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        using var http2 = new HttpClient(timeoutHandler);
        using var client2 = new GeminiGenerativeAiClient(
            Options.Create(new GenerativeAiOptions { ApiKey = "test-key-11" }),
            NullLogger<GeminiGenerativeAiClient>.Instance,
            http2);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client2.InterpretSearchAsync(new AiSearchPromptContext("cuarto", null, []), cts.Token));
    }

    [Fact]
    public void GenerativeAiOptions_ValidaHttpsYAcotaTimeoutYClientePropioSeLibera()
    {
        var insecure = new GenerativeAiOptions
        {
            ApiKey = "k",
            BaseUrl = "http://example.com",
            TimeoutSeconds = 0
        };
        Assert.False(insecure.IsConfigured);
        Assert.Equal(TimeSpan.FromSeconds(GenerativeAiOptions.DefaultTimeoutSeconds), insecure.EffectiveTimeout);

        var clampedLow = new GenerativeAiOptions { ApiKey = "k", TimeoutSeconds = 1 };
        Assert.Equal(TimeSpan.FromSeconds(GenerativeAiOptions.MinTimeoutSeconds), clampedLow.EffectiveTimeout);

        var clampedHigh = new GenerativeAiOptions { ApiKey = "k", TimeoutSeconds = 999 };
        Assert.Equal(TimeSpan.FromSeconds(GenerativeAiOptions.MaxTimeoutSeconds), clampedHigh.EffectiveTimeout);

        using var ownedClient = new GeminiGenerativeAiClient(
            Options.Create(clampedHigh),
            NullLogger<GeminiGenerativeAiClient>.Instance);
        Assert.True(ownedClient.IsConfigured);
    }

    private static HttpResponseMessage GeminiOkResponse(string innerJson)
    {
        var envelope = JsonSerializer.Serialize(new
        {
            candidates = new[]
            {
                new
                {
                    content = new
                    {
                        parts = new[] { new { text = innerJson } }
                    }
                }
            }
        });

        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(envelope, Encoding.UTF8, "application/json")
        };
    }
}
