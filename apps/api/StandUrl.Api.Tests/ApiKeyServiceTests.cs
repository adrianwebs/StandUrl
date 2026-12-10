using Microsoft.Extensions.Configuration;
using StandUrl.Api.Endpoints;
using StandUrl.Api.Services;
using Xunit;

namespace StandUrl.Api.Tests;

public class ApiKeyServiceTests
{
    [Fact]
    public void Generate_TieneFormatoSuMasAlMenos40CaracteresAleatorios()
    {
        var key = ApiKeyService.Generate();

        Assert.StartsWith("su_", key);
        Assert.True(key.Length >= 3 + 40, $"Longitud insuficiente: {key.Length}");
        Assert.All(key[3..], c => Assert.True(char.IsAsciiLetterOrDigit(c)));
        Assert.True(ApiKeyService.IsWellFormed(key));
    }

    [Fact]
    public void Generate_NoRepiteClaves()
    {
        var keys = Enumerable.Range(0, 200).Select(_ => ApiKeyService.Generate()).ToHashSet();
        Assert.Equal(200, keys.Count);
    }

    [Fact]
    public void Hash_EsSha256HexadecimalMinusculaYDeterminista()
    {
        // SHA-256("abc") es un vector de prueba conocido
        Assert.Equal(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            ApiKeyService.Hash("abc"));

        var key = ApiKeyService.Generate();
        var hash = ApiKeyService.Hash(key);
        Assert.Equal(64, hash.Length);
        Assert.Equal(hash, ApiKeyService.Hash(key));
        Assert.NotEqual(hash, ApiKeyService.Hash(key + "x"));
        Assert.DoesNotContain(key, hash);
    }

    [Fact]
    public void GetPrefix_DevuelveLosPrimeros8Caracteres()
    {
        var key = ApiKeyService.Generate();
        Assert.Equal(key[..8], ApiKeyService.GetPrefix(key));
        Assert.Equal(8, ApiKeyService.GetPrefix(key).Length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("su_")]
    [InlineData("su_corta")]
    [InlineData("xx_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]                 // prefijo incorrecto
    [InlineData("su_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]                      // 39 caracteres tras su_
    [InlineData("su_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa-aaaa")]                // carácter no permitido
    [InlineData("su_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa aaaa")]                // espacio
    public void IsWellFormed_RechazaClavesMalFormadas(string? key)
    {
        Assert.False(ApiKeyService.IsWellFormed(key));
    }

    [Fact]
    public void IsWellFormed_AceptaExactamente40CaracteresTrasElPrefijo()
    {
        Assert.True(ApiKeyService.IsWellFormed("su_" + new string('a', 40)));
        Assert.False(ApiKeyService.IsWellFormed("su_" + new string('a', 39)));
    }

    // ── Validación de los endpoints de integración ───────────────────────────────

    [Theory]
    [InlineData("marco-001")]
    [InlineData("A")]
    [InlineData("UG_2026.12:ped-77")]
    public void ExternalRef_AceptaValoresValidos(string value)
    {
        Assert.True(IntegrationEndpoints.IsValidExternalRef(value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("con espacio")]
    [InlineData("con/barra")]
    [InlineData("acentó")]
    [InlineData("emoji😀")]
    [InlineData("a?b")]
    [InlineData("a#b")]
    public void ExternalRef_RechazaValoresInvalidos(string? value)
    {
        Assert.False(IntegrationEndpoints.IsValidExternalRef(value));
    }

    [Fact]
    public void ExternalRef_AdmiteHasta100Caracteres()
    {
        Assert.True(IntegrationEndpoints.IsValidExternalRef(new string('a', 100)));
        Assert.False(IntegrationEndpoints.IsValidExternalRef(new string('a', 101)));
    }

    [Theory]
    [InlineData("https://urbangroove.example/cuadros/42")]
    [InlineData("http://urbangroove.example")]
    [InlineData("HTTPS://urbangroove.example/a?b=1#c")]
    public void DestinationUrl_AceptaHttpYHttps(string url)
    {
        Assert.True(IntegrationEndpoints.TryValidateDestinationUrl(url, out var clean, out var error));
        Assert.Equal(url, clean);
        Assert.Equal(string.Empty, error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("javascript:alert(1)")]
    [InlineData("JaVaScRiPt:alert(1)")]
    [InlineData("data:text/html,<script>alert(1)</script>")]
    [InlineData("file:///C:/Windows/win.ini")]
    [InlineData("ftp://urbangroove.example/x")]
    [InlineData("/ruta/relativa")]
    [InlineData("urbangroove.example/sin-esquema")]
    [InlineData("https://")]
    public void DestinationUrl_RechazaTodoLoQueNoSeaHttpHttpsAbsoluta(string? url)
    {
        Assert.False(IntegrationEndpoints.TryValidateDestinationUrl(url, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void DestinationUrl_RechazaUrlsDemasiadoLargas()
    {
        var url = "https://urbangroove.example/" + new string('a', 2100);
        Assert.False(IntegrationEndpoints.TryValidateDestinationUrl(url, out _, out _));
    }

    [Theory]
    [InlineData("https://standurl.com", "https://standurl.com/t/AbCd1234")]
    [InlineData("https://standurl.com/", "https://standurl.com/t/AbCd1234")]
    public void BuildPublicUrl_UsaLaBaseConfigurada(string baseUrl, string expected)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["App:SiteUrl"] = baseUrl })
            .Build();

        Assert.Equal(expected, IntegrationEndpoints.BuildPublicUrl(config, "AbCd1234"));
    }

    [Fact]
    public void BuildPublicUrl_PublicBaseUrlTienePrioridadSobreSiteUrl()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["App:SiteUrl"] = "https://standurl.webadir.es",
                ["App:PublicBaseUrl"] = "https://standurl.com"
            })
            .Build();

        Assert.Equal("https://standurl.com/t/AbCd1234", IntegrationEndpoints.BuildPublicUrl(config, "AbCd1234"));
    }
}
