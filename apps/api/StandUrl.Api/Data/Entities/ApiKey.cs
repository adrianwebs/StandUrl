namespace StandUrl.Api.Data.Entities;

/// <summary>
/// Clave de API de un negocio para integraciones servidor-a-servidor.
/// La clave en claro NUNCA se guarda: solo su hash SHA-256 y un prefijo para identificarla.
/// </summary>
public class ApiKey
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid BusinessId { get; set; }
    public Business Business { get; set; } = null!;

    public string Name { get; set; } = string.Empty;
    /// <summary>Primeros 8 caracteres de la clave (p. ej. "su_aB3dE"), solo para mostrarla.</summary>
    public string Prefix { get; set; } = string.Empty;
    /// <summary>SHA-256 de la clave completa, en hexadecimal minúscula (64 caracteres).</summary>
    public string KeyHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastUsedAt { get; set; }
    public DateTime? RevokedAt { get; set; }
}
