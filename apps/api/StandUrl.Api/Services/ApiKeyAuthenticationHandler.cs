using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StandUrl.Api.Data;

namespace StandUrl.Api.Services;

public static class ApiKeyDefaults
{
    public const string Scheme = "ApiKey";
    public const string HeaderName = "X-Api-Key";
    public const string PolicyName = "ApiKey";
    /// <summary>Claim con el BusinessId dueño de la clave.</summary>
    public const string BusinessIdClaim = "business_id";
    public const string ApiKeyIdClaim = "api_key_id";
}

public class ApiKeyAuthenticationOptions : AuthenticationSchemeOptions
{
    /// <summary>Intervalo mínimo entre actualizaciones de LastUsedAt de una misma clave.</summary>
    public TimeSpan LastUsedUpdateInterval { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Autenticación por cabecera <c>X-Api-Key</c>. Busca la clave por su hash SHA-256,
/// rechaza las revocadas (y las de negocios desactivados) y deja el BusinessId en los claims.
/// Sin clave, o con una clave que no vale, la petición termina en 401.
/// </summary>
public class ApiKeyAuthenticationHandler(
    IOptionsMonitor<ApiKeyAuthenticationOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    AppDbContext db)
    : AuthenticationHandler<ApiKeyAuthenticationOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(ApiKeyDefaults.HeaderName, out var values))
            return AuthenticateResult.NoResult();

        var key = values.ToString().Trim();
        if (!ApiKeyService.IsWellFormed(key))
            return AuthenticateResult.Fail("Clave de API no válida.");

        var hash = ApiKeyService.Hash(key);
        var apiKey = await db.ApiKeys
            .AsNoTracking()
            .Where(k => k.KeyHash == hash)
            .Select(k => new { k.Id, k.BusinessId, k.RevokedAt, k.LastUsedAt, BusinessActive = k.Business.IsActive })
            .FirstOrDefaultAsync(Context.RequestAborted);

        if (apiKey is null || apiKey.RevokedAt is not null || !apiKey.BusinessActive)
            return AuthenticateResult.Fail("Clave de API no válida.");

        // LastUsedAt como mucho una vez por intervalo, sin tracking y sin bloquear la petición si falla.
        var now = DateTime.UtcNow;
        var threshold = now - Options.LastUsedUpdateInterval;
        if (apiKey.LastUsedAt is null || apiKey.LastUsedAt < threshold)
        {
            try
            {
                await db.ApiKeys
                    .Where(k => k.Id == apiKey.Id && (k.LastUsedAt == null || k.LastUsedAt < threshold))
                    .ExecuteUpdateAsync(s => s.SetProperty(k => k.LastUsedAt, now), Context.RequestAborted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Logger.LogWarning(ex, "No se pudo actualizar LastUsedAt de la clave {KeyId}", apiKey.Id);
            }
        }

        var claims = new[]
        {
            new Claim(ApiKeyDefaults.BusinessIdClaim, apiKey.BusinessId.ToString()),
            new Claim(ApiKeyDefaults.ApiKeyIdClaim, apiKey.Id.ToString()),
        };
        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name);
        return AuthenticateResult.Success(ticket);
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = ApiKeyDefaults.Scheme;
        return Task.CompletedTask;
    }
}
