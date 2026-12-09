using Audorix.KnockTwice.Domain.Organizations;

namespace Audorix.KnockTwice.Domain.Users;

/// <summary>Which results a saved search shows: all of them, messages without files, or messages with files.</summary>
public enum SavedSearchScope
{
    All = 0,
    Messages = 1,
    Files = 2,
}

/// <summary>The words and filters of a saved search; dates are whole days in the person's own calendar.</summary>
public sealed record SavedSearchFilter(
    string? Query, Guid? ConversationId, Guid? SenderId, DateOnly? FromDate, DateOnly? ToDate, SavedSearchScope Scope, bool OldestFirst);

/// <summary>
/// Phase 70: a search a person keeps to run again: a name, the words and the filters. It belongs to
/// one person and holds no results; running it searches with that person's current access, so a
/// conversation they have left simply returns nothing.
/// </summary>
public sealed class SavedSearch
{
    public const int NameMaxLength = 60;
    public const int QueryMinLength = 2;
    public const int QueryMaxLength = 200;
    public const int MaxPerUser = 30;

    private SavedSearch(Guid id, Guid userId, string name, DateTimeOffset createdAtUtc)
    {
        Id = id;
        UserId = userId;
        Name = name;
        Query = string.Empty;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>What the person picks it by, for example "Invoices from Dana".</summary>
    public string Name { get; private set; }

    public string Query { get; private set; }

    public Guid? ConversationId { get; private set; }

    public Guid? SenderId { get; private set; }

    public DateOnly? FromDate { get; private set; }

    public DateOnly? ToDate { get; private set; }

    public SavedSearchScope Scope { get; private set; }

    public bool OldestFirst { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static SavedSearch Create(Guid id, Guid userId, string? name, SavedSearchFilter filter, DateTimeOffset nowUtc)
    {
        var search = new SavedSearch(Require.Id(id), Require.Id(userId), RequireName(name), Require.Utc(nowUtc));
        search.Apply(filter);
        return search;
    }

    /// <summary>Replaces the name, words and filters.</summary>
    public void Update(string? name, SavedSearchFilter filter, DateTimeOffset nowUtc)
    {
        Name = RequireName(name);
        Apply(filter);
        UpdatedAtUtc = Require.Utc(nowUtc);
    }

    /// <summary>Names compare without case or extra spaces, so "Invoices" and "invoices " are the same search.</summary>
    public static string NormalizeName(string? name) => string.Join(' ', (name ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public bool HasName(string? name) => string.Equals(Name, NormalizeName(name), StringComparison.OrdinalIgnoreCase);

    private void Apply(SavedSearchFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var query = string.Join(' ', (filter.Query ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (query.Length < QueryMinLength)
        {
            throw new DomainRuleException("saved_search_query_required", $"A saved search needs at least {QueryMinLength} characters to search for.");
        }

        if (query.Length > QueryMaxLength || query.Any(char.IsControl))
        {
            throw new DomainRuleException("saved_search_query_too_long", $"The words to search for may contain at most {QueryMaxLength} characters.");
        }

        if (filter.FromDate is { } from && filter.ToDate is { } to && from > to)
        {
            throw new DomainRuleException("saved_search_dates_invalid", "The start date must be on or before the end date.");
        }

        if (!Enum.IsDefined(filter.Scope))
        {
            throw new DomainRuleException("saved_search_scope_invalid", "Choose all results, messages or files.");
        }

        Query = query;
        ConversationId = filter.ConversationId is { } conversation && conversation != Guid.Empty ? conversation : null;
        SenderId = filter.SenderId is { } sender && sender != Guid.Empty ? sender : null;
        FromDate = filter.FromDate;
        ToDate = filter.ToDate;
        Scope = filter.Scope;
        OldestFirst = filter.OldestFirst;
    }

    private static string RequireName(string? name) => Require.Name(name ?? string.Empty, NameMaxLength, "saved_search_name");
}
