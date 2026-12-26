using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Domain.Conversations;

namespace Audorix.KnockTwice.Application.Conversations;

public sealed partial class ConversationService
{
    /// <summary>
    /// The messages of a support case for a service account of its organization (Phase 85). The caller
    /// has checked that the case belongs to it. Private notes are kept elsewhere and never included.
    /// </summary>
    public async Task<HistoryPage> ListCaseMessagesAsync(Conversation supportCase, long? beforeSequence, int? limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(supportCase);
        supportCase.RequireWebsite();
        var size = limit ?? DefaultPageSize;
        if (size is < 1 or > MaxPageSize)
        {
            throw new RequestValidationException("limit", "limit_out_of_range");
        }

        var page = await store.ListHistoryAsync(supportCase.Id, 1, beforeSequence ?? long.MaxValue, size + 1, cancellationToken).ConfigureAwait(false);
        var hasMore = page.Count > size;
        var items = page.Take(size).OrderBy(e => e.Sequence).ToList();
        var views = await DescribeAsync(items.Where(e => e.IsMessage).ToList(), cancellationToken).ConfigureAwait(false);
        return new HistoryPage(views, hasMore ? items[0].Sequence : null, hasMore);
    }
}
