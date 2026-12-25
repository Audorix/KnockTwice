using Audorix.KnockTwice.Api.Identity;
using Audorix.KnockTwice.Application.Administration;
using Audorix.KnockTwice.Application.Importing;
using Audorix.KnockTwice.Contracts.V1.Organizations;
using Audorix.KnockTwice.Domain.Conversations;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Api.Endpoints;

/// <summary><c>/api/v1/organizations/{id}/imports</c>: bringing in a Slack export, for organization owners (Phase 80).</summary>
internal static class ImportEndpoints
{
    public static RouteGroupBuilder MapImportEndpoints(this RouteGroupBuilder v1)
    {
        var imports = v1.MapGroup("/organizations/{organizationId:guid}/imports").RequireAuthorization().WithTags("Organizations");

        imports.MapGet(string.Empty, async (Guid organizationId, HttpContext http, WorkspaceImportService service, IOptionsSnapshot<ImportSettings> settings,
            IOptionsSnapshot<RetentionSettings> retention, CancellationToken ct) =>
            TypedResults.Ok(new ImportsResponse(settings.Value.MaxFileBytes, retention.Value.MessageDays,
                (await service.ListAsync(http.User.RequireUserId(), organizationId, ct)).Select(v => ToResponse(v, withReport: false)).ToList())))
            .WithSummary("The organization's imports, newest first, without their reports (owners only).");

        imports.MapPost(string.Empty, async (Guid organizationId, HttpContext http, WorkspaceImportService service, IOptionsSnapshot<ImportSettings> settings, CancellationToken ct) =>
        {
            var userId = http.User.RequireUserId();
            await service.RequireUploadAllowedAsync(userId, organizationId, ct);
            var view = await MultipartUpload.ReadFileAsync(http, settings.Value.MaxFileBytes,
                (name, _, stream) => service.UploadAsync(userId, organizationId, name, stream, ct), ct, "import_too_large");
            return TypedResults.Accepted($"/api/v1/organizations/{organizationId}/imports/{view.Import.Id}", ToResponse(view));
        }).WithSummary("Uploads a Slack export (multipart/form-data, field 'file') and checks it. Nothing is imported until it is started.");

        imports.MapGet("/{importId:guid}", async (Guid organizationId, Guid importId, HttpContext http, WorkspaceImportService service, CancellationToken ct) =>
            TypedResults.Ok(ToResponse(await service.GetAsync(http.User.RequireUserId(), organizationId, importId, ct))))
            .WithSummary("One import with its report: channels, people and skipped records.");

        imports.MapPost("/{importId:guid}/start", async (
            Guid organizationId, Guid importId, StartImportRequest request, HttpContext http, WorkspaceImportService service, CancellationToken ct) =>
            TypedResults.Accepted((string?)null, ToResponse(await service.StartAsync(
                http.User.RequireUserId(), organizationId, importId, request.WorkspaceId, request.ChannelIds, ct))))
            .WithSummary("Imports the chosen channels into a workspace as new channels.");

        imports.MapPost("/{importId:guid}/retry", async (Guid organizationId, Guid importId, HttpContext http, WorkspaceImportService service, CancellationToken ct) =>
            TypedResults.Accepted((string?)null, ToResponse(await service.RetryAsync(http.User.RequireUserId(), organizationId, importId, ct))))
            .WithSummary("Continues a failed import where it stopped.");

        imports.MapDelete("/{importId:guid}", async (Guid organizationId, Guid importId, HttpContext http, WorkspaceImportService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(http.User.RequireUserId(), organizationId, importId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Stops and removes an import with its file. Finished channels stay; an unfinished one is removed.");

        return v1;
    }

    private static ImportResponse ToResponse(ImportView view) => ToResponse(view, withReport: true);

    private static ImportResponse ToResponse(ImportView view, bool withReport)
    {
        var i = view.Import;
        var created = new DateTimeOffset(i.CreatedTicks, TimeSpan.Zero);
        return new(i.Id, WorkspaceImport.Slack, i.FileName, i.Size, i.Status switch
        {
            WorkspaceImportStatus.Checking => "checking",
            WorkspaceImportStatus.Checked => "checked",
            WorkspaceImportStatus.Importing => "importing",
            WorkspaceImportStatus.Completed => "completed",
            _ => "failed",
        }, i.ErrorCode, i.Status == WorkspaceImportStatus.Failed, i.DoneMessages, i.TotalMessages, created,
            i.CompletedTicks is { } done ? new DateTimeOffset(done, TimeSpan.Zero) : null,
            i.Status is WorkspaceImportStatus.Checked or WorkspaceImportStatus.Failed ? created + ImportSettings.FileLifetime : null,
            withReport && view.Report is { } r ? ToReport(r, view) : null);
    }

    private static ImportReportResponse ToReport(ImportReport report, ImportView view)
    {
        var channels = view.Channels.ToDictionary(c => c.SourceKey, StringComparer.Ordinal);
        return new(report.People, report.MatchedPeople, report.Unmatched, report.DirectConversations, report.Channels.Select(c =>
        {
            var here = channels.GetValueOrDefault(WorkspaceImporter.Key(c.Id));
            return new ImportChannelResponse(c.Id, c.Name, c.Private, c.Archived, c.Messages, c.From, c.To, c.Reactions, c.Skipped, view.Selection.Contains(c.Id),
                here is null ? "new" : here.Completed ? "imported" : "partial", here is { Completed: true } ? here.ConversationId : null);
        }).ToList(), report.Skipped.Select(s => new ImportSkippedResponse(s.Channel, s.At, s.Reason, s.Detail)).ToList());
    }
}
