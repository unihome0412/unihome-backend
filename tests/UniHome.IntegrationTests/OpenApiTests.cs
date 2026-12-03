using System.Net;
using System.Text.Json;

namespace UniHome.IntegrationTests;

public sealed class OpenApiTests : IClassFixture<SwaggerEnabledApiFactory>
{
    private readonly HttpClient _client;

    public OpenApiTests(SwaggerEnabledApiFactory factory)
    {
        _client = factory.CreateAdminClient();
    }

    [Fact]
    public async Task OpenApi_DebeEstarDisponibleConSwaggerActivado()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;

        Assert.True(root.TryGetProperty("openapi", out _));
        Assert.True(root.TryGetProperty("paths", out _));
    }

    [Fact]
    public async Task OpenApi_DebeExponerLas80OperacionesDelCatalogoVigente()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        var methods = new[] { "get", "post", "put", "patch", "delete", "head", "options" };
        var operations = paths
            .EnumerateObject()
            .Where(path => path.Name.StartsWith("/api/v1/", StringComparison.Ordinal))
            .SelectMany(path => methods
                .Where(method => path.Value.TryGetProperty(method, out _))
                .Select(method => $"{method.ToUpperInvariant()} {path.Name}"))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(80, operations.Length);
        Assert.Contains("GET /api/v1/mis-horarios-visita", operations);
        Assert.Contains("PUT /api/v1/mis-horarios-visita", operations);
        Assert.Contains("GET /api/v1/unidades/{unitId}/horarios-visita", operations);
        Assert.Contains("POST /api/v1/unidades/{unitId}/visitas", operations);
        Assert.Contains("GET /api/v1/visitas", operations);
        Assert.Contains("PATCH /api/v1/visitas/{requestId}/estado", operations);
        Assert.Contains("POST /api/v1/exploracion/busqueda-ia", operations);
        Assert.Contains("POST /api/v1/asistente/redaccion-espacio", operations);
        Assert.Contains("PATCH /api/v1/perfil/mi-perfil", operations);
    }

    [Fact]
    public async Task OpenApi_DebeIncluirLaEdicionParcialDelPerfilPropio()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var operation = document.RootElement
            .GetProperty("paths")
            .GetProperty("/api/v1/perfil/mi-perfil")
            .GetProperty("patch");

        Assert.True(operation.TryGetProperty("security", out var security));
        Assert.Contains(
            security.EnumerateArray(),
            requirement => requirement.TryGetProperty("Bearer", out _));

        var requestSchema = operation
            .GetProperty("requestBody")
            .GetProperty("content")
            .GetProperty("application/json")
            .GetProperty("schema");
        Assert.Equal(
            "#/components/schemas/ActualizarMiPerfilRequest",
            requestSchema.GetProperty("$ref").GetString());

        var schema = document.RootElement
            .GetProperty("components")
            .GetProperty("schemas")
            .GetProperty("ActualizarMiPerfilRequest");
        var properties = schema.GetProperty("properties");
        Assert.True(properties.TryGetProperty("nombreCompleto", out _));
        Assert.True(properties.TryGetProperty("telefono", out _));

        var profileSchema = document.RootElement
            .GetProperty("components")
            .GetProperty("schemas")
            .GetProperty("PerfilResponse");
        Assert.True(profileSchema.GetProperty("properties").TryGetProperty("telefono", out _));

        var responses = operation.GetProperty("responses");
        foreach (var statusCode in new[] { "200", "400", "401", "409", "413", "503" })
        {
            Assert.True(
                responses.TryGetProperty(statusCode, out _),
                $"Falta la respuesta {statusCode} en el contrato de edición del perfil.");
        }
    }

    [Fact]
    public async Task OpenApi_DebeIncluirRegistroYBajaDeTokenPushConBearerYBody()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var pushToken = document.RootElement.GetProperty("paths").GetProperty("/api/v1/dispositivos/push-token");

        foreach (var method in new[] { "post", "delete" })
        {
            var operation = pushToken.GetProperty(method);
            Assert.Contains(
                operation.GetProperty("security").EnumerateArray(),
                requirement => requirement.TryGetProperty("Bearer", out _));
            Assert.True(operation.TryGetProperty("requestBody", out _));
            var responses = operation.GetProperty("responses");
            Assert.True(responses.TryGetProperty("204", out _));
            Assert.True(responses.TryGetProperty("400", out _));
            Assert.True(responses.TryGetProperty("401", out _));
        }

        Assert.True(pushToken.GetProperty("post").GetProperty("responses").TryGetProperty("429", out _));
    }

    [Fact]
    public async Task OpenApi_M15_VisitasConBearerYCodigosDeLaSpec()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");
        var expected = new (string Path, string Method, string[] Codes)[]
        {
            ("/api/v1/mis-horarios-visita", "get", ["200", "401", "503"]),
            ("/api/v1/mis-horarios-visita", "put", ["200", "400", "401", "413", "503"]),
            ("/api/v1/unidades/{unitId}/horarios-visita", "get", ["200", "401", "404", "503"]),
            ("/api/v1/unidades/{unitId}/visitas", "post", ["201", "400", "401", "404", "409", "413", "422", "429", "503"]),
            ("/api/v1/visitas", "get", ["200", "400", "401", "503"]),
            ("/api/v1/visitas/{requestId}/estado", "patch", ["200", "400", "401", "404", "409", "413", "503"])
        };

        foreach (var (path, method, codes) in expected)
        {
            var operation = paths.GetProperty(path).GetProperty(method);
            Assert.Contains(
                operation.GetProperty("security").EnumerateArray(),
                requirement => requirement.TryGetProperty("Bearer", out _));
            var responses = operation.GetProperty("responses");
            Assert.All(codes, code => Assert.True(responses.TryGetProperty(code, out _), $"{method} {path} sin {code}"));
            Assert.Equal(method is "put" or "post" or "patch", operation.TryGetProperty("requestBody", out _));
        }

        var list = paths.GetProperty("/api/v1/visitas").GetProperty("get").GetProperty("parameters");
        Assert.Equal(
            ["cursor", "limite", "rol"],
            list.EnumerateArray().Select(parameter => parameter.GetProperty("name").GetString()).Order());
    }

    [Fact]
    public async Task OpenApi_DebeIncluirLosEndpointsDeRentaDeSprint07()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/renta/{periodo}",
            out var configure));
        Assert.True(configure.TryGetProperty("put", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/renta/{periodo}/division",
            out var split));
        Assert.True(split.TryGetProperty("put", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/renta/{periodo}/pagos/{tenantAccountId}",
            out var registerPayment));
        Assert.True(registerPayment.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/renta/{periodo}/pagos",
            out var listPayments));
        Assert.True(listPayments.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/renta/{periodo}/mi-renta",
            out var myRentShare));
        Assert.True(myRentShare.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/renta/mis-pagos",
            out var myPaymentHistory));
        Assert.True(myPaymentHistory.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/mi-resumen-renta/{periodo}",
            out var mySummary));
        Assert.True(mySummary.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty("/api/v1/notificaciones", out var notifications));
        Assert.True(notifications.TryGetProperty("get", out _));

        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        foreach (var enumName in new[]
                 {
                     "RentConceptName", "RentSplitMethod", "RentPaymentState", "NotificationType"
                 })
        {
            var schema = schemas.GetProperty(enumName);
            Assert.Equal("string", schema.GetProperty("type").GetString());
            Assert.NotEmpty(schema.GetProperty("enum").EnumerateArray());
        }
    }

    [Fact]
    public async Task OpenApi_DebeDescribirLosEnumsDeM11YM13ComoString()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");
        foreach (var enumName in new[]
                 {
                     "ReparacionEstado", "AccountSearchFilter", "AccountStatus"
                 })
        {
            var schema = schemas.GetProperty(enumName);
            Assert.Equal("string", schema.GetProperty("type").GetString());
            Assert.NotEmpty(schema.GetProperty("enum").EnumerateArray());
        }
    }

    [Fact]
    public async Task OpenApi_DebeIncluirElRegistroDeM01()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty("/api/v1/auth/registro", out var registro));
        Assert.True(registro.TryGetProperty("post", out _));
    }

    [Fact]
    public async Task OpenApi_DebeIncluirLosEndpointsNuevosDeM01()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty("/api/v1/auth/confirmacion-correo", out var confirm));
        Assert.True(confirm.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty("/api/v1/auth/confirmacion-correo/reenvio", out var resend));
        Assert.True(resend.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty("/api/v1/cuentas/mi-cuenta", out var deleteAccount));
        Assert.True(deleteAccount.TryGetProperty("delete", out _));

        Assert.True(paths.TryGetProperty("/api/v1/auth/recuperacion/solicitud", out var resetRequest));
        Assert.True(resetRequest.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty("/api/v1/auth/recuperacion/confirmacion", out var resetConfirm));
        Assert.True(resetConfirm.TryGetProperty("post", out _));
    }

    [Fact]
    public async Task OpenApi_DebeIncluirLosEndpointsDeUniversidadesDeM03()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty("/api/v1/admin/universidades", out var adminUniversities));
        Assert.True(adminUniversities.TryGetProperty("post", out _));
        Assert.True(adminUniversities.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty("/api/v1/universidades", out var search));
        Assert.True(search.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/admin/universidades/{id}",
            out var editUniversity));
        Assert.True(editUniversity.TryGetProperty("put", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/admin/universidades/{id}/estado",
            out var changeUniversityStatus));
        Assert.True(changeUniversityStatus.TryGetProperty("put", out _));
    }

    [Fact]
    public async Task OpenApi_DebeIncluirLosEndpointsDeM05()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty("/api/v1/propiedades", out var properties));
        Assert.True(properties.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/propiedades/{propertyId}/unidades",
            out var units));
        Assert.True(units.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/fotos",
            out var photos));
        Assert.True(photos.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/servicios",
            out var services));
        Assert.True(services.TryGetProperty("put", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/zona-reglas",
            out var zone));
        Assert.True(zone.TryGetProperty("put", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/vista-previa",
            out var preview));
        Assert.True(preview.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/detalle",
            out var detail));
        Assert.True(detail.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/publicaciones/primera/terminos",
            out var terms));
        Assert.True(terms.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/fotos/{photoRef}",
            out var photo));
        Assert.True(photo.TryGetProperty("get", out _));
    }

    [Fact]
    public async Task OpenApi_DebeIncluirMisPropiedadesDeSprint06()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty("/api/v1/mis-propiedades", out var misPropiedades));
        Assert.True(misPropiedades.TryGetProperty("get", out _));
    }

    [Fact]
    public async Task OpenApi_DebeIncluirLosEndpointsDeOcupacionM09()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/invitacion",
            out var invitation));
        Assert.True(invitation.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty("/api/v1/unidades/unirse", out var join));
        Assert.True(join.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/mantenimiento",
            out var maintenance));
        Assert.True(maintenance.TryGetProperty("put", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/inquilinos/{tenantAccountId}",
            out var removeTenant));
        Assert.True(removeTenant.TryGetProperty("delete", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/mi-vinculo",
            out var leave));
        Assert.True(leave.TryGetProperty("delete", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/inquilinos",
            out var tenants));
        Assert.True(tenants.TryGetProperty("get", out _));
    }

    [Fact]
    public async Task OpenApi_DebeIncluirLosEndpointsDeM04YM07()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty("/api/v1/exploracion/mapa", out var map));
        Assert.True(map.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty("/api/v1/exploracion/lista", out var list));
        Assert.True(list.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/tarjeta",
            out var card));
        Assert.True(card.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/ficha",
            out var detail));
        Assert.True(detail.TryGetProperty("get", out var detailGet));
        Assert.True(detailGet.TryGetProperty("security", out var detailSecurity));
        Assert.Contains(
            detailSecurity.EnumerateArray(),
            requirement => requirement.TryGetProperty("Bearer", out _));

        Assert.True(paths.TryGetProperty("/api/v1/favoritos", out var favorites));
        Assert.True(favorites.TryGetProperty("get", out var favoritesGet));
        Assert.True(favoritesGet.TryGetProperty("security", out var favoritesSecurity));
        Assert.Contains(
            favoritesSecurity.EnumerateArray(),
            requirement => requirement.TryGetProperty("Bearer", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/favoritos/{unitId}",
            out var favoriteById));
        Assert.True(favoriteById.TryGetProperty("put", out _));
        Assert.True(favoriteById.TryGetProperty("delete", out _));

        Assert.True(paths.TryGetProperty("/api/v1/exploracion/mapa", out var publicMap));
        Assert.False(publicMap.GetProperty("get").TryGetProperty("security", out _));
    }

    [Fact]
    public async Task OpenApi_Exploracion_DebeDeclararContratoCamelCaseYEnumsString()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        var paths = root.GetProperty("paths");
        var parameters = paths.GetProperty("/api/v1/exploracion/lista")
            .GetProperty("get")
            .GetProperty("parameters")
            .EnumerateArray()
            .ToDictionary(
                parameter => parameter.GetProperty("name").GetString()!,
                parameter => parameter,
                StringComparer.Ordinal);

        Assert.Equal(7, parameters.Count);
        foreach (var expected in new[]
                 {
                     "universidadId", "distanciaMaxKm", "precioMaxMxn", "soloIndividual",
                     "paraQuien", "page", "pageSize"
                 })
        {
            Assert.True(parameters.ContainsKey(expected), expected);
        }
        Assert.True(parameters["universidadId"].GetProperty("required").GetBoolean());
        Assert.Equal(
            "#/components/schemas/ForWhom",
            parameters["paraQuien"].GetProperty("schema").GetProperty("$ref").GetString());
        Assert.Equal(
            1,
            parameters["page"].GetProperty("schema").GetProperty("minimum").GetInt32());
        Assert.Equal(
            100,
            parameters["pageSize"].GetProperty("schema").GetProperty("maximum").GetInt32());

        var schemas = root.GetProperty("components").GetProperty("schemas");
        foreach (var enumName in new[]
                 {
                     "UnitType", "ForWhom", "Occupancy", "BathroomType", "FurnitureType",
                     "PropertyType"
                 })
        {
            var schema = schemas.GetProperty(enumName);
            Assert.Equal("string", schema.GetProperty("type").GetString());
            Assert.NotEmpty(schema.GetProperty("enum").EnumerateArray());
        }

        var card = schemas.GetProperty("UnidadTarjetaResponse").GetProperty("properties");
        Assert.Equal(
            "#/components/schemas/UnitType",
            card.GetProperty("tipoUnidad").GetProperty("$ref").GetString());
        Assert.Equal(
            "#/components/schemas/ForWhom",
            card.GetProperty("paraQuien").GetProperty("$ref").GetString());

        var detail = schemas.GetProperty("UnidadFichaResponse").GetProperty("properties");
        Assert.True(detail.TryGetProperty("tipoPropiedad", out _));
        Assert.True(detail.TryGetProperty("serviciosIncluidos", out _));
        Assert.True(detail.TryGetProperty("serviciosAparte", out _));
        Assert.True(detail.TryGetProperty("galeriaFotos", out _));
    }

    [Fact]
    public async Task OpenApi_DebeIncluirElPerfilDeM02()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty("/api/v1/perfil/mi-perfil", out var profile));
        Assert.True(profile.TryGetProperty("get", out _));
    }

    [Fact]
    public async Task OpenApi_DebeIncluirLosEndpointsDeM06ConSeguridad()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        var paths = root.GetProperty("paths");

        Assert.True(paths.TryGetProperty(
            "/api/v1/expedientes/mi-expediente/ine",
            out var ine));
        Assert.True(ine.TryGetProperty("post", out var inePost));
        Assert.Contains(
            inePost.GetProperty("security").EnumerateArray(),
            requirement => requirement.TryGetProperty("Bearer", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/expedientes/mi-expediente/comprobante",
            out var proof));
        Assert.True(proof.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/publicaciones/primera/enviar",
            out var submit));
        Assert.True(submit.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty("/api/v1/admin/expedientes", out var adminList));
        Assert.True(adminList.TryGetProperty("get", out var adminListGet));
        Assert.Contains(
            adminListGet.GetProperty("security").EnumerateArray(),
            requirement => requirement.TryGetProperty("Bearer", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/admin/expedientes/{id}",
            out var adminDetail));
        Assert.True(adminDetail.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/admin/expedientes/{id}/documentos/{tipo}",
            out var adminDocument));
        Assert.True(adminDocument.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/expedientes/documentos/{token}",
            out var signedDocument));
        Assert.True(signedDocument.TryGetProperty("get", out var signedGet));
        Assert.Contains(
            signedGet.GetProperty("security").EnumerateArray(),
            requirement => requirement.TryGetProperty("Bearer", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/expedientes/mi-expediente",
            out var myExpediente));
        Assert.True(myExpediente.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/admin/expedientes/{id}/aprobar",
            out var approve));
        Assert.True(approve.TryGetProperty("post", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/admin/expedientes/{id}/rechazar",
            out var reject));
        Assert.True(reject.TryGetProperty("post", out var rejectPost));
        Assert.True(rejectPost.TryGetProperty("requestBody", out var rejectBody));
        var rejectSchema = rejectBody.GetProperty("content")
            .GetProperty("application/json")
            .GetProperty("schema");
        Assert.Equal(
            "#/components/schemas/RechazarExpedienteRequest",
            rejectSchema.GetProperty("$ref").GetString());

        Assert.True(paths.TryGetProperty(
            "/api/v1/mi-publicacion/estado-mapa",
            out var myMap));
        Assert.True(myMap.TryGetProperty("get", out _));

        var schemas = root.GetProperty("components").GetProperty("schemas");

        foreach (var enumName in new[]
                 {
                     "EstadoExpediente", "TipoDocumentoVerificacion",
                     "ResultadoComparacionNombres"
                 })
        {
            var schema = schemas.GetProperty(enumName);
            Assert.Equal("string", schema.GetProperty("type").GetString());
            Assert.NotEmpty(schema.GetProperty("enum").EnumerateArray());
        }
    }

    [Fact]
    public async Task OpenApi_DebeIncluirLosEndpointsNuevosDeSprint08()
    {
        using var response = await _client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/reparaciones",
            out var reparaciones));
        Assert.True(reparaciones.TryGetProperty("post", out _));
        Assert.True(reparaciones.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/unidades/{unitId}/reparaciones/{reparacionId}/estado",
            out var reparacionEstado));
        Assert.True(reparacionEstado.TryGetProperty("put", out _));

        Assert.True(paths.TryGetProperty("/api/v1/mi-resumen", out var resumen));
        Assert.True(resumen.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty("/api/v1/admin/cuentas", out var adminCuentas));
        Assert.True(adminCuentas.TryGetProperty("get", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/admin/cuentas/{accountId}",
            out var adminCuenta));
        Assert.True(adminCuenta.TryGetProperty("put", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/admin/cuentas/{accountId}/estado",
            out var adminCuentaEstado));
        Assert.True(adminCuentaEstado.TryGetProperty("put", out _));

        Assert.True(paths.TryGetProperty(
            "/api/v1/perfil/mi-universidad",
            out var miUniversidad));
        Assert.True(miUniversidad.TryGetProperty("put", out _));
    }
}
