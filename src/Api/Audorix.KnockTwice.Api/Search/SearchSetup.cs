using System.Buffers.Text;
using System.Globalization;
using System.Text;
using Audorix.KnockTwice.Api.Endpoints;
using Audorix.KnockTwice.Api.Identity;
using Audorix.KnockTwice.Application.Administration;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Search;
using Audorix.KnockTwice.Contracts.V1.Search;
using Audorix.KnockTwice.Domain.Authorization;
using Audorix.KnockTwice.Domain.Users;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Api.Search;

/// <summary>Message search (Phase 14): the API, the administration of the index and the indexing job.</summary>
internal static class SearchSetup
{
    public static IServiceCollection AddChatXSearchIndexing(this IServiceCollection services)
    {
        services.AddHostedService<SearchIndexingService>();
        return services;
    }

    public static RouteGroupBuilder MapSearchEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapGet("/search", async (
            string? q, Guid? conversationId, Guid? senderId, DateTimeOffset? from, DateTimeOffset? to, bool? hasFiles, string? cursor, int? limit, string? order,
            HttpContext http, SearchService search, CancellationToken ct) =>
        {
            var oldestFirst = order?.Trim().ToLowerInvariant() switch
            {
                null or "" or "newest" => false,
                "oldest" => true,
                _ => throw new RequestValidationException("order", "order_invalid"),
            };
            var page = await search.SearchAsync(http.User.RequireUserId(),
                new SearchRequest(q, conversationId, senderId, from, to, hasFiles, DecodeCursor(cursor), limit, oldestFirst), ct);
            return TypedResults.Ok(new SearchResponse(
                page.Items.Select(i => new SearchResultResponse(ConversationEndpoints.ToSummary(i.Conversation), ConversationEndpoints.ToEntry(i.Message))).ToList(),
                page.Next is { } next ? EncodeCursor(next) : null,
                page.Counts is { } counts ? new SearchCountsResponse(counts.Total, counts.WithFiles) : null));
        })
            .RequireAuthorization()
            .WithTags("Search")
            .WithSummary("Searches the messages the caller can read (from their join), newest first (order=oldest for oldest first). Every word of q matches as a prefix, case- and accent-insensitive; message text and attachment file names. Optional filters: conversationId, senderId, from/to (UTC), hasFiles. The first page also has counts (all matches, and those with files).");

        // Phase 70: saved search filters, each person's own.
        var saved = v1.MapGroup("/search/saved").RequireAuthorization().WithTags("Search");
        saved.MapGet(string.Empty, async (HttpContext http, SavedSearchService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListAsync(http.User.RequireUserId(), ct)).Select(ToResponse).ToList()))
            .WithSummary("The caller's saved searches by name.");
        saved.MapPost(string.Empty, async (SavedSearchRequest request, HttpContext http, SavedSearchService service, CancellationToken ct) =>
        {
            var created = await service.CreateAsync(http.User.RequireUserId(), request.Name, ToFilter(request), ct);
            return TypedResults.Created($"/api/v1/search/saved/{created.Id}", ToResponse(created));
        }).WithSummary($"Saves a search: a name (unique for the caller, at most {SavedSearch.NameMaxLength} characters), the words (2 to {SavedSearch.QueryMaxLength} characters) and optional conversationId, senderId, fromDate/toDate (yyyy-MM-dd), scope (all, messages, files) and order (newest, oldest). At most {SavedSearch.MaxPerUser} per person.");
        saved.MapPut("/{savedSearchId:guid}", async (Guid savedSearchId, SavedSearchRequest request, HttpContext http, SavedSearchService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.UpdateAsync(http.User.RequireUserId(), savedSearchId, request.Name, ToFilter(request), ct))))
            .WithSummary("Renames a saved search or replaces its words and filters.");
        saved.MapDelete("/{savedSearchId:guid}", async (Guid savedSearchId, HttpContext http, SavedSearchService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(http.User.RequireUserId(), savedSearchId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Removes a saved search.");

        var admin = v1.MapGroup("/admin/search").WithTags("Administration");
        admin.MapGet(string.Empty, async (SearchService search, CancellationToken ct) =>
        {
            var status = await search.StatusAsync(ct);
            return TypedResults.Ok(new AdminSearchStatusResponse(status.Provider, status.Enabled, status.Pending));
        }).RequireAuthorization(Permissions.InstallationRead).WithSummary("Search provider in use and the number of message changes waiting to be indexed.");
        admin.MapPost("/rebuild", async (HttpContext http, SearchService search, AuditService audit, CancellationToken ct) =>
        {
            var queued = await search.RebuildAsync(ct);
            await audit.RecordAsync(AuditActions.SearchRebuilt, http.User.RequireUserId(), "search", null,
                new Dictionary<string, object?> { ["queued"] = queued }, cancellationToken: ct);
            return TypedResults.Ok(new AdminSearchRebuildResponse(queued));
        }).RequireAuthorization(Permissions.InstallationManage).WithSummary("Empties the search index and indexes every message again (after switching providers, or to repair the index).");
        return v1;
    }

    private static SavedSearchFilter ToFilter(SavedSearchRequest request)
    {
        var scope = request.Scope?.Trim().ToLowerInvariant() switch
        {
            null or "" or "all" => SavedSearchScope.All,
            "messages" => SavedSearchScope.Messages,
            "files" => SavedSearchScope.Files,
            _ => throw new RequestValidationException("scope", "saved_search_scope_invalid"),
        };
        var oldestFirst = request.Order?.Trim().ToLowerInvariant() switch
        {
            null or "" or "newest" => false,
            "oldest" => true,
            _ => throw new RequestValidationException("order", "order_invalid"),
        };
        return new SavedSearchFilter(request.Query, request.ConversationId, request.SenderId, request.FromDate, request.ToDate, scope, oldestFirst);
    }

    private static SavedSearchResponse ToResponse(SavedSearch s) => new(
        s.Id, s.Name, s.Query, s.ConversationId, s.SenderId, s.FromDate, s.ToDate,
        s.Scope switch { SavedSearchScope.Messages => "messages", SavedSearchScope.Files => "files", _ => "all" },
        s.OldestFirst ? "oldest" : "newest", s.UpdatedAtUtc);

    private const string CursorPrefix = "s1:";

    internal static string EncodeCursor(SearchCursor cursor) =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes($"{CursorPrefix}{cursor.CreatedAtTicks.ToString(CultureInfo.InvariantCulture)}:{cursor.EntryId:N}"));

    internal static SearchCursor? DecodeCursor(string? cursor)
    {
        if (string.IsNullOrEmpty(cursor))
        {
            return null;
        }

        try
        {
            var text = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(cursor));
            var parts = text.StartsWith(CursorPrefix, StringComparison.Ordinal) ? text[CursorPrefix.Length..].Split(':') : [];
            if (parts.Length == 2 && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                && Guid.TryParseExact(parts[1], "N", out var entryId))
            {
                return new SearchCursor(ticks, entryId);
            }
        }
        catch (FormatException)
        {
        }

        throw new RequestValidationException("cursor", "cursor_invalid");
    }
}

/// <summary>
/// Keeps the search index up to date (Phase 14): prepares the index at start (a new, empty index
/// gets every message queued), then applies queued message changes every <c>Search:IndexInterval</c>.
/// When the provider is unavailable the changes wait in the queue.
/// </summary>
internal sealed class SearchIndexingService(
    IServiceScopeFactory scopes, IOptions<SearchSettings> settings, TimeProvider time, ILogger<SearchIndexingService> logger) : Hosting.QuietBackgroundService
{
    protected override async Task RunAsync(CancellationToken stoppingToken)
    {
        var prepared = false;
        var failing = false;
        using var timer = new PeriodicTimer(settings.Value.IndexInterval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var indexer = scope.ServiceProvider.GetRequiredService<SearchIndexer>();
                if (!prepared)
                {
                    await indexer.PrepareAsync(stoppingToken).ConfigureAwait(false);
                    prepared = true;
                }

                var result = await indexer.RunAsync(200, stoppingToken).ConfigureAwait(false);
                if (failing)
                {
                    logger.LogInformation("Search indexing works again.");
                    failing = false;
                }

                if (result.Indexed + result.Removed > 1000)
                {
                    logger.LogInformation("Search index: {Indexed} message(s) indexed, {Removed} removed.", result.Indexed, result.Removed);
                }
            }
            catch (SearchUnavailableException ex)
            {
                if (!failing)
                {
                    logger.LogWarning("Search indexing paused: {Reason} Changes wait in the queue.", ex.Message);
                    failing = true;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Database unavailable or not migrated yet: try again on the next tick.
                logger.LogDebug("Search indexing skipped ({ExceptionType}).", ex.GetType().Name);
            }
        }
    }
}
