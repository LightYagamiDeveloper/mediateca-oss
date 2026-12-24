using System.IO;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Mediateca.Server;

namespace Mediateca.Tests;

public sealed partial class HttpServerTests
{
    /// <summary>Il POST su <c>/api/session</c> imposta un cookie Secure e il cookie autorizza le API.</summary>
    [Fact]
    public async Task ApiSession_ImpostaCookieSecureEAutorizza() =>
        await WithServerAsync(TokenOptions(), async (baseUrl, http) =>
        {
            using var session = await PostSessionAsync(http, new Uri(baseUrl), TestToken);
            Assert.Equal(HttpStatusCode.NoContent, session.StatusCode);
            var cookie = Assert.Single(session.Headers.GetValues(SetCookieHeader));
            AssertCookieFlags(cookie);

            using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/stats");
            request.Headers.Add("Cookie", cookie.Split(';')[0]);
            using var authorized = await http.SendAsync(request, TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, authorized.StatusCode);
        });

    /// <summary>Un token errato non genera il cookie, sia per lunghezza diversa sia a parità di lunghezza.</summary>
    [Fact]
    public async Task ApiSession_RifiutaTokenErrato() =>
        await WithServerAsync(TokenOptions(), async (baseUrl, http) =>
        {
            foreach (var supplied in invalidTokens)
            {
                using var response = await PostSessionAsync(http, new Uri(baseUrl), supplied);
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                Assert.False(response.Headers.Contains(SetCookieHeader));
            }
        });

    /// <summary>Senza token configurato la sessione non è necessaria e non imposta cookie.</summary>
    [Fact]
    public async Task ApiSession_SenzaTokenConfiguratoNonImpostaCookie() =>
        await WithServerAsync(
            new ServerOptions { UseHttps = false, WebDavEnabled = false },
            async (baseUrl, http) =>
            {
                using var session = await PostSessionAsync(http, new Uri(baseUrl), "qualsiasi");
                Assert.Equal(HttpStatusCode.NoContent, session.StatusCode);
                Assert.False(session.Headers.Contains(SetCookieHeader));
                using var stats = await http.GetAsync($"{baseUrl}/api/stats");
                Assert.Equal(HttpStatusCode.OK, stats.StatusCode);
            });

    /// <summary>Un corpo JSON malformato produce 400 e non interrompe il server.</summary>
    [Fact]
    public async Task ApiSession_JsonMalformatoRestituisceBadRequest() =>
        await WithServerAsync(TokenOptions(), async (baseUrl, http) =>
        {
            using var response = await http.PostAsync(
                $"{baseUrl}/api/session",
                new StringContent("{non-json", Encoding.UTF8, "application/json"));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.False(response.Headers.Contains(SetCookieHeader));
        });

    /// <summary><c>/api/items</c> applica filtri e limite, e richiede il token quando configurato.</summary>
    [Fact]
    public async Task ApiItems_FiltraERestituisceCatalogo() =>
        await WithServerAsync(TokenOptions(), async (baseUrl, http) =>
        {
            using var anonymous = await http.GetAsync($"{baseUrl}/api/items");
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

            using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/items?q=Film&kind=Movie&limit=1");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestToken);
            using var authorized = await http.SendAsync(request, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, authorized.StatusCode);
            var body = await authorized.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Contains("Film.mkv", body);
            Assert.DoesNotContain("Serie.mkv", body);
        }, SeedCatalog);

    /// <summary>Un bind loopback non è soggetto ai vincoli di rete.</summary>
    [Fact]
    public void ApplyNonLoopbackGuards_LoopbackRestituisceLeStesseOpzioni()
    {
        var options = new ServerOptions { BindAddress = "localhost", WebDavEnabled = true };
        Assert.Same(options, MediatecaServer.ApplyNonLoopbackGuards(options));
    }

    /// <summary>Senza token API l'ascolto resta su loopback e senza credenziali il WebDAV si disattiva.</summary>
    [Fact]
    public void ApplyNonLoopbackGuards_SenzaTokenLimitaALoopbackEDisattivaWebDav()
    {
        var result = GuardResult(webDavEnabled: true);

        Assert.Equal("127.0.0.1", result.BindAddress);
        Assert.False(result.WebDavEnabled);
        Assert.True(result.WebDavRequireAuth);
    }

    /// <summary>Con token API il bind resta sulla rete, ma il WebDAV richiede credenziali.</summary>
    [Fact]
    public void ApplyNonLoopbackGuards_ConTokenMantieneBindEDisattivaWebDavSenzaCredenziali()
    {
        var result = GuardResult(token: TestToken, webDavEnabled: true);

        Assert.Equal(NonLoopbackBind, result.BindAddress);
        Assert.False(result.WebDavEnabled);
        Assert.True(result.WebDavRequireAuth);
    }

    /// <summary>L'hash WebDAV abilita l'area sulla rete e impone l'autenticazione.</summary>
    [Fact]
    public void ApplyNonLoopbackGuards_ConHashWebDavAbilitaArea()
    {
        var result = GuardResult(token: TestToken, webDavEnabled: true, passwordHash: "hash");

        Assert.Equal(NonLoopbackBind, result.BindAddress);
        Assert.True(result.WebDavEnabled);
        Assert.True(result.WebDavRequireAuth);
    }

    /// <summary>Anche la password in chiaro conta come credenziale WebDAV.</summary>
    [Fact]
    public void ApplyNonLoopbackGuards_ConPasswordWebDavAbilitaArea()
    {
        var result = GuardResult(token: TestToken, webDavEnabled: true, password: "parola");

        Assert.True(result.WebDavEnabled);
        Assert.True(result.WebDavRequireAuth);
    }

    /// <summary>Gli avvisi di guardia vengono scritti solo quando i vincoli sono stati applicati.</summary>
    [Fact]
    public async Task WriteGuardWarnings_SegnalaSoloIVincoliApplicati()
    {
        using var writer = new StringWriter();
        var guarded = GuardResult(webDavEnabled: true);

        await MediatecaServer.WriteGuardWarningsAsync(writer, NonLoopbackBind, guarded, webDavRequested: true);

        var output = writer.ToString();
        Assert.Contains($"bind {NonLoopbackBind} senza token API", output);
        Assert.Contains("senza credenziali WebDAV", output);
    }

    /// <summary>Senza vincoli non viene scritto alcun avviso.</summary>
    [Fact]
    public async Task WriteGuardWarnings_SenzaVincoliNonScriveNulla()
    {
        using var writer = new StringWriter();
        var options = new ServerOptions { BindAddress = "localhost", WebDavEnabled = true };

        await MediatecaServer.WriteGuardWarningsAsync(writer, "localhost", options, webDavRequested: true);

        Assert.Equal(string.Empty, writer.ToString());
    }
}
