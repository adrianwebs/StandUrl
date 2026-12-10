using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using StandUrl.Api.Data;
using StandUrl.Api.Data.Entities;
using StandUrl.Api.Services;
using Xunit;

namespace StandUrl.Api.Tests;

/// <summary>
/// API real en memoria (TestServer) con SQLite en memoria en lugar de SQL Server
/// y un Redis simulado. Cubre autenticación por X-Api-Key, aislamiento entre negocios y el upsert.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    public Mock<IRedisService> Redis { get; } = new();

    public ApiFactory()
    {
        // Program.cs lee estos valores al arrancar, antes de que ConfigureWebHost los pueda tocar
        Environment.SetEnvironmentVariable("Jwt__Secret", "test-secret-key-for-integration-tests-0123456789");
        Environment.SetEnvironmentVariable("Jwt__Issuer", "standurl-api-test");
        Environment.SetEnvironmentVariable("Jwt__Audience", "standurl-web-test");
        Environment.SetEnvironmentVariable("App__SiteUrl", "https://standurl.example");
        Environment.SetEnvironmentVariable("RateLimit__IntegrationsMaxRequestsPerMinute", "100000");
        Environment.SetEnvironmentVariable("RateLimit__ApiMaxRequestsPerMinute", "100000");
        Environment.SetEnvironmentVariable("RateLimit__AuthMaxRequestsPerMinute", "100000");

        _connection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            foreach (var d in services.Where(d =>
                         d.ServiceType == typeof(DbContextOptions<AppDbContext>)
                         || d.ServiceType == typeof(DbContextOptions)
                         || (d.ServiceType.IsGenericType
                             && d.ServiceType.GenericTypeArguments.Contains(typeof(AppDbContext))))
                     .ToList())
                services.Remove(d);

            services.AddDbContext<AppDbContext>(o => o.UseSqlite(_connection));

            services.RemoveAll<IRedisService>();
            services.AddSingleton(Redis.Object);
        });
    }

    public void EnsureSchema()
    {
        using var scope = Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
    }

    public async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    /// <summary>Crea un negocio y le añade una clave de API; devuelve (businessId, keyId, clave en claro).</summary>
    public async Task<(Guid BusinessId, Guid KeyId, string Key)> SeedBusinessWithKeyAsync(bool businessActive = true)
    {
        var id = Guid.NewGuid();
        var key = ApiKeyService.Generate();
        var keyId = Guid.NewGuid();
        await WithDbAsync(async db =>
        {
            db.Businesses.Add(new Business
            {
                Id = id, Name = "Negocio " + id.ToString("N")[..6], Slug = "n-" + id.ToString("N"),
                Email = $"{id:N}@test.example", PasswordHash = "x", IsActive = businessActive
            });
            db.ApiKeys.Add(new ApiKey
            {
                Id = keyId, BusinessId = id, Name = "test",
                Prefix = ApiKeyService.GetPrefix(key), KeyHash = ApiKeyService.Hash(key)
            });
            await db.SaveChangesAsync();
            return 0;
        });
        return (id, keyId, key);
    }

    public string AdminToken()
    {
        using var scope = Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IJwtService>()
            .GenerateTokenPair(Guid.NewGuid(), "admin@test.example", "pro", "superadmin").AccessToken;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _connection.Dispose();
    }
}

public class IntegrationApiTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public IntegrationApiTests(ApiFactory factory)
    {
        _factory = factory;
        _factory.EnsureSchema();
        _factory.Redis.Invocations.Clear();
    }

    private HttpClient ClientWithKey(string? key)
    {
        var client = _factory.CreateClient();
        if (key is not null) client.DefaultRequestHeaders.Add("X-Api-Key", key);
        return client;
    }

    private static object Body(string name = "Marco 1", string url = "https://urbangroove.example/m/1", bool? active = null)
        => active is null ? new { name, destinationUrl = url } : new { name, destinationUrl = url, active };

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r)
        => (await r.Content.ReadFromJsonAsync<JsonElement>());

    // ── Autenticación ───────────────────────────────────────────────────────────

    [Fact]
    public async Task SinCabeceraXApiKey_Devuelve401()
    {
        var res = await ClientWithKey(null).GetAsync("/api/integrations/devices/marco-1");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Theory]
    [InlineData("basura")]
    [InlineData("su_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")] // bien formada pero inexistente
    public async Task ClaveInvalida_Devuelve401(string key)
    {
        var res = await ClientWithKey(key).PutAsJsonAsync("/api/integrations/devices/marco-1", Body());
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task ClaveRevocada_Devuelve401()
    {
        var (_, keyId, key) = await _factory.SeedBusinessWithKeyAsync();
        var client = ClientWithKey(key);

        Assert.Equal(HttpStatusCode.Created,
            (await client.PutAsJsonAsync("/api/integrations/devices/marco-1", Body())).StatusCode);

        await _factory.WithDbAsync(async db =>
        {
            var k = await db.ApiKeys.FirstAsync(x => x.Id == keyId);
            k.RevokedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            return 0;
        });

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/integrations/devices/marco-1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PutAsJsonAsync("/api/integrations/devices/marco-1", Body())).StatusCode);
    }

    [Fact]
    public async Task ClaveDeNegocioDesactivado_Devuelve401()
    {
        var (_, _, key) = await _factory.SeedBusinessWithKeyAsync(businessActive: false);
        var res = await ClientWithKey(key).GetAsync("/api/integrations/devices/marco-1");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task UnJwtNoSirveEnIntegraciones()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _factory.AdminToken());

        var res = await client.GetAsync("/api/integrations/devices/marco-1");
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task LastUsedAt_SeActualizaComoMuchoUnaVezPorMinuto()
    {
        var (_, keyId, key) = await _factory.SeedBusinessWithKeyAsync();
        var client = ClientWithKey(key);

        Task<DateTime?> LastUsed() => _factory.WithDbAsync(async db =>
            (await db.ApiKeys.AsNoTracking().FirstAsync(k => k.Id == keyId)).LastUsedAt);

        Assert.Null(await LastUsed());

        await client.GetAsync("/api/integrations/devices/x");
        var first = await LastUsed();
        Assert.NotNull(first);

        await client.GetAsync("/api/integrations/devices/x");
        Assert.Equal(first, await LastUsed()); // dentro del minuto: no se toca

        var old = DateTime.UtcNow.AddMinutes(-5);
        await _factory.WithDbAsync(async db =>
        {
            await db.ApiKeys.Where(k => k.Id == keyId).ExecuteUpdateAsync(s => s.SetProperty(k => k.LastUsedAt, old));
            return 0;
        });
        await client.GetAsync("/api/integrations/devices/x");
        var third = await LastUsed();
        Assert.True(third > old.AddMinutes(4));
    }

    // ── Upsert ──────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Put_EsIdempotente_201LaPrimeraVezY200ConElMismoToken()
    {
        var (businessId, _, key) = await _factory.SeedBusinessWithKeyAsync();
        var client = ClientWithKey(key);

        var first = await client.PutAsJsonAsync("/api/integrations/devices/marco-001", Body("Marco 1"));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var j1 = await JsonOf(first);
        var token = j1.GetProperty("token").GetString()!;

        Assert.Equal(8, token.Length);
        Assert.Equal("marco-001", j1.GetProperty("externalRef").GetString());
        Assert.Equal($"https://standurl.example/t/{token}", j1.GetProperty("url").GetString());
        Assert.Equal("https://urbangroove.example/m/1", j1.GetProperty("destinationUrl").GetString());
        Assert.True(j1.GetProperty("active").GetBoolean());
        Assert.True(j1.TryGetProperty("id", out _));
        Assert.True(j1.TryGetProperty("createdAt", out _));

        var second = await client.PutAsJsonAsync("/api/integrations/devices/marco-001", Body("Marco 1"));
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var j2 = await JsonOf(second);
        Assert.Equal(token, j2.GetProperty("token").GetString());
        Assert.Equal(j1.GetProperty("id").GetGuid(), j2.GetProperty("id").GetGuid());

        // Sin cambios no se invalida Redis
        _factory.Redis.Verify(r => r.InvalidateDeviceAsync(It.IsAny<string>()), Times.Never);

        var count = await _factory.WithDbAsync(db =>
            db.Devices.CountAsync(d => d.BusinessId == businessId && d.ExternalRef == "marco-001"));
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task Put_ConDestinoNuevo_ActualizaGuardaHistorialEInvalidaRedis()
    {
        var (_, _, key) = await _factory.SeedBusinessWithKeyAsync();
        var client = ClientWithKey(key);

        var created = await JsonOf(await client.PutAsJsonAsync("/api/integrations/devices/marco-2",
            Body("Marco 2", "https://urbangroove.example/m/2")));
        var token = created.GetProperty("token").GetString()!;

        var res = await client.PutAsJsonAsync("/api/integrations/devices/marco-2",
            Body("Marco 2 renombrado", "https://urbangroove.example/nuevo", active: false));
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var j = await JsonOf(res);
        Assert.Equal(token, j.GetProperty("token").GetString());
        Assert.Equal("https://urbangroove.example/nuevo", j.GetProperty("destinationUrl").GetString());
        Assert.False(j.GetProperty("active").GetBoolean());

        _factory.Redis.Verify(r => r.InvalidateDeviceAsync(token), Times.Once);

        var (label, history) = await _factory.WithDbAsync(async db =>
        {
            var d = await db.Devices.AsNoTracking().FirstAsync(x => x.Token == token);
            return (d.Label, await db.DestinationHistories.CountAsync(h => h.DeviceId == d.Id));
        });
        Assert.Equal("Marco 2 renombrado", label);
        Assert.Equal(1, history);
    }

    [Fact]
    public async Task Put_SinActive_MantieneElEstadoActual()
    {
        var (_, _, key) = await _factory.SeedBusinessWithKeyAsync();
        var client = ClientWithKey(key);

        await client.PutAsJsonAsync("/api/integrations/devices/marco-3", Body(active: false));
        var res = await JsonOf(await client.PutAsJsonAsync("/api/integrations/devices/marco-3", Body()));

        Assert.False(res.GetProperty("active").GetBoolean());
    }

    // ── Aislamiento entre negocios ──────────────────────────────────────────────

    [Fact]
    public async Task ClaveDeOtroNegocio_NoVeNiTocaLosDispositivosAjenos()
    {
        var (_, _, keyA) = await _factory.SeedBusinessWithKeyAsync();
        var (_, _, keyB) = await _factory.SeedBusinessWithKeyAsync();
        var a = ClientWithKey(keyA);
        var b = ClientWithKey(keyB);

        var createdA = await JsonOf(await a.PutAsJsonAsync("/api/integrations/devices/compartida", Body("de A", "https://a.example/")));
        var tokenA = createdA.GetProperty("token").GetString()!;

        // B no ve el de A
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync("/api/integrations/devices/compartida")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.GetAsync("/api/integrations/devices/compartida/stats")).StatusCode);

        // Con la misma externalRef, B crea un dispositivo propio (no pisa el de A)
        var createdB = await b.PutAsJsonAsync("/api/integrations/devices/compartida", Body("de B", "https://b.example/"));
        Assert.Equal(HttpStatusCode.Created, createdB.StatusCode);
        var tokenB = (await JsonOf(createdB)).GetProperty("token").GetString()!;
        Assert.NotEqual(tokenA, tokenB);

        var stillA = await JsonOf(await a.GetAsync("/api/integrations/devices/compartida"));
        Assert.Equal("https://a.example/", stillA.GetProperty("destinationUrl").GetString());
        Assert.Equal(tokenA, stillA.GetProperty("token").GetString());
    }

    // ── GET y stats ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Get_Devuelve200ConElDispositivoO404()
    {
        var (_, _, key) = await _factory.SeedBusinessWithKeyAsync();
        var client = ClientWithKey(key);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/integrations/devices/no-existe")).StatusCode);

        var created = await JsonOf(await client.PutAsJsonAsync("/api/integrations/devices/marco-4", Body()));
        var got = await client.GetAsync("/api/integrations/devices/marco-4");

        Assert.Equal(HttpStatusCode.OK, got.StatusCode);
        Assert.Equal(created.GetProperty("token").GetString(), (await JsonOf(got)).GetProperty("token").GetString());
    }

    [Fact]
    public async Task Stats_ReutilizaLasInteraccionesExistentes()
    {
        var (_, _, key) = await _factory.SeedBusinessWithKeyAsync();
        var client = ClientWithKey(key);

        var created = await JsonOf(await client.PutAsJsonAsync("/api/integrations/devices/marco-5", Body()));
        var deviceId = created.GetProperty("id").GetGuid();

        var empty = await JsonOf(await client.GetAsync("/api/integrations/devices/marco-5/stats"));
        Assert.Equal(0, empty.GetProperty("totalScans").GetInt32());
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("lastScanAt").ValueKind);

        var last = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        await _factory.WithDbAsync(async db =>
        {
            db.Interactions.AddRange(
                new Interaction { DeviceId = deviceId, Timestamp = last.AddDays(-3), Source = "nfc" },
                new Interaction { DeviceId = deviceId, Timestamp = last, Source = "qr" },
                new Interaction { DeviceId = deviceId, Timestamp = last.AddDays(-1), Source = "nfc" });
            await db.SaveChangesAsync();
            return 0;
        });

        var stats = await JsonOf(await client.GetAsync("/api/integrations/devices/marco-5/stats"));
        Assert.Equal(3, stats.GetProperty("totalScans").GetInt32());
        Assert.Equal("2026-12-01T10:00:00Z", stats.GetProperty("lastScanAt").GetString()); // UTC explícito
    }

    // ── Validación ──────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("con espacio")]
    [InlineData("a%20b")]
    [InlineData("a@b")]
    public async Task Put_ConExternalRefInvalida_Devuelve400(string externalRef)
    {
        var (_, _, key) = await _factory.SeedBusinessWithKeyAsync();
        var res = await ClientWithKey(key).PutAsJsonAsync($"/api/integrations/devices/{externalRef}", Body());
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Put_ConExternalRefDe101Caracteres_Devuelve400()
    {
        var (_, _, key) = await _factory.SeedBusinessWithKeyAsync();
        var res = await ClientWithKey(key).PutAsJsonAsync($"/api/integrations/devices/{new string('a', 101)}", Body());
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,hola")]
    [InlineData("ftp://x.example/a")]
    [InlineData("/relativa")]
    [InlineData("")]
    public async Task Put_ConDestinationUrlInvalida_Devuelve400YNoCreaNada(string url)
    {
        var (businessId, _, key) = await _factory.SeedBusinessWithKeyAsync();
        var res = await ClientWithKey(key).PutAsJsonAsync("/api/integrations/devices/marco-6", Body(url: url));

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(0, await _factory.WithDbAsync(db => db.Devices.CountAsync(d => d.BusinessId == businessId)));
    }

    [Fact]
    public async Task Put_SinNombre_Devuelve400()
    {
        var (_, _, key) = await _factory.SeedBusinessWithKeyAsync();
        var res = await ClientWithKey(key).PutAsJsonAsync("/api/integrations/devices/marco-7",
            new { name = " ", destinationUrl = "https://x.example/" });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    // ── Administración de claves (flujo completo) ───────────────────────────────

    [Fact]
    public async Task Admin_CreaListaYRevocaClaves_ConElFlujoCompleto()
    {
        var (businessId, _, _) = await _factory.SeedBusinessWithKeyAsync();
        var admin = _factory.CreateClient();
        admin.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _factory.AdminToken());

        // Crear: 201 y la clave completa solo aquí
        var created = await admin.PostAsJsonAsync($"/api/admin/businesses/{businessId}/api-keys", new { name = "Urban Groove prod" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var c = await JsonOf(created);
        var key = c.GetProperty("key").GetString()!;
        Assert.True(ApiKeyService.IsWellFormed(key));
        Assert.Equal(key[..8], c.GetProperty("prefix").GetString());
        Assert.Equal("Urban Groove prod", c.GetProperty("name").GetString());
        var keyId = c.GetProperty("id").GetGuid();

        // Solo se guarda el hash
        var stored = await _factory.WithDbAsync(db => db.ApiKeys.AsNoTracking().FirstAsync(k => k.Id == keyId));
        Assert.Equal(ApiKeyService.Hash(key), stored.KeyHash);
        Assert.DoesNotContain(key, stored.KeyHash);

        // Listar: sin la clave
        var listRaw = await (await admin.GetAsync($"/api/admin/businesses/{businessId}/api-keys")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(key, listRaw);
        Assert.Contains(keyId.ToString(), listRaw);

        // La clave nueva funciona
        var integ = ClientWithKey(key);
        Assert.Equal(HttpStatusCode.Created,
            (await integ.PutAsJsonAsync("/api/integrations/devices/flujo-1", Body())).StatusCode);

        // Revocar y ya no funciona
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteAsync($"/api/admin/api-keys/{keyId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await integ.GetAsync("/api/integrations/devices/flujo-1")).StatusCode);
        Assert.NotNull((await _factory.WithDbAsync(db => db.ApiKeys.AsNoTracking().FirstAsync(k => k.Id == keyId))).RevokedAt);
    }

    [Fact]
    public async Task Admin_SinPermisos_NoPuedeGestionarClaves()
    {
        var (businessId, _, key) = await _factory.SeedBusinessWithKeyAsync();

        var anon = await _factory.CreateClient()
            .PostAsJsonAsync($"/api/admin/businesses/{businessId}/api-keys", new { name = "x" });
        Assert.Equal(HttpStatusCode.Unauthorized, anon.StatusCode);

        // Una clave de API tampoco da acceso a /api/admin
        var withKey = await ClientWithKey(key)
            .PostAsJsonAsync($"/api/admin/businesses/{businessId}/api-keys", new { name = "x" });
        Assert.Equal(HttpStatusCode.Unauthorized, withKey.StatusCode);
    }

    [Fact]
    public async Task Admin_CrearClaveConNegocioInexistenteONombreVacio()
    {
        var (businessId, _, _) = await _factory.SeedBusinessWithKeyAsync();
        var admin = _factory.CreateClient();
        admin.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _factory.AdminToken());

        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.PostAsJsonAsync($"/api/admin/businesses/{Guid.NewGuid()}/api-keys", new { name = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PostAsJsonAsync($"/api/admin/businesses/{businessId}/api-keys", new { name = "  " })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await admin.DeleteAsync($"/api/admin/api-keys/{Guid.NewGuid()}")).StatusCode);
    }
}
