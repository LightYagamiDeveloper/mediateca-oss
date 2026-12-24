namespace Mediateca.Server;

public sealed class CompositeMediaFileSource(params IMediaFileSource[] sources) : IMediaFileSource
{
    private readonly IReadOnlyList<IMediaFileSource> _sources = sources.ToList();

    public async Task<MediaStream?> OpenReadAsync(Core.Domain.MediaItem item, CancellationToken cancellationToken)
    {
        foreach (var source in _sources)
        {
            var media = await source.OpenReadAsync(item, cancellationToken).ConfigureAwait(false);
            if (media != null)
            {
                return media;
            }
        }

        return null;
    }
}
