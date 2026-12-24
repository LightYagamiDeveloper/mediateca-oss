using System.Net;
using System.Text.Json;
using Mediateca.Telegram;
using Microsoft.Extensions.Logging.Abstractions;

namespace Mediateca.Tests;

public sealed class TelegramTests
{
    private readonly Lock handledGate = new();

    [Fact]
    public async Task SendMessage_con_bottoni_include_la_tastiera_inline()
    {
        var handler = new FakeTelegramHandler();
        using var http = new HttpClient(handler);
        var client = new TelegramBotClient(http, new TelegramOptions { BotToken = "123456789:AAA" + new string('x', 30) });

        var sent = await client.SendMessageAsync(42, "scegli", [new InlineKeyboardButton { Text = "Scarica", CallbackData = "dl:1" }], TestContext.Current.CancellationToken);

        Assert.True(sent);
        var body = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal(42, body.RootElement.GetProperty("chat_id").GetInt64());
        var keyboard = body.RootElement.GetProperty("reply_markup").GetProperty("inline_keyboard")[0][0];
        Assert.Equal("Scarica", keyboard.GetProperty("text").GetString());
        Assert.Equal("dl:1", keyboard.GetProperty("callback_data").GetString());
    }

    [Fact]
    public async Task CreateInvoiceLink_chiede_il_pagamento_in_stars()
    {
        var handler = new FakeTelegramHandler();
        using var http = new HttpClient(handler);
        var client = new TelegramBotClient(http, new TelegramOptions { BotToken = "123456789:AAA" + new string('x', 30) });

        var link = await client.CreateInvoiceLinkAsync("Abbonamento", "Un mese di streaming", "abb-1", 250, TestContext.Current.CancellationToken);

        Assert.Equal("https://t.me/$invoicelink", link);
        var body = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal("XTR", body.RootElement.GetProperty("currency").GetString());
        Assert.Equal(250, body.RootElement.GetProperty("prices")[0].GetProperty("amount").GetInt32());
    }

    [Fact]
    public async Task AnswerWebAppQuery_invia_l_articolo_della_miniapp()
    {
        var handler = new FakeTelegramHandler();
        using var http = new HttpClient(handler);
        var client = new TelegramBotClient(http, new TelegramOptions { BotToken = "123456789:AAA" + new string('x', 30) });

        var sent = await client.AnswerWebAppQueryAsync("qid-1", "Film", "Descrizione", new Uri("https://example.com/film"), TestContext.Current.CancellationToken);

        Assert.True(sent);
        var body = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal("qid-1", body.RootElement.GetProperty("web_app_query_id").GetString());
        Assert.Equal("article", body.RootElement.GetProperty("result").GetProperty("type").GetString());
    }

    [Fact]
    public async Task Url_miniapp_non_https_viene_rifiutata()
    {
        var handler = new FakeTelegramHandler();
        using var http = new HttpClient(handler);
        var client = new TelegramBotClient(http, new TelegramOptions { BotToken = "123456789:AAA" + new string('x', 30) });

        await Assert.ThrowsAsync<ArgumentException>(() => client.SetChatMenuButtonAsync("Apri", new Uri("http://127.0.0.1:8080/miniapp"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetUpdates_senza_messaggio_restituisce_message_null()
    {
        var handler = new FakeTelegramHandler();
        handler.EnqueueUpdates("""{"ok":true,"result":[{"update_id":107}]}""");
        using var http = new HttpClient(handler);
        var client = new TelegramBotClient(http, new TelegramOptions { BotToken = "123456789:AAA" + new string('x', 30) });

        var updates = await client.GetUpdatesAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Single(updates);
        Assert.Null(updates[0].Message);
    }

    [Fact]
    public async Task Il_dispatcher_risponde_ai_comandi_con_il_catalogo()
    {
        var handler = new FakeTelegramHandler();
        using var http = new HttpClient(handler);
        var client = new TelegramBotClient(http, new TelegramOptions { BotToken = "123456789:AAA" + new string('x', 30) });
        var dispatcher = new BotCommandDispatcher(client, new FakeCatalog(), new FakeStatistics());

        await dispatcher.HandleAsync(new BotUpdate
        {
            UpdateId = 1,
            Message = new BotMessage { MessageId = 1, ChatId = 42, Text = "/search luna" },
        }, CancellationToken.None);

        Assert.Contains("Film 1", handler.LastBody);
        Assert.Contains("Film 2", handler.LastBody);
    }

    [Fact]
    public async Task Il_polling_avanza_l_offset_e_ferma_sulla_cancellazione()
    {
        var handler = new FakeTelegramHandler();
        handler.EnqueueUpdates("""
            {"ok":true,"result":[
              {"update_id":104,"message":{"message_id":1,"chat":{"id":42},"date":1700000000,"text":"/start"}},
              {"update_id":105,"message":{"message_id":2,"chat":{"id":42},"date":1700000000,"text":"/stats"}}
            ]}
            """);
        using var http = new HttpClient(handler);
        var client = new TelegramBotClient(http, new TelegramOptions { BotToken = "123456789:AAA" + new string('x', 30) });
        var polling = new BotPollingService(client, NullLogger.Instance);
        var handled = new List<BotUpdate>();

        using var cancellation = new CancellationTokenSource();
        handler.CancelAfterGetUpdates = (count) =>
        {
            if (count >= 2)
            {
                cancellation.Cancel();
            }
        };
        var run = polling.PollAsync((update, _) =>
        {
            lock (handledGate)
            {
                handled.Add(update);
            }

            return Task.CompletedTask;
        }, cancellation.Token);

        await run.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);

        Assert.True(run.IsCompleted);
        Assert.Equal(2, handled.Count);
        var updates = handler.Requests.Where(request => request.RequestUri!.AbsolutePath.Contains("getUpdates")).ToList();
        Assert.True(updates.Count >= 2);
        var last = updates[^1].RequestUri!.Query;
        Assert.Contains("offset=106", last);
    }

    private sealed class FakeTelegramHandler : HttpMessageHandler
    {
        private readonly Queue<string> _updates = new();

        public List<HttpRequestMessage> Requests { get; } = [];

        public Action<int>? CancelAfterGetUpdates { get; set; }

        public Func<HttpRequestMessage, bool>? FailOn { get; set; }

        public string? LastBody { get; private set; }

        public void EnqueueUpdates(string body) => _updates.Enqueue(body);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (FailOn?.Invoke(request) == true)
            {
                throw new HttpRequestException("Errore simulato di rete.");
            }

            LastBody = request.Content?.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult();
            var path = request.RequestUri!.AbsolutePath;
            if (path.Contains("getUpdates"))
            {
                CancelAfterGetUpdates?.Invoke(Requests.Count(candidate => candidate.RequestUri!.AbsolutePath.Contains("getUpdates")));
            }

            var json = path switch
            {
                _ when path.Contains("getUpdates") => _updates.Count > 0 ? _updates.Dequeue() : """{"ok":true,"result":[]}""",
                _ when path.Contains("getMe") => """{"ok":true,"result":{"id":123456789,"is_bot":true,"first_name":"T","username":"mediatecabot"}}""",
                _ when path.Contains("createInvoiceLink") => """{"ok":true,"result":"https://t.me/$invoicelink"}""",
                _ when path.Contains("answerWebAppQuery") => """{"ok":true,"result":true}""",
                _ when path.Contains("setChatMenuButton") => """{"ok":true,"result":true}""",
                _ => """{"ok":true,"result":{"message_id":1,"from":{"id":1,"is_bot":true},"chat":{"id":42},"date":1700000000,"text":"x"}}""",
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
            });
        }
    }

    [Fact]
    public async Task Polling_ritenta_dopo_un_errore_e_si_ferma_durante_l_attesa()
    {
        using var cancellation = new CancellationTokenSource();
        var handler = new FakeTelegramHandler();
        var failures = 0;
        handler.FailOn = request => request.RequestUri!.AbsolutePath.Contains("getUpdates") && Interlocked.CompareExchange(ref failures, 1, 0) == 0;
        handler.CancelAfterGetUpdates = count =>
        {
            if (count >= 2)
            {
                cancellation.CancelAfter(50);
            }
        };
        using var http = new HttpClient(handler);
        var client = new TelegramBotClient(http, new TelegramOptions { BotToken = "123456789:AAA" + new string('x', 30) });
        var polling = new BotPollingService(client, NullLogger.Instance);

        await polling.PollAsync((_, _) => Task.CompletedTask, cancellation.Token);

        Assert.Equal(1, failures);
        Assert.True(cancellation.IsCancellationRequested);
    }

    [Fact]
    public async Task Polling_interrompe_dopo_un_errore_di_rete_e_cancellazione()
    {
        using var cancellation = new CancellationTokenSource();
        var handler = new FakeTelegramHandler();
        handler.FailOn = request =>
        {
            cancellation.Cancel();
            return request.RequestUri!.AbsolutePath.Contains("getUpdates");
        };
        using var http = new HttpClient(handler);
        var client = new TelegramBotClient(http, new TelegramOptions { BotToken = "123456789:AAA" + new string('x', 30) });
        var polling = new BotPollingService(client, NullLogger.Instance);

        await polling.PollAsync((_, _) => Task.CompletedTask, cancellation.Token);

        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Telegraph_crea_una_pagina_e_restituisce_l_url()
    {
        var handler = new TelegraphFakeHandler();
        using var http = new HttpClient(handler);
        var client = new TelegraphClient(http);

        var url = await client.CreatePageAsync("Catalogo", "Elenco", TestContext.Current.CancellationToken);

        Assert.Equal("https://telegra.ph/Catalogo-01-01", url);
        Assert.Contains("telegra.ph/createPage", handler.LastUrl!.ToString());
        Assert.Contains("Mediateca", handler.LastBody);
    }

    [Fact]
    public async Task SetChatMenuButton_invia_il_bottone_della_miniapp()
    {
        var handler = new FakeTelegramHandler();
        using var http = new HttpClient(handler);
        var client = new TelegramBotClient(http, new TelegramOptions { BotToken = "123456789:AAA" + new string('x', 30) });

        var set = await client.SetChatMenuButtonAsync("Apri", new Uri("https://example.com/miniapp"), TestContext.Current.CancellationToken);

        Assert.True(set);
        var body = JsonDocument.Parse(handler.LastBody!);
        var button = body.RootElement.GetProperty("menu_button");
        Assert.Equal("web_app", button.GetProperty("type").GetString());
        Assert.Equal("https://example.com/miniapp", button.GetProperty("web_app").GetProperty("url").GetString());
    }

    private sealed class TelegraphFakeHandler : HttpMessageHandler
    {
        public Uri? LastUrl { get; private set; }

        public string LastBody { get; private set; } = "";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUrl = request.RequestUri;
            LastBody = request.Content?.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult() ?? "";
            var json = """{"ok":true,"result":{"path":"Catalogo-01-01","url":"https://telegra.ph/Catalogo-01-01"}}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
            });
        }
    }

    private sealed class FakeCatalog : IBotCatalog
    {
        public Task<IReadOnlyList<CatalogHit>> SearchAsync(string query, int limit, CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(query);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<IReadOnlyList<CatalogHit>>(
            [
                new CatalogHit { Title = "Film 1", SizeBytes = 1000, Kind = "Film" },
                new CatalogHit { Title = "Film 2", SizeBytes = 2000, Kind = "Serie" },
            ]);
        }
    }

    private sealed class FakeStatistics : IBotStatistics
    {
        public Task<BotStats> ReadAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new BotStats(2, 3000, 1));
        }
    }
}
