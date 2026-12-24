using System.Net;
using Mediateca.Data;
using Mediateca.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Mediateca.Ui.Services;

public sealed class ServerService : IHostedService, IAsyncDisposable
{
    private readonly ServerOptions _options;
    private readonly MediatecaDatabase _database;
    private readonly LogBuffer _logs;
    private readonly IMediaFileSource _fileSource;
    private WebApplication? _app;

    public ServerService(IOptions<UiOptions> options, MediatecaDatabase database, LogBuffer logs, IMediaFileSource fileSource)
    {
        var ui = options.Value;
        var bindAddress = ui.ServerBindAddress;
        var webDavEnabled = ui.WebDavEnabled;
        var isLoopback = IPAddress.TryParse(bindAddress, out var parsed) && IPAddress.IsLoopback(parsed);
        var logger = logs.CreateLogger("server");

        if (!isLoopback && string.IsNullOrEmpty(ui.ServerApiToken))
        {
            logger.LogWarning("Bind {Bind} senza token API: il server resta in ascolto solo su 127.0.0.1.", bindAddress);
            bindAddress = "127.0.0.1";
        }

        if (!isLoopback && webDavEnabled && string.IsNullOrEmpty(ui.WebDavPasswordHash))
        {
            logger.LogWarning("WebDAV senza password e bind {Bind}: l'area WebDAV resta disattivata.", bindAddress);
            webDavEnabled = false;
        }

        _options = new ServerOptions
        {
            BindAddress = bindAddress,
            Port = ui.ServerPort,
            UseHttps = ui.ServerUseHttps,
            ApiToken = ui.ServerApiToken,
            WebDavEnabled = webDavEnabled,
            WebDavPasswordHash = ui.WebDavPasswordHash,
        };
        _database = database;
        _logs = logs;
        _fileSource = fileSource;
    }

    public event EventHandler? StatusChanged;

    public bool IsRunning => _app is not null;

    public Uri? Url { get; private set; }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _app = MediatecaServer.Build(_options, _database, contentRoot: null, fileSource: _fileSource);
        await _app.StartAsync(cancellationToken).ConfigureAwait(false);
        var scheme = _options.UseHttps ? Uri.UriSchemeHttps : Uri.UriSchemeHttp;
        Url = new Uri(_app.Urls.FirstOrDefault() ?? $"{scheme}://{_options.BindAddress}:{_options.Port}");
        var logger = _logs.CreateLogger("server");
        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation("Server HTTP attivo su {Url}", Url);
        }
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_app is null)
        {
            return;
        }

        var app = _app;
        _app = null;
        await app.StopAsync(cancellationToken).ConfigureAwait(false);
        await app.DisposeAsync().ConfigureAwait(false);
        Url = null;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    public async ValueTask DisposeAsync() => await StopAsync(CancellationToken.None).ConfigureAwait(false);
}
