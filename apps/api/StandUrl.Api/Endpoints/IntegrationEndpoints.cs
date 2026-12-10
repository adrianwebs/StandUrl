using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using StandUrl.Api.Data;
using StandUrl.Api.Data.Entities;
using StandUrl.Api.Models.Requests;
using StandUrl.Api.Services;

namespace StandUrl.Api.Endpoints;

/// <summary>
/// Endpoints de integración servidor-a-servidor (p. ej. la tienda Urban Groove).
/// Solo se acepta <c>X-Api-Key</c>; todo queda limitado al negocio dueño de la clave.
/// </summary>
public static partial class IntegrationEndpoints
{
    public const string RateLimitPolicy = "integrations";
    private const int MaxNameLength = 200;
    private const int MaxUrlLength = 2048;

    [GeneratedRegex("^[A-Za-z0-9_.:-]{1,100}$")]
    private static partial Regex ExternalRefRegex();

    public static void MapIntegrationEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/integrations")
            .WithTags("Integrations")
            .RequireAuthorization(ApiKeyDefaults.PolicyName)
            .RequireRateLimiting(RateLimitPolicy);

        // ── PUT /api/integrations/devices/{externalRef} — upsert idempotente ─────
        group.MapPut("/devices/{externalRef}", async (
            string externalRef,
            UpsertIntegrationDeviceRequest req,
            ClaimsPrincipal user,
            AppDbContext db,
            ITokenService tokenService,
            IRedisService redis,
            IConfiguration config) =>
        {
            var businessId = GetBusinessId(user);
            if (businessId == Guid.Empty) return Results.Unauthorized();

            if (!IsValidExternalRef(externalRef))
                return Results.BadRequest(new { error = "externalRef debe tener entre 1 y 100 caracteres de [A-Za-z0-9_.:-]." });

            var name = req.Name?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > MaxNameLength)
                return Results.BadRequest(new { error = $"name es obligatorio y admite hasta {MaxNameLength} caracteres." });

            if (!TryValidateDestinationUrl(req.DestinationUrl, out var destinationUrl, out var urlError))
                return Results.BadRequest(new { error = urlError });

            // Dos intentos: el segundo cubre la carrera de dos PUT simultáneos que crean la misma referencia.
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var device = await db.Devices
                    .FirstOrDefaultAsync(d => d.BusinessId == businessId && d.ExternalRef == externalRef);

                if (device is null)
                {
                    var token = await tokenService.GenerateUniqueAsync(async t =>
                        await db.Devices.AnyAsync(d => d.Token == t));

                    device = new Device
                    {
                        BusinessId = businessId,
                        ExternalRef = externalRef,
                        Token = token,
                        Label = name,
                        DestinationUrl = destinationUrl,
                        Status = req.Active == false ? "inactive" : "active",
                        ModelType = "generico"
                    };
                    db.Devices.Add(device);

                    try
                    {
                        await db.SaveChangesAsync();
                    }
                    catch (DbUpdateException) when (attempt == 0)
                    {
                        db.Entry(device).State = EntityState.Detached;
                        continue; // Otro PUT lo creó entre medias: reintentar por la vía de actualización
                    }

                    return Results.Json(ToResponse(device, config), statusCode: StatusCodes.Status201Created);
                }

                var destinationChanged = device.DestinationUrl != destinationUrl;
                var newStatus = req.Active is null ? device.Status : (req.Active.Value ? "active" : "inactive");
                var statusChanged = device.Status != newStatus;

                if (destinationChanged)
                {
                    db.DestinationHistories.Add(new DestinationHistory
                    {
                        DeviceId = device.Id,
                        OldUrl = device.DestinationUrl,
                        NewUrl = destinationUrl
                    });
                    device.DestinationUrl = destinationUrl;
                }

                device.Label = name;
                device.Status = newStatus;

                await db.SaveChangesAsync();

                // El redirect /t/{token} lee de Redis: si cambió el destino (o se activó/desactivó) hay que invalidar.
                if (destinationChanged || statusChanged)
                    await redis.InvalidateDeviceAsync(device.Token);

                return Results.Ok(ToResponse(device, config));
            }

            return Results.Conflict(new { error = "No se pudo crear el dispositivo, inténtalo de nuevo." });
        })
        .WithName("IntegrationUpsertDevice");

        // ── GET /api/integrations/devices/{externalRef} ─────────────────────────
        group.MapGet("/devices/{externalRef}", async (
            string externalRef,
            ClaimsPrincipal user,
            AppDbContext db,
            IConfiguration config) =>
        {
            var businessId = GetBusinessId(user);
            if (businessId == Guid.Empty) return Results.Unauthorized();
            if (!IsValidExternalRef(externalRef)) return Results.NotFound();

            var device = await db.Devices.AsNoTracking()
                .FirstOrDefaultAsync(d => d.BusinessId == businessId && d.ExternalRef == externalRef);

            return device is null ? Results.NotFound() : Results.Ok(ToResponse(device, config));
        })
        .WithName("IntegrationGetDevice");

        // ── GET /api/integrations/devices/{externalRef}/stats ───────────────────
        group.MapGet("/devices/{externalRef}/stats", async (
            string externalRef,
            ClaimsPrincipal user,
            AppDbContext db) =>
        {
            var businessId = GetBusinessId(user);
            if (businessId == Guid.Empty) return Results.Unauthorized();
            if (!IsValidExternalRef(externalRef)) return Results.NotFound();

            var deviceId = await db.Devices.AsNoTracking()
                .Where(d => d.BusinessId == businessId && d.ExternalRef == externalRef)
                .Select(d => (Guid?)d.Id)
                .FirstOrDefaultAsync();

            if (deviceId is null) return Results.NotFound();

            var totalScans = await db.Interactions.CountAsync(i => i.DeviceId == deviceId);
            var lastScanAt = await db.Interactions.AsNoTracking()
                .Where(i => i.DeviceId == deviceId)
                .OrderByDescending(i => i.Timestamp)
                .Select(i => (DateTime?)i.Timestamp)
                .FirstOrDefaultAsync();

            return Results.Ok(new { totalScans, lastScanAt = lastScanAt is null ? (DateTime?)null : AsUtc(lastScanAt.Value) });
        })
        .WithName("IntegrationGetDeviceStats");
    }

    // ── Validación (pública para poder probarla de forma unitaria) ───────────────

    public static bool IsValidExternalRef(string? externalRef)
        => externalRef is not null && ExternalRefRegex().IsMatch(externalRef);

    /// <summary>La URL debe ser absoluta, http o https y con host: nada de javascript:, data:, file:…</summary>
    public static bool TryValidateDestinationUrl(string? input, out string url, out string error)
    {
        url = string.Empty;
        var value = input?.Trim();

        if (string.IsNullOrEmpty(value))
        {
            error = "destinationUrl es obligatorio.";
            return false;
        }
        if (value.Length > MaxUrlLength)
        {
            error = $"destinationUrl admite hasta {MaxUrlLength} caracteres.";
            return false;
        }
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrEmpty(uri.Host))
        {
            error = "destinationUrl debe ser una URL absoluta http o https.";
            return false;
        }

        url = value;
        error = string.Empty;
        return true;
    }

    /// <summary>URL pública del dispositivo: <c>{base}/t/{token}</c>. Base: App:PublicBaseUrl o, si no, App:SiteUrl.</summary>
    public static string BuildPublicUrl(IConfiguration config, string token)
    {
        var baseUrl = config["App:PublicBaseUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) baseUrl = config["App:SiteUrl"];
        if (string.IsNullOrWhiteSpace(baseUrl)) baseUrl = "http://localhost:3000";
        return $"{baseUrl.Trim().TrimEnd('/')}/t/{token}";
    }

    private static object ToResponse(Device d, IConfiguration config) => new
    {
        id = d.Id,
        externalRef = d.ExternalRef,
        token = d.Token,
        url = BuildPublicUrl(config, d.Token),
        destinationUrl = d.DestinationUrl,
        active = d.Status == "active",
        createdAt = AsUtc(d.CreatedAt)
    };

    /// <summary>EF devuelve las fechas con Kind=Unspecified (se serializarían sin "Z"); en BD son siempre UTC.</summary>
    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static Guid GetBusinessId(ClaimsPrincipal user)
        => Guid.TryParse(user.FindFirstValue(ApiKeyDefaults.BusinessIdClaim), out var id) ? id : Guid.Empty;
}
