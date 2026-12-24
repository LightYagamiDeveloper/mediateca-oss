using System.Security.Cryptography;
using System.Text;
using Mediateca.Core.Domain;

namespace Mediateca.Data;

public sealed record ImportReport(int Added, int Skipped, long Bytes, int AlreadyPresent);

public sealed class LocalImportService(MediatecaDatabase database)
{
    public static long LocalChannelId { get; } = -1;

    public static string LocalChannelTitle { get; } = "Import locale";

    private readonly SqliteMediaStore _store = new(database);

    public Task<ImportReport> ImportFolderAsync(string folder) => ImportFolderAsync(folder, CancellationToken.None);

    public Task<ImportReport> ImportFolderAsync(string folder, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        var root = Path.GetFullPath(folder);

        _store.UpsertChannel(new Channel
        {
            Id = LocalChannelId,
            Title = LocalChannelTitle,
            Kind = ChannelKind.Chat,
            IsSource = false,
        });

        var added = 0;
        var skipped = 0;
        var alreadyPresent = 0;
        long bytes = 0;

        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var info = new FileInfo(file);
            if (info.Length == 0)
            {
                skipped++;
                continue;
            }

            var relative = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');
            var messageId = StableId(relative);
            if (_store.Exists(LocalChannelId, messageId))
            {
                alreadyPresent++;
                continue;
            }

            var parsed = MediaNameParser.Parse(relative);
            _store.Upsert(new MediaItem
            {
                ChannelId = LocalChannelId,
                MessageId = messageId,
                Name = relative,
                Kind = parsed.Kind,
                Title = parsed.Title,
                Year = parsed.Year,
                Season = parsed.Season,
                Episode = parsed.Episode,
                Size = info.Length,
                UpdatedAt = new DateTimeOffset(info.LastWriteTimeUtc),
            });
            added++;
            bytes += info.Length;
        }

        return Task.FromResult(new ImportReport(added, skipped, bytes, alreadyPresent));
    }

    private static int StableId(string relativePath)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(relativePath));
        return BitConverter.ToInt32(hash, 0) & 0x7FFFFFFF;
    }
}
