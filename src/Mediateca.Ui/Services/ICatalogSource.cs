using Mediateca.Ui.Models;

namespace Mediateca.Ui.Services;

public interface ICatalogSource
{
    Task<IReadOnlyList<CatalogRow>> LoadAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<CatalogRow>> LoadAsync() => LoadAsync(CancellationToken.None);

    Task<IReadOnlyList<CatalogRow>> SearchAsync(string query, int limit, CancellationToken cancellationToken);

    Task<IReadOnlyList<CatalogRow>> SearchAsync(string query, int limit) => SearchAsync(query, limit, CancellationToken.None);
}
