using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using MongoDB.Driver;
using UniHome.Application.Identity.Abstractions;
using UniHome.Application.Properties.Abstractions;
using UniHome.Application.Units.Abstractions;
using UniHome.Application.Universities.Abstractions;
using UniHome.Domain.Accounts;
using UniHome.Domain.Properties;
using UniHome.Domain.Units;
using UniHome.Domain.Universities;
using UniHome.Infrastructure.Persistence.Mongo;
using UniHome.Infrastructure.Persistence.Mongo.Chat;
using UniHome.Infrastructure.Persistence.Mongo.Exploration;
using UniHome.Infrastructure.Persistence.Mongo.Notifications;
using UniHome.Infrastructure.Persistence.Mongo.OccupancyLinks;
using UniHome.Infrastructure.Persistence.Mongo.Publications;
using UniHome.Infrastructure.Persistence.Mongo.Rentals;
using UniHome.Infrastructure.Persistence.Mongo.Reparaciones;
using UniHome.Infrastructure.Persistence.Mongo.Universities;
using UniHome.IntegrationTests.TestSupport;

namespace UniHome.IntegrationTests;

/// <summary>
/// Escenario integral de eliminación de cuenta con 4 dispositivos (2 parejas
/// arrendador-estudiante enlazadas):
/// - Pareja 1: se elimina al arrendador; el estudiante sobreviviente no recibe
///   nulos ni errores en ninguno de sus endpoints.
/// - Pareja 2: se elimina al estudiante; el arrendador sobreviviente no recibe
///   nulos ni errores y recupera la disponibilidad de su unidad.
/// - Re-registro: ambas cuentas eliminadas se vuelven a crear con las mismas
///   credenciales (mismo correo y misma contraseña), confirman correo e inician
///   sesión sin error.
/// </summary>
public sealed class DeleteAccountLinkedCouplesTests : IClassFixture<UniHomeApiFactory>
{
    private const string Password = "ClaveSegura1";

    private readonly UniHomeApiFactory _factory;

    public DeleteAccountLinkedCouplesTests(UniHomeApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task EscenarioCuatroCuentasEnlazadas_EliminarArrendadorYEstudiante_SinNulosYPermiteReRegistro()
    {
        using var deviceLandlord1 = _factory.CreateClient();
        using var deviceStudent1 = _factory.CreateClient();
        using var deviceLandlord2 = _factory.CreateClient();
        using var deviceStudent2 = _factory.CreateClient();

        var university = University.Restore(
            Guid.NewGuid(), $"Uni Grading {Guid.NewGuid():N}", true, DateTimeOffset.UtcNow);
        await _factory.Universities.AddAsync(university);
        _factory.Universities.SetLocation(university.Id, new GeoCoordinate(19.3328, -99.1872));

        await RunFourAccountScenarioAsync(
            deviceLandlord1,
            deviceStudent1,
            deviceLandlord2,
            deviceStudent2,
            _factory.EmailSender,
            _factory.Services.GetRequiredService<IPropertyRepository>(),
            _factory.Services.GetRequiredService<IUnitRepository>(),
            university.Id);
    }

    [MongoIntegrationFact]
    public async Task EscenarioCuatroCuentasEnlazadas_ContraMongoReal_SinNulosYPermiteReRegistro()
    {
        using var mongoClient = MongoIntegrationEnvironment.CreateClient();
        var database = MongoIntegrationEnvironment.GetDatabase(mongoClient);

        using var factory = new MongoBackedApiFactory();
        using var deviceLandlord1 = factory.CreateClient();
        using var deviceStudent1 = factory.CreateClient();
        using var deviceLandlord2 = factory.CreateClient();
        using var deviceStudent2 = factory.CreateClient();

        var universities = factory.Services.GetRequiredService<IUniversityRepository>();
        var university = University.Restore(
            Guid.NewGuid(), $"Uni Mongo Grading {Guid.NewGuid():N}", true, DateTimeOffset.UtcNow);
        await universities.AddAsync(university);

        var cleanupIds = new List<Guid>();

        try
        {
            var createdIds = await RunFourAccountScenarioAsync(
                deviceLandlord1,
                deviceStudent1,
                deviceLandlord2,
                deviceStudent2,
                factory.EmailSender,
                factory.Services.GetRequiredService<IPropertyRepository>(),
                factory.Services.GetRequiredService<IUnitRepository>(),
                university.Id);

            cleanupIds.AddRange(createdIds);
        }
        finally
        {
            await CleanupMongoScenarioAsync(database, university.Id, cleanupIds);
        }
    }

    private static async Task<IReadOnlyList<Guid>> RunFourAccountScenarioAsync(
        HttpClient deviceLandlord1,
        HttpClient deviceStudent1,
        HttpClient deviceLandlord2,
        HttpClient deviceStudent2,
        CapturingVerificationEmailSender emailSender,
        IPropertyRepository properties,
        IUnitRepository units,
        Guid universityId)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var landlord1Email = $"arrendador1.{suffix}@uni.edu";
        var student1Email = $"estudiante1.{suffix}@uni.edu";
        var landlord2Email = $"arrendador2.{suffix}@uni.edu";
        var student2Email = $"estudiante2.{suffix}@uni.edu";
        var periodo = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM", CultureInfo.InvariantCulture);

        // 1) Crear y confirmar las 4 cuentas en 4 dispositivos independientes.
        var landlord1 = await RegisterConfirmAndLoginAsync(
            deviceLandlord1, emailSender, "Arrendador Uno", landlord1Email, "1995-03-10", "Hombre");
        var student1 = await RegisterConfirmAndLoginAsync(
            deviceStudent1, emailSender, "Estudiante Uno", student1Email, "2003-04-12", "Mujer");
        var landlord2 = await RegisterConfirmAndLoginAsync(
            deviceLandlord2, emailSender, "Arrendador Dos", landlord2Email, "1994-07-22", "Mujer");
        var student2 = await RegisterConfirmAndLoginAsync(
            deviceStudent2, emailSender, "Estudiante Dos", student2Email, "2002-09-18", "Hombre");

        var createdAccountIds = new List<Guid> { landlord1.Id, student1.Id, landlord2.Id, student2.Id };

        // 2) Crear unidades aprobadas para ambos arrendadores y enlazar Pareja 1 y Pareja 2.
        var unit1 = await SeedApprovedUnitAsync(properties, units, landlord1.Id, universityId, $"Casa Uno {suffix}");
        var unit2 = await SeedApprovedUnitAsync(properties, units, landlord2.Id, universityId, $"Casa Dos {suffix}");

        var conv1Id = await LinkCoupleAsync(
            deviceLandlord1, deviceStudent1, student1.Id, unit1.Id, periodo, "Fuga en llave pareja 1");
        var conv2Id = await LinkCoupleAsync(
            deviceLandlord2, deviceStudent2, student2.Id, unit2.Id, periodo, "Foco fundido pareja 2");

        // 3) Pareja 1: eliminar al ARRENDADOR (A1).
        using (var deleteA1 = await DeleteAccountAsync(deviceLandlord1, Password))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleteA1.StatusCode);
        }

        // La sesión de A1 queda inválida inmediatamente.
        using (var a1ProfileAfter = await deviceLandlord1.GetAsync("/api/v1/perfil/mi-perfil"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, a1ProfileAfter.StatusCode);
        }

        // 4) Verificar que el ESTUDIANTE SOBREVIVIENTE (E1) no recibe errores 500 ni nulos inesperados.
        using (var e1Profile = await deviceStudent1.GetAsync("/api/v1/perfil/mi-perfil"))
        {
            Assert.Equal(HttpStatusCode.OK, e1Profile.StatusCode);
            using var doc = JsonDocument.Parse(await e1Profile.Content.ReadAsStringAsync());
            Assert.False(doc.RootElement.GetProperty("vinculadoAUnidad").GetBoolean());
            Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("nombreCompleto").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("correo").GetString()));
        }

        using (var e1Summary = await deviceStudent1.GetAsync("/api/v1/mi-resumen"))
        {
            Assert.Equal(HttpStatusCode.OK, e1Summary.StatusCode);
            using var doc = JsonDocument.Parse(await e1Summary.Content.ReadAsStringAsync());
            Assert.Equal(0, doc.RootElement.GetProperty("numeroPropiedades").GetInt32());
        }

        using (var e1Convs = await deviceStudent1.GetAsync("/api/v1/conversaciones"))
        {
            Assert.Equal(HttpStatusCode.OK, e1Convs.StatusCode);
            using var doc = JsonDocument.Parse(await e1Convs.Content.ReadAsStringAsync());
            var item = Assert.Single(doc.RootElement.EnumerateArray());
            Assert.Equal(Account.DeletedDisplayName, item.GetProperty("otroNombreCompleto").GetString());
            Assert.NotEqual(JsonValueKind.Null, item.GetProperty("tipoUnidad").ValueKind);
        }

        using (var e1Messages = await deviceStudent1.GetAsync($"/api/v1/conversaciones/{conv1Id}/mensajes"))
        {
            Assert.Equal(HttpStatusCode.OK, e1Messages.StatusCode);
            using var doc = JsonDocument.Parse(await e1Messages.Content.ReadAsStringAsync());
            Assert.NotEmpty(doc.RootElement.GetProperty("mensajes").EnumerateArray());
        }

        using (var e1Favorites = await deviceStudent1.GetAsync("/api/v1/favoritos?page=1&pageSize=20"))
        {
            Assert.Equal(HttpStatusCode.OK, e1Favorites.StatusCode);
            using var doc = JsonDocument.Parse(await e1Favorites.Content.ReadAsStringAsync());
            var fav = Assert.Single(doc.RootElement.EnumerateArray());
            var card = fav.GetProperty("tarjeta");
            Assert.Equal("NoDisponible", card.GetProperty("estadoActual").GetString());
            Assert.False(card.GetProperty("arrendadorVerificado").GetBoolean());
        }

        using (var e1RentSummary = await deviceStudent1.GetAsync($"/api/v1/mi-resumen-renta/{periodo}"))
        {
            Assert.Equal(HttpStatusCode.OK, e1RentSummary.StatusCode);
            using var doc = JsonDocument.Parse(await e1RentSummary.Content.ReadAsStringAsync());
            Assert.Empty(doc.RootElement.GetProperty("comoInquilino").EnumerateArray());
        }

        using (var e1Payments = await deviceStudent1.GetAsync($"/api/v1/unidades/{unit1.Id}/renta/mis-pagos"))
        {
            Assert.Equal(HttpStatusCode.OK, e1Payments.StatusCode);
            using var doc = JsonDocument.Parse(await e1Payments.Content.ReadAsStringAsync());
            Assert.Single(doc.RootElement.GetProperty("pagos").EnumerateArray());
        }

        using (var e1Notifications = await deviceStudent1.GetAsync("/api/v1/notificaciones"))
        {
            Assert.Equal(HttpStatusCode.OK, e1Notifications.StatusCode);
        }

        using (var e1Card = await deviceStudent1.GetAsync($"/api/v1/unidades/{unit1.Id}/ficha"))
        {
            Assert.Equal(HttpStatusCode.NotFound, e1Card.StatusCode);
        }

        using (var e1StartChat = await deviceStudent1.PostAsync($"/api/v1/unidades/{unit1.Id}/conversaciones", content: null))
        {
            Assert.Equal(HttpStatusCode.NotFound, e1StartChat.StatusCode);
        }

        // 5) Pareja 2: eliminar al ESTUDIANTE (E2).
        using (var deleteE2 = await DeleteAccountAsync(deviceStudent2, Password))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleteE2.StatusCode);
        }

        using (var e2ProfileAfter = await deviceStudent2.GetAsync("/api/v1/perfil/mi-perfil"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, e2ProfileAfter.StatusCode);
        }

        // 6) Verificar que el ARRENDADOR SOBREVIVIENTE (A2) no recibe errores 500 ni nulos inesperados.
        using (var a2Profile = await deviceLandlord2.GetAsync("/api/v1/perfil/mi-perfil"))
        {
            Assert.Equal(HttpStatusCode.OK, a2Profile.StatusCode);
            using var doc = JsonDocument.Parse(await a2Profile.Content.ReadAsStringAsync());
            Assert.Equal("ConEspaciosPublicados", doc.RootElement.GetProperty("etiquetaCuenta").GetString());
        }

        using (var a2Summary = await deviceLandlord2.GetAsync("/api/v1/mi-resumen"))
        {
            Assert.Equal(HttpStatusCode.OK, a2Summary.StatusCode);
            using var doc = JsonDocument.Parse(await a2Summary.Content.ReadAsStringAsync());
            Assert.Equal(1, doc.RootElement.GetProperty("numeroPropiedades").GetInt32());
            Assert.Equal(1, doc.RootElement.GetProperty("reparacionesAbiertas").GetInt32());
        }

        using (var a2Props = await deviceLandlord2.GetAsync("/api/v1/mis-propiedades"))
        {
            Assert.Equal(HttpStatusCode.OK, a2Props.StatusCode);
            using var doc = JsonDocument.Parse(await a2Props.Content.ReadAsStringAsync());
            Assert.Single(doc.RootElement.EnumerateArray());
        }

        using (var a2Tenants = await deviceLandlord2.GetAsync($"/api/v1/unidades/{unit2.Id}/inquilinos"))
        {
            Assert.Equal(HttpStatusCode.OK, a2Tenants.StatusCode);
            using var doc = JsonDocument.Parse(await a2Tenants.Content.ReadAsStringAsync());
            Assert.Empty(doc.RootElement.EnumerateArray());
        }

        using (var a2UnitDetail = await deviceLandlord2.GetAsync($"/api/v1/unidades/{unit2.Id}/detalle"))
        {
            Assert.Equal(HttpStatusCode.OK, a2UnitDetail.StatusCode);
            using var doc = JsonDocument.Parse(await a2UnitDetail.Content.ReadAsStringAsync());
            Assert.Equal("Disponible", doc.RootElement.GetProperty("estadoOcupacion").GetString());
        }

        using (var a2Convs = await deviceLandlord2.GetAsync("/api/v1/conversaciones"))
        {
            Assert.Equal(HttpStatusCode.OK, a2Convs.StatusCode);
            using var doc = JsonDocument.Parse(await a2Convs.Content.ReadAsStringAsync());
            var item = Assert.Single(doc.RootElement.EnumerateArray());
            Assert.Equal(Account.DeletedDisplayName, item.GetProperty("otroNombreCompleto").GetString());
        }

        using (var a2Messages = await deviceLandlord2.GetAsync($"/api/v1/conversaciones/{conv2Id}/mensajes"))
        {
            Assert.Equal(HttpStatusCode.OK, a2Messages.StatusCode);
            using var doc = JsonDocument.Parse(await a2Messages.Content.ReadAsStringAsync());
            Assert.NotEmpty(doc.RootElement.GetProperty("mensajes").EnumerateArray());
        }

        using (var a2Repairs = await deviceLandlord2.GetAsync($"/api/v1/unidades/{unit2.Id}/reparaciones"))
        {
            Assert.Equal(HttpStatusCode.OK, a2Repairs.StatusCode);
            using var doc = JsonDocument.Parse(await a2Repairs.Content.ReadAsStringAsync());
            var repair = Assert.Single(doc.RootElement.EnumerateArray());
            Assert.Equal(Account.DeletedDisplayName, repair.GetProperty("reportadoPorNombreCompleto").GetString());
        }

        using (var a2RentSummary = await deviceLandlord2.GetAsync($"/api/v1/mi-resumen-renta/{periodo}"))
        {
            Assert.Equal(HttpStatusCode.OK, a2RentSummary.StatusCode);
        }

        using (var a2RentPayments = await deviceLandlord2.GetAsync($"/api/v1/unidades/{unit2.Id}/renta/{periodo}/pagos"))
        {
            Assert.Equal(HttpStatusCode.OK, a2RentPayments.StatusCode);
        }

        using (var a2Notifications = await deviceLandlord2.GetAsync("/api/v1/notificaciones"))
        {
            Assert.Equal(HttpStatusCode.OK, a2Notifications.StatusCode);
        }

        // 7) Volver a crear las dos cuentas eliminadas (A1 y E2) con las MISMAS credenciales sin error.
        deviceLandlord1.DefaultRequestHeaders.Authorization = null;
        deviceStudent2.DefaultRequestHeaders.Authorization = null;

        var recreatedLandlord1 = await RegisterConfirmAndLoginAsync(
            deviceLandlord1, emailSender, "Arrendador Uno Nuevo", landlord1Email, "1995-03-10", "Hombre");
        var recreatedStudent2 = await RegisterConfirmAndLoginAsync(
            deviceStudent2, emailSender, "Estudiante Dos Nuevo", student2Email, "2002-09-18", "Hombre");

        Assert.NotEqual(landlord1.Id, recreatedLandlord1.Id);
        Assert.NotEqual(student2.Id, recreatedStudent2.Id);
        createdAccountIds.Add(recreatedLandlord1.Id);
        createdAccountIds.Add(recreatedStudent2.Id);

        using (var newA1Profile = await deviceLandlord1.GetAsync("/api/v1/perfil/mi-perfil"))
        {
            Assert.Equal(HttpStatusCode.OK, newA1Profile.StatusCode);
            using var doc = JsonDocument.Parse(await newA1Profile.Content.ReadAsStringAsync());
            Assert.Equal(landlord1Email, doc.RootElement.GetProperty("correo").GetString());
            Assert.False(doc.RootElement.GetProperty("vinculadoAUnidad").GetBoolean());
        }

        using (var newE2Profile = await deviceStudent2.GetAsync("/api/v1/perfil/mi-perfil"))
        {
            Assert.Equal(HttpStatusCode.OK, newE2Profile.StatusCode);
            using var doc = JsonDocument.Parse(await newE2Profile.Content.ReadAsStringAsync());
            Assert.Equal(student2Email, doc.RootElement.GetProperty("correo").GetString());
            Assert.False(doc.RootElement.GetProperty("vinculadoAUnidad").GetBoolean());
        }

        return createdAccountIds;
    }

    private static async Task<(Guid Id, string AccessToken)> RegisterConfirmAndLoginAsync(
        HttpClient client,
        CapturingVerificationEmailSender emailSender,
        string fullName,
        string email,
        string birthDate,
        string gender)
    {
        var messagesBefore = emailSender.Messages.Count(message => message.Email == email);

        using var reg = await client.PostAsJsonAsync(
            "/api/v1/auth/registro",
            new
            {
                nombreCompleto = fullName,
                correo = email,
                fechaNacimiento = birthDate,
                genero = gender,
                contrasena = Password,
                confirmarContrasena = Password,
                aceptoAvisoPrivacidad = true,
                versionAvisoPrivacidad = "2026-01"
            });
        var regBody = await reg.Content.ReadAsStringAsync();
        Assert.True(reg.StatusCode == HttpStatusCode.Created, $"Registro falló para {email}: {reg.StatusCode} {regBody}");
        using var regDoc = JsonDocument.Parse(regBody);
        var accountId = regDoc.RootElement.GetProperty("id").GetGuid();

        var sent = emailSender.Messages
            .Where(message => message.Email == email)
            .Skip(messagesBefore)
            .Single();

        using var confirm = await client.PostAsJsonAsync(
            "/api/v1/auth/confirmacion-correo",
            new { correo = email, codigo = sent.Code });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        using var login = await AuthTestHelpers.LoginAsync(client, email, Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var tokens = await AuthTestHelpers.ReadTokensAsync(login);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);

        return (accountId, tokens.AccessToken);
    }

    private static async Task<Unit> SeedApprovedUnitAsync(
        IPropertyRepository properties,
        IUnitRepository units,
        Guid ownerId,
        Guid universityId,
        string propertyName)
    {
        var property = Property.Create(
            ownerId,
            propertyName,
            $"Calle {Guid.NewGuid():N}",
            "Copilco",
            PropertyType.Casa,
            universityId,
            19.3335,
            -99.1865,
            null,
            null,
            DateTimeOffset.UtcNow);
        await properties.AddAsync(property);

        var unit = Unit.Restore(
            Guid.NewGuid(),
            property.Id,
            ownerId,
            universityId,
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
            "A 5 min",
            "No fumar",
            [],
            [new UnitPhoto("foto-demo", "image/png", 10, "hash-demo", 0, true, DateTimeOffset.UtcNow)],
            PublicationState.Aprobada,
            DateTimeOffset.UtcNow,
            UnitAvailability.Disponible);
        await units.AddAsync(unit);
        return unit;
    }

    private static async Task<Guid> LinkCoupleAsync(
        HttpClient landlordClient,
        HttpClient studentClient,
        Guid studentId,
        Guid unitId,
        string periodo,
        string repairTitle)
    {
        // Favorito del estudiante
        using var fav = await studentClient.PutAsync($"/api/v1/favoritos/{unitId}", content: null);
        Assert.Equal(HttpStatusCode.NoContent, fav.StatusCode);

        // Chat entre estudiante y arrendador
        using var startConv = await studentClient.PostAsync($"/api/v1/unidades/{unitId}/conversaciones", content: null);
        Assert.Equal(HttpStatusCode.OK, startConv.StatusCode);
        using var convDoc = JsonDocument.Parse(await startConv.Content.ReadAsStringAsync());
        var conversationId = convDoc.RootElement.GetProperty("conversacionId").GetGuid();

        using var msg1 = await studentClient.PostAsJsonAsync(
            $"/api/v1/conversaciones/{conversationId}/mensajes",
            new { texto = "Hola, me interesa la habitación." });
        Assert.Equal(HttpStatusCode.Created, msg1.StatusCode);

        using var msg2 = await landlordClient.PostAsJsonAsync(
            $"/api/v1/conversaciones/{conversationId}/mensajes",
            new { texto = "Claro, te paso el código de invitación." });
        Assert.Equal(HttpStatusCode.Created, msg2.StatusCode);

        // Vínculo de ocupación (M09)
        using var invResp = await landlordClient.GetAsync($"/api/v1/unidades/{unitId}/invitacion");
        Assert.Equal(HttpStatusCode.OK, invResp.StatusCode);
        using var invDoc = JsonDocument.Parse(await invResp.Content.ReadAsStringAsync());
        var code = invDoc.RootElement.GetProperty("codigo").GetString()!;

        using var joinResp = await studentClient.PostAsJsonAsync(
            "/api/v1/unidades/unirse",
            new { codigo = code });
        Assert.Equal(HttpStatusCode.OK, joinResp.StatusCode);

        // Renta + división + pago informativo (M10)
        using var confRent = await landlordClient.PutAsJsonAsync(
            $"/api/v1/unidades/{unitId}/renta/{periodo}",
            new
            {
                rentaTotalMxn = 3500m,
                diaCorte = 15,
                conceptos = new object[]
                {
                    new { nombre = "Renta", esFijo = true },
                    new { nombre = "Mantenimiento", esFijo = true },
                    new { nombre = "Luz", esFijo = false },
                    new { nombre = "Gas", esFijo = false }
                }
            });
        Assert.Equal(HttpStatusCode.OK, confRent.StatusCode);

        using var splitRent = await landlordClient.PutAsJsonAsync(
            $"/api/v1/unidades/{unitId}/renta/{periodo}/division",
            new { metodo = "Igual" });
        Assert.Equal(HttpStatusCode.OK, splitRent.StatusCode);

        var paymentDate = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        using var payment = await landlordClient.PostAsJsonAsync(
            $"/api/v1/unidades/{unitId}/renta/{periodo}/pagos/{studentId}",
            new { montoMxn = 1500m, fechaRecepcion = paymentDate });
        Assert.Equal(HttpStatusCode.Created, payment.StatusCode);

        // Reporte de reparación (M11)
        using var repairForm = new MultipartFormDataContent
        {
            { new StringContent(repairTitle), "titulo" },
            { new StringContent("Detalle del reporte de prueba."), "descripcion" }
        };
        using var repairResp = await studentClient.PostAsync($"/api/v1/unidades/{unitId}/reparaciones", repairForm);
        Assert.Equal(HttpStatusCode.Created, repairResp.StatusCode);

        return conversationId;
    }

    private static Task<HttpResponseMessage> DeleteAccountAsync(HttpClient client, string password)
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, "/api/v1/cuentas/mi-cuenta")
        {
            Content = JsonContent.Create(new
            {
                contrasena = password,
                confirmacionPerdidaInformacion = true
            })
        };
        return client.SendAsync(request);
    }

    private static async Task CleanupMongoScenarioAsync(
        IMongoDatabase database,
        Guid universityId,
        IReadOnlyList<Guid> accountIds)
    {
        var idStrings = accountIds.Select(id => id.ToString("N", CultureInfo.InvariantCulture)).ToArray();

        if (idStrings.Length > 0)
        {
            var idFilter = new BsonDocument("$in", new BsonArray(idStrings));
            await database.GetCollection<BsonDocument>(MongoIdentitySchema.AccountsCollection)
                .DeleteManyAsync(new BsonDocument("_id", idFilter));
            await database.GetCollection<BsonDocument>(MongoIdentitySchema.SessionsCollection)
                .DeleteManyAsync(new BsonDocument(MongoIdentitySchema.SessionsAccountIdField, idFilter));
            await database.GetCollection<BsonDocument>(MongoPublicationSchema.PropertiesCollection)
                .DeleteManyAsync(new BsonDocument("ownerAccountId", idFilter));
            await database.GetCollection<BsonDocument>(MongoPublicationSchema.UnitsCollection)
                .DeleteManyAsync(new BsonDocument("ownerAccountId", idFilter));
            await database.GetCollection<BsonDocument>(MongoOccupancySchema.LinksCollection)
                .DeleteManyAsync(new BsonDocument("tenantAccountId", idFilter));
            await database.GetCollection<BsonDocument>(MongoExplorationSchema.FavoritesCollection)
                .DeleteManyAsync(new BsonDocument("accountId", idFilter));
            await database.GetCollection<BsonDocument>(MongoChatSchema.ConversationsCollection)
                .DeleteManyAsync(new BsonDocument("ownerAccountId", idFilter));
            await database.GetCollection<BsonDocument>(MongoChatSchema.MessagesCollection)
                .DeleteManyAsync(new BsonDocument("senderAccountId", idFilter));
            await database.GetCollection<BsonDocument>(MongoRentalsSchema.PaymentsCollection)
                .DeleteManyAsync(new BsonDocument("tenantAccountId", idFilter));
            await database.GetCollection<BsonDocument>(MongoReparacionesSchema.ReparacionesCollection)
                .DeleteManyAsync(new BsonDocument("reportedByAccountId", idFilter));
            await database.GetCollection<BsonDocument>(MongoNotificationsSchema.NotificationsCollection)
                .DeleteManyAsync(new BsonDocument("recipientAccountId", idFilter));
        }

        await database.GetCollection<BsonDocument>(MongoUniversitySchema.Collection)
            .DeleteOneAsync(new BsonDocument("_id", universityId.ToString("N", CultureInfo.InvariantCulture)));
    }
}
