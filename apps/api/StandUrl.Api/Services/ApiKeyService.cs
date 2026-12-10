using System.Security.Cryptography;
using System.Text;

namespace StandUrl.Api.Services;

/// <summary>
/// Utilidades puras para claves de API: generación, hash y validación de formato.
/// Formato: <c>su_</c> + 48 caracteres base62 aleatorios criptográficamente seguros.
/// </summary>
public static class ApiKeyService
{
    public const string KeyPrefix = "su_";
    public const int RandomLength = 48;
    public const int MinRandomLength = 40;
    public const int MaxKeyLength = 128;
    public const int DisplayPrefixLength = 8;

    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    /// <summary>Genera una clave nueva (la única vez que existe en claro).</summary>
    public static string Generate() => KeyPrefix + RandomNumberGenerator.GetString(Alphabet, RandomLength);

    /// <summary>SHA-256 de la clave en hexadecimal minúscula (64 caracteres).</summary>
    public static string Hash(string key)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    /// <summary>Primeros 8 caracteres de la clave, para mostrarla en listados.</summary>
    public static string GetPrefix(string key)
        => key.Length <= DisplayPrefixLength ? key : key[..DisplayPrefixLength];

    /// <summary>
    /// Comprueba el formato (sin tocar la base de datos) para descartar rápido basura:
    /// empieza por <c>su_</c>, tiene al menos 40 caracteres tras el prefijo y solo [A-Za-z0-9].
    /// </summary>
    public static bool IsWellFormed(string? key)
    {
        if (string.IsNullOrEmpty(key) || key.Length > MaxKeyLength) return false;
        if (!key.StartsWith(KeyPrefix, StringComparison.Ordinal)) return false;
        if (key.Length - KeyPrefix.Length < MinRandomLength) return false;

        for (var i = KeyPrefix.Length; i < key.Length; i++)
        {
            var c = key[i];
            if (!(char.IsAsciiLetterOrDigit(c))) return false;
        }
        return true;
    }
}
