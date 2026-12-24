using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Mediateca.Core.Domain;
using Mediateca.Data;
using Mediateca.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;

namespace Mediateca.Tests;

public sealed partial class HttpServerTests
{
    private static ServerOptions TokenOptions() => new()
    {
        UseHttps = false,
        ApiToken = TestToken,
        WebDavEnabled = false,
    };

    private static ServerOptions GuardResult(
        string? token = null,
        bool webDavEnabled = false,
        string? passwordHash = null,
        string? password = null) =>
        MediatecaServer.ApplyNonLoopbackGuards(new ServerOptions
        {
            BindAddress = NonLoopbackBind,
            ApiToken = token ?? string.Empty,
            WebDavEnabled = webDavEnabled,
            WebDavPasswordHash = passwordHash ?? string.Empty,
            WebDavPassword = password ?? string.Empty,
        });

    private static Task<HttpResponseMessage> PostSessionAsync(HttpClient http, Uri baseUri, string token) =>
        http.PostAsync(
            new Uri(baseUri, "/api/session"),
            new StringContent($$"""{"token":"{{token}}"}""", Encoding.UTF8, "application/json"));

    private static void AssertCookieFlags(string cookie)
    {
        var lowercase = cookie.ToLowerInvariant();
        Assert.Contains("mediateca_token=" + TestToken, lowercase);
        Assert.Contains("secure", lowercase);
        Assert.Contains("httponly", lowercase);
        Assert.Contains("samesite=strict", lowercase);
        Assert.Contains("path=/api", lowercase);
    }

    private static void SeedCatalog(SqliteMediaStore store)
    {
        store.UpsertChannel(new Channel { Id = 1, Title = "Sorgente" });
        store.Upsert(new MediaItem { ChannelId = 1, MessageId = 1, Name = "Film.mkv", Kind = MediaKind.Movie, Size = FilmSize });
        store.Upsert(new MediaItem { ChannelId = 1, MessageId = 2, Name = "Serie.mkv", Kind = MediaKind.Series, Size = SerieSize });
    }

    private static async Task WithServerAsync(
        ServerOptions options,
        Func<string, HttpClient, Task> use,
        Action<SqliteMediaStore>? seed = null)
    {
        var directory = NewTempDirectory();
        try
        {
            var database = Migrated(directory);
            seed?.Invoke(new SqliteMediaStore(database));
            await WithAppAsync(MediatecaServer.Build(options, database), use);
        }
        finally
        {
            Cleanup(directory);
        }
    }

    private static async Task WithAppAsync(WebApplication app, Func<string, HttpClient, Task> use)
    {
        try
        {
            using var http = new HttpClient();
            await use(await StartAsync(app), http);
        }
        finally
        {
            await StopAsync(app);
        }
    }

    /// <summary>Avvia l'app su una porta loopback dinamica e restituisce la base URL reale.</summary>
    private static async Task<string> StartAsync(WebApplication app)
    {
        var previousUrls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
        Environment.SetEnvironmentVariable("ASPNETCORE_URLS", "http://127.0.0.1:0");
        try
        {
            await app.StartAsync();
        }
        finally
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_URLS", previousUrls);
        }

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            var url = app.Urls.FirstOrDefault(static candidate => !candidate.EndsWith(":0", StringComparison.Ordinal));
            if (url is not null)
            {
                return url.TrimEnd('/');
            }

            await Task.Delay(20);
        }

        return app.Urls.First().TrimEnd('/');
    }

    private static async Task StopAsync(WebApplication app)
    {
        await app.StopAsync();
        await app.DisposeAsync();
    }

    private static MediatecaDatabase Migrated(string directory)
    {
        var database = new MediatecaDatabase(Path.Combine(directory, "mediateca.db"));
        database.Migrate();
        return database;
    }

    private static int FreeLoopbackPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    private static string NewTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "mediateca-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void Cleanup(string directory)
    {
        SqliteConnection.ClearAllPools();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (!Directory.Exists(directory))
                {
                    return;
                }

                Directory.Delete(directory, recursive: true);
                return;
            }
            catch (IOException)
            {
                Thread.Sleep(50);
            }
            catch (UnauthorizedAccessException)
            {
                Thread.Sleep(50);
            }
        }
    }
}
