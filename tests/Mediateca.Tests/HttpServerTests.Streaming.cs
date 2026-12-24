using System.IO;
using System.Net;
using System.Net.Http.Headers;
using Mediateca.Core.Domain;
using Mediateca.Data;
using Mediateca.Server;

namespace Mediateca.Tests;

public sealed partial class HttpServerTests
{
    /// <summary><see cref="MediatecaServer.RunAsync"/> serve <c>/health</c> fino alla cancellazione.</summary>
    [Fact]
    public async Task RunAsync_ServeHealthFinoAllaCancellazione()
    {
        var directory = NewTempDirectory();
        var previousUrls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
        var port = FreeLoopbackPort();
        Environment.SetEnvironmentVariable("ASPNETCORE_URLS", $"http://127.0.0.1:{port}");
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(60));

        try
        {
            var database = Migrated(directory);
            var run = MediatecaServer.RunAsync(
                new ServerOptions { UseHttps = false, BindAddress = "127.0.0.1", Port = port, WebDavEnabled = false },
                database,
                cancellation.Token);

            using var http = new HttpClient();
            string? body = null;
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (body is null && DateTime.UtcNow < deadline)
            {
                try
                {
                    using var response = await http.GetAsync($"http://127.0.0.1:{port}/health", TestContext.Current.CancellationToken);
                    if (response.StatusCode == HttpStatusCode.OK)
                    {
                        body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
                        break;
                    }
                }
                catch (HttpRequestException)
                {
                    // Il listener non è ancora pronto: si riprova.
                }

                await Task.Delay(50, TestContext.Current.CancellationToken);
            }

            Assert.NotNull(body);
            Assert.Contains("\"status\":\"ok\"", body);

            cancellation.Cancel();
            try
            {
                await run.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
            }
            catch (OperationCanceledException)
            {
                // Atteso quando il token annulla l'attesa della chiusura.
            }

            Assert.True(run.IsCompleted);
        }
        finally
        {
            cancellation.Cancel();
            Environment.SetEnvironmentVariable("ASPNETCORE_URLS", previousUrls);
            Cleanup(directory);
        }
    }

    /// <summary>Lo streaming serve i byte con supporto Range: 200 pieno, 206 parziale, 416 fuori misura.</summary>
    [Fact]
    public async Task Stream_ServeByteConSupportoRange()
    {
        var directory = NewTempDirectory();
        try
        {
            var database = Migrated(directory);
            var store = new SqliteMediaStore(database);
            store.UpsertChannel(new Channel { Id = 1, Title = "Sorgente" });
            var bytes = Enumerable.Range(0, 1024).Select(static index => (byte)(index % 256)).ToArray();
            File.WriteAllBytes(Path.Combine(directory, "media.bin"), bytes);
            var itemId = store.Upsert(new MediaItem
            {
                ChannelId = 1,
                MessageId = 7,
                Name = "media.bin",
                Size = bytes.Length,
            });
            var source = new LocalMediaFileSource(directory);
            var app = MediatecaServer.Build(
                new ServerOptions { UseHttps = false, WebDavEnabled = true },
                database,
                contentRoot: null,
                fileSource: source);

            try
            {
                var baseUrl = await StartAsync(app);
                using var http = new HttpClient();

                using var full = await http.GetAsync($"{baseUrl}/api/items/{itemId}/stream", TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.OK, full.StatusCode);
                Assert.Equal(bytes, await full.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
                Assert.Equal("bytes", full.Headers.GetValues("Accept-Ranges").Single());

                using var partialRequest = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/items/{itemId}/stream");
                partialRequest.Headers.Range = new RangeHeaderValue(100, 199);
                using var partial = await http.SendAsync(partialRequest, TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.PartialContent, partial.StatusCode);
                Assert.Equal("bytes 100-199/1024", partial.Content.Headers.ContentRange!.ToString());
                Assert.Equal(bytes[100..200], await partial.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));

                using var unsatisfiableRequest = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/items/{itemId}/stream");
                unsatisfiableRequest.Headers.Range = new RangeHeaderValue(5000, 6000);
                using var unsatisfiable = await http.SendAsync(unsatisfiableRequest, TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.RequestedRangeNotSatisfiable, unsatisfiable.StatusCode);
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

    /// <summary>Un nome che punta fuori dalla radice non viene mai aperto.</summary>
    [Fact]
    public async Task Stream_NonEsceDallaRadiceDellaSorgente()
    {
        var directory = NewTempDirectory();
        try
        {
            var outside = Path.Combine(Path.GetTempPath(), "mediateca-tests", Guid.NewGuid().ToString("N") + ".txt");
            Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
            await File.WriteAllTextAsync(outside, "segreto", TestContext.Current.CancellationToken);

            var database = Migrated(directory);
            var store = new SqliteMediaStore(database);
            store.UpsertChannel(new Channel { Id = 1, Title = "Sorgente" });
            var itemId = store.Upsert(new MediaItem
            {
                ChannelId = 1,
                MessageId = 8,
                Name = "..\\..\\" + Path.GetFileName(outside),
                Size = 7,
            });
            var source = new LocalMediaFileSource(directory);
            var app = MediatecaServer.Build(
                new ServerOptions { UseHttps = false, WebDavEnabled = true },
                database,
                contentRoot: null,
                fileSource: source);

            try
            {
                var baseUrl = await StartAsync(app);
                using var http = new HttpClient();

                using var response = await http.GetAsync($"{baseUrl}/api/items/{itemId}/stream", TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            }
            finally
            {
                await StopAsync(app);
                File.Delete(outside);
            }
        }
        finally
        {
            Cleanup(directory);
        }
    }

    /// <summary>La MiniApp è una pagina HTML che interroga le API del server.</summary>
    [Fact]
    public async Task Miniapp_ServeLaPaginaHtml()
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

                using var response = await http.GetAsync($"{baseUrl}/miniapp", TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
                Assert.Contains("Mediateca", body);

                using (var css = await http.GetAsync($"{baseUrl}/miniapp.css", TestContext.Current.CancellationToken))
                {
                    Assert.Equal(HttpStatusCode.OK, css.StatusCode);
                }

                using (var script = await http.GetAsync($"{baseUrl}/miniapp.js", TestContext.Current.CancellationToken))
                {
                    Assert.Equal(HttpStatusCode.OK, script.StatusCode);
                    var scriptText = await script.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
                    Assert.Contains("api/stats", scriptText);
                }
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

    /// <summary>Il server parla HTTPS con un certificato autofirmato generato all'avvio.</summary>
    [Fact]
    public async Task Https_ServeConCertificatoAutofirmato()
    {
        var directory = NewTempDirectory();
        var previousUrls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
        var port = FreeLoopbackPort();
        Environment.SetEnvironmentVariable("ASPNETCORE_URLS", null);

        try
        {
            var database = Migrated(directory);
            var app = MediatecaServer.Build(
                new ServerOptions { BindAddress = "127.0.0.1", Port = port, WebDavEnabled = false },
                database);

            try
            {
                await app.StartAsync(TestContext.Current.CancellationToken);
                Assert.Contains($"https://127.0.0.1:{port}", app.Urls);

                using var handler = new HttpClientHandler
                {
                    ServerCertificateCustomValidationCallback =
                        HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
                };
                using var http = new HttpClient(handler);
                using var response = await http.GetAsync($"https://127.0.0.1:{port}/health", TestContext.Current.CancellationToken);

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Contains("\"status\":\"ok\"", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            }
            finally
            {
                await StopAsync(app);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_URLS", previousUrls);
            Cleanup(directory);
        }
    }
}
