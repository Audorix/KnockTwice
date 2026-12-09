using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Domain;
using Audorix.KnockTwice.Domain.Users;

namespace Audorix.KnockTwice.Application.Search;

/// <summary>Phase 70: a person's saved searches.</summary>
public interface ISavedSearchStore
{
    Task<IReadOnlyList<SavedSearch>> ListAsync(Guid userId, CancellationToken cancellationToken);

    Task<SavedSearch?> FindAsync(Guid userId, Guid savedSearchId, CancellationToken cancellationToken);

    void Add(SavedSearch search);

    void Remove(SavedSearch search);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Phase 70: saved search filters. Each person keeps up to <see cref="SavedSearch.MaxPerUser"/>
/// searches under names of their own; they follow the person to every device. Running one is an
/// ordinary search, with the person's access at that moment.
/// </summary>
public sealed class SavedSearchService(ISavedSearchStore store, TimeProvider time)
{
    /// <summary>The person's saved searches by name.</summary>
    public async Task<IReadOnlyList<SavedSearch>> ListAsync(Guid userId, CancellationToken cancellationToken) =>
        (await store.ListAsync(userId, cancellationToken).ConfigureAwait(false))
            .OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(s => s.Id).ToList();

    public async Task<SavedSearch> CreateAsync(Guid userId, string? name, SavedSearchFilter filter, CancellationToken cancellationToken)
    {
        var existing = await store.ListAsync(userId, cancellationToken).ConfigureAwait(false);
        if (existing.Any(s => s.HasName(name)))
        {
            throw new ConflictException("saved_search_name_taken");
        }

        if (existing.Count >= SavedSearch.MaxPerUser)
        {
            throw new DomainRuleException("saved_searches_too_many", $"You can keep at most {SavedSearch.MaxPerUser} saved searches.");
        }

        var now = time.GetUtcNow();
        var search = SavedSearch.Create(Guid.CreateVersion7(now), userId, name, filter, now);
        store.Add(search);
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return search;
    }

    /// <summary>Renames a saved search or replaces its words and filters.</summary>
    public async Task<SavedSearch> UpdateAsync(Guid userId, Guid savedSearchId, string? name, SavedSearchFilter filter, CancellationToken cancellationToken)
    {
        var search = await RequireAsync(userId, savedSearchId, cancellationToken).ConfigureAwait(false);
        var others = await store.ListAsync(userId, cancellationToken).ConfigureAwait(false);
        if (others.Any(s => s.Id != search.Id && s.HasName(name)))
        {
            throw new ConflictException("saved_search_name_taken");
        }

        search.Update(name, filter, time.GetUtcNow());
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return search;
    }

    public async Task DeleteAsync(Guid userId, Guid savedSearchId, CancellationToken cancellationToken)
    {
        store.Remove(await RequireAsync(userId, savedSearchId, cancellationToken).ConfigureAwait(false));
        await store.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<SavedSearch> RequireAsync(Guid userId, Guid savedSearchId, CancellationToken cancellationToken) =>
        await store.FindAsync(userId, savedSearchId, cancellationToken).ConfigureAwait(false)
            ?? throw new ResourceNotFoundException("saved_search_not_found");
}
