using Audorix.KnockTwice.Application.Search;
using Audorix.KnockTwice.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace Audorix.KnockTwice.Infrastructure.Persistence;

/// <summary>Phase 70: saved searches in the database.</summary>
internal sealed class EfSavedSearchStore(ChatXDbContext db) : ISavedSearchStore
{
    public async Task<IReadOnlyList<SavedSearch>> ListAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.SavedSearches.Where(s => s.UserId == userId).ToListAsync(cancellationToken).ConfigureAwait(false);

    public Task<SavedSearch?> FindAsync(Guid userId, Guid savedSearchId, CancellationToken cancellationToken) =>
        db.SavedSearches.FirstOrDefaultAsync(s => s.Id == savedSearchId && s.UserId == userId, cancellationToken);

    public void Add(SavedSearch search) => db.SavedSearches.Add(search);

    public void Remove(SavedSearch search) => db.SavedSearches.Remove(search);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
