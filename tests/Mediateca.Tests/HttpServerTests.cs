using System.IO;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using Mediateca.Core.Domain;
using Mediateca.Data;
using Mediateca.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;

namespace Mediateca.Tests;

/// <summary>Test del server HTTP locale: health, protezione delle API e area WebDAV.</summary>
public sealed partial class HttpServerTests
{
    private const string TestToken = "token-di-prova";

    private const string SetCookieHeader = "Set-Cookie";

    private const string NonLoopbackBind = "0.0.0.0";

    private const int FilmSize = 100;

    private const int SerieSize = 200;

    private static readonly string[] invalidTokens = ["corto", "token-di-prova-X"];

    /// <summary><c>/health</c> risponde 200 con il JSON di stato e la versione dello schema.</summary>
    [Fact]
    public async Task Health_RispondeOkConJson()
    {
        var directory = NewTempDirectory();
        try
        {
            var database = Migrated(directory);
            var app = MediatecaServer.Build(
                new ServerOptions { UseHttps = false, WebDavEnabled = false },
                database);

            try
            {
                var baseUrl = await StartAsync(app);
                using var http = new HttpClient();

                using var response = await http.GetAsync($"{baseUrl}/health", TestContext.Current.CancellationToken);

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.StartsWith("application/json", response.Content.Headers.ContentType?.MediaType);

                var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
                Assert.Contains("\"status\":\"ok\"", body);
                Assert.Contains($"\"schema\":{MediatecaDatabase.SchemaVersion}", body);
                Assert.DoesNotContain("tier", body);
            }
            finally
            {
                await StopAsync(app);
            }
        }
        finally
        {
            Cleanup(directory);
        }
    }

    /// <summary>Gli header di sicurezza HTTPS sono presenti anche sulla risposta pubblica.</summary>
    [Fact]
    public async Task SecurityHeaders_PresentiSuHealth()
    {
        var directory = NewTempDirectory();
        try
        {
            var database = Migrated(directory);
            var app = MediatecaServer.Build(
                new ServerOptions { UseHttps = false, WebDavEnabled = false },
                database);

            try
            {
                var baseUrl = await StartAsync(app);
                using var http = new HttpClient();

                using var response = await http.GetAsync($"{baseUrl}/health", TestContext.Current.CancellationToken);

                Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").First());
                Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").First());
                Assert.Equal("strict-origin-when-cross-origin", response.Headers.GetValues("Referrer-Policy").First());
                Assert.Equal("max-age=31536000; includeSubDomains; preload",
                    response.Headers.GetValues("Strict-Transport-Security").First());

                var csp = response.Headers.GetValues("Content-Security-Policy").First();
                Assert.Contains("upgrade-insecure-requests", csp);
                Assert.DoesNotContain("http://", csp);
            }
            finally
            {
                await StopAsync(app);
            }
        }
        finally
        {
            Cleanup(directory);
        }
    }

    /// <summary>Il token protegge le API dati ma non <c>/health</c>.</summary>
    [Fact]
    public async Task ApiToken_ProteggeLeApiDati()
    {
        var directory = NewTempDirectory();
        try
        {
            var database = Migrated(directory);
            var store = new SqliteMediaStore(database);
            store.UpsertChannel(new Channel { Id = 1, Title = "Sorgente", IsSource = true });
            store.Upsert(new MediaItem { ChannelId = 1, MessageId = 1, Name = "Film.mkv", Kind = MediaKind.Movie, Size = 1200 });

            var app = MediatecaServer.Build(
                new ServerOptions { UseHttps = false, ApiToken = "token-di-prova", WebDavEnabled = false },
                database);

            try
            {
                var baseUrl = await StartAsync(app);
                using var http = new HttpClient();

                using var health = await http.GetAsync($"{baseUrl}/health", TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.OK, health.StatusCode);

                using var anonymous = await http.GetAsync($"{baseUrl}/api/stats", TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

                using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/stats");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "token-di-prova");
                using var authorized = await http.SendAsync(request, TestContext.Current.CancellationToken);

                Assert.Equal(HttpStatusCode.OK, authorized.StatusCode);
                var body = await authorized.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
                Assert.Contains("\"items\":1", body);
                Assert.Contains("\"channels\":1", body);
            }
            finally
            {
                await StopAsync(app);
            }
        }
        finally
        {
            Cleanup(directory);
        }
    }

    /// <summary>L'area WebDAV chiede le credenziali Basic quando è configurata la password.</summary>
    [Fact]
    public async Task WebDav_RichiedeAutenticazioneBasic()
    {
        var directory = NewTempDirectory();
        try
        {
            var database = Migrated(directory);
            var app = MediatecaServer.Build(
                new ServerOptions
                {
                    UseHttps = false,
                    WebDavEnabled = true,
                    WebDavRequireAuth = true,
                    WebDavUser = "utente",
                    WebDavPassword = "parola",
                },
                database);

            try
            {
                var baseUrl = await StartAsync(app);
                using var http = new HttpClient();

                using var anonymous = await http.SendAsync(new HttpRequestMessage(HttpMethod.Options, $"{baseUrl}/dav/"), TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
                Assert.Contains("Basic realm=\"Mediateca\"", anonymous.Headers.WwwAuthenticate.ToString());

                using var request = new HttpRequestMessage(HttpMethod.Options, $"{baseUrl}/dav/");
                request.Headers.Authorization = new AuthenticationHeaderValue(
                    "Basic",
                    Convert.ToBase64String(Encoding.UTF8.GetBytes("utente:parola")));
                using var authorized = await http.SendAsync(request, TestContext.Current.CancellationToken);

                Assert.Equal(HttpStatusCode.OK, authorized.StatusCode);
                Assert.Equal("1", authorized.Headers.GetValues("DAV").Single());
            }
            finally
            {
                await StopAsync(app);
            }
        }
        finally
        {
            Cleanup(directory);
        }
    }
}
