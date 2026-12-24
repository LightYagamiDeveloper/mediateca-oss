using System.Text.Json;
using System.Text.Json.Serialization;
using Mediateca.Core.Domain;

namespace Mediateca.Telegram;

public sealed record CatalogHit
{
    public required string Title { get; init; }

    public long SizeBytes { get; init; }

    public required string Kind { get; init; }
}

public sealed record BotStats(long Items, long Bytes, int Channels);

public sealed record InlineKeyboardButton
{
    public required string Text { get; init; }

    public required string CallbackData { get; init; }
}

public sealed record BotCallbackQuery
{
    public required string Id { get; init; }

    public long FromId { get; init; }

    public string? Data { get; init; }

    public long? ChatId { get; init; }
}

public interface IBotCatalog
{
    Task<IReadOnlyList<CatalogHit>> SearchAsync(string query, int limit, CancellationToken cancellationToken);

    Task<IReadOnlyList<CatalogHit>> SearchAsync(string query, int limit) => SearchAsync(query, limit, CancellationToken.None);
}

public interface IBotStatistics
{
    Task<BotStats> ReadAsync(CancellationToken cancellationToken);

    Task<BotStats> ReadAsync() => ReadAsync(CancellationToken.None);
}

public interface IBotUserDirectory
{
    Task<BotUser> TouchAsync(long userId, string? username, CancellationToken cancellationToken);

    Task<BotUser> TouchAsync(long userId, string? username) => TouchAsync(userId, username, CancellationToken.None);

    Task<bool> SetRoleAsync(long userId, BotUserRole role, CancellationToken cancellationToken);

    Task<bool> SetRoleAsync(long userId, BotUserRole role) => SetRoleAsync(userId, role, CancellationToken.None);

    Task<IReadOnlyList<BotUser>> ListAsync(int limit, CancellationToken cancellationToken);

    Task<IReadOnlyList<BotUser>> ListAsync(int limit) => ListAsync(limit, CancellationToken.None);
}

public static class TelegramDtos
{
    public sealed class ReplyMarkup
    {
        [JsonPropertyName("inline_keyboard")]
        public List<List<KeyboardButton>>? InlineKeyboard { get; set; }
    }

    public sealed class KeyboardButton
    {
        [JsonPropertyName("text")] public string Text { get; set; } = "";

        [JsonPropertyName("callback_data")] public string CallbackData { get; set; } = "";
    }

    public sealed class InvoicePrice
    {
        [JsonPropertyName("label")] public string Label { get; set; } = "";

        [JsonPropertyName("amount")] public int Amount { get; set; }
    }

    public sealed class WebAppResult
    {
        [JsonPropertyName("type")] public string Type { get; set; } = "article";

        [JsonPropertyName("id")] public string Id { get; set; } = "1";

        [JsonPropertyName("title")] public string Title { get; set; } = "";

        [JsonPropertyName("description")] public string Description { get; set; } = "";

        [JsonPropertyName("url")] public Uri? Url { get; set; }

        [JsonPropertyName("input_message_content")]
        public InputMessageContent? InputMessageContent { get; set; }
    }

    public sealed class InputMessageContent
    {
        [JsonPropertyName("message_text")] public string MessageText { get; set; } = "";
    }
}
