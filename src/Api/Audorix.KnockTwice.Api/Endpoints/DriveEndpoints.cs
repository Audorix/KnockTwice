using System.Security.Cryptography;
using System.Text.Json;
using Audorix.KnockTwice.Api.Identity;
using Audorix.KnockTwice.Application.Common;
using Audorix.KnockTwice.Application.Drives;
using Audorix.KnockTwice.Application.Identity;
using Audorix.KnockTwice.Contracts.V1.Organizations;
using Audorix.KnockTwice.Domain.Organizations;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Api.Endpoints;

/// <summary><c>/api/v1/organizations/{id}/drives</c>: linking OneDrive, SharePoint and Google Drive documents (Phases 81 and 82, ADR-045).</summary>
internal static class DriveEndpoints
{
    private const string CookieName = "chatx.drive";
    private const string CookiePurpose = "Audorix.KnockTwice.Drives.SignIn.v1";

    public static RouteGroupBuilder MapDriveEndpoints(this RouteGroupBuilder v1)
    {
        v1.MapGet("/organizations/{organizationId:guid}/drives", async (Guid organizationId, HttpContext http, DriveService service, CancellationToken ct) =>
            TypedResults.Ok((await service.GetStatusAsync(http.User.RequireUserId(), organizationId, ct))
                .Select(s => new DriveStatusResponse(s.Provider, s.Available, s.Connected, s.Account)).ToList()))
            .RequireAuthorization().WithTags("Drives").WithSummary("For each drive, whether documents can be linked and the caller's account is connected.");

        var drive = v1.MapGroup("/organizations/{organizationId:guid}/drives/{provider}").RequireAuthorization().WithTags("Drives");

        drive.MapGet("/settings", async (Guid organizationId, string provider, HttpContext http, DriveService service, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
            TypedResults.Ok(ToSettings(await service.GetSettingsAsync(http.User.RequireUserId(), organizationId, provider, ct), provider, urls.Value)))
            .WithSummary("The organization's app registration, without the client secret (owners and administrators).");
        drive.MapPut("/settings", async (
            Guid organizationId, string provider, UpdateDriveSettingsRequest request, HttpContext http, DriveService service, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
            TypedResults.Ok(ToSettings(await service.SetSettingsAsync(
                http.User.RequireUserId(), organizationId, provider, request.TenantId, request.ClientId, request.ClientSecret, ct), provider, urls.Value)))
            .WithSummary("Saves the app registration (owners and administrators). Another tenant or app disconnects everyone.");
        drive.MapDelete("/settings", async (Guid organizationId, string provider, HttpContext http, DriveService service, CancellationToken ct) =>
        {
            await service.RemoveSettingsAsync(http.User.RequireUserId(), organizationId, provider, ct);
            return TypedResults.NoContent();
        }).WithSummary("Removes the app registration and everyone's connection. Links in messages stay.");

        drive.MapGet("/connect", async (
            Guid organizationId, string provider, HttpContext http, DriveService service, IDataProtectionProvider protection, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
        {
            try
            {
                var (url, signIn) = await service.BeginSignInAsync(http.User.RequireUserId(), organizationId, provider, Callback(provider, urls.Value), ct);
                http.Response.Cookies.Append(CookieName, protection.CreateProtector(CookiePurpose).Protect(JsonSerializer.Serialize(signIn)), Cookie(http, signIn.ExpiresAtUtc));
                return TypedResults.Redirect(url.AbsoluteUri);
            }
            catch (ApplicationRuleException ex)
            {
                return Finished(provider, urls.Value, ex);
            }
        }).WithSummary("Opens the sign-in at the provider (navigate a browser window here).");
        drive.MapDelete("/connection", async (Guid organizationId, string provider, HttpContext http, DriveService service, CancellationToken ct) =>
        {
            await service.DisconnectAsync(http.User.RequireUserId(), organizationId, provider, ct);
            return TypedResults.NoContent();
        }).WithSummary("Forgets the caller's own connection.");

        drive.MapGet("/items", async (
            Guid organizationId, string provider, string? driveId, string? itemId, string? query, string? cursor, HttpContext http, DriveService service, CancellationToken ct) =>
            TypedResults.Ok(ToPage(await service.ListAsync(http.User.RequireUserId(), organizationId, provider, driveId, itemId, query, cursor, ct))))
            .WithSummary("A folder, or search results in it, as the caller sees it. Without driveId: their own OneDrive or My Drive.");
        drive.MapGet("/sites", async (Guid organizationId, string provider, string? query, string? cursor, HttpContext http, DriveService service, CancellationToken ct) =>
            TypedResults.Ok(ToPage(await service.SearchSitesAsync(http.User.RequireUserId(), organizationId, provider, query, cursor, ct))))
            .WithSummary("SharePoint sites whose name matches (microsoft only).");
        drive.MapGet("/libraries", async (Guid organizationId, string provider, string? siteId, string? cursor, HttpContext http, DriveService service, CancellationToken ct) =>
            TypedResults.Ok(ToPage(await service.ListLibrariesAsync(http.User.RequireUserId(), organizationId, provider, siteId, cursor, ct))))
            .WithSummary("The document libraries of a SharePoint site, or Google's shared drives without siteId.");

        // Phase 83: where new documents are kept.
        var files = v1.MapGroup("/organizations/{organizationId:guid}/file-stores").RequireAuthorization().WithTags("Drives");
        files.MapGet(string.Empty, async (Guid organizationId, HttpContext http, FileStoreService service, CancellationToken ct) =>
            TypedResults.Ok((await service.ListAsync(http.User.RequireUserId(), organizationId, ct)).Select(ToStore).ToList()))
            .WithSummary("Company drives that keep the organization's documents, the active one first (owners and administrators).");
        files.MapPut(string.Empty, async (Guid organizationId, SetFileStoreRequest request, HttpContext http, FileStoreService service, CancellationToken ct) =>
        {
            var userId = http.User.RequireUserId();
            await service.SetAsync(userId, organizationId, request.Provider, request.Address, request.TenantId, request.ClientId, request.Credential, ct);
            return TypedResults.Ok((await service.ListAsync(userId, organizationId, ct)).Select(ToStore).ToList());
        }).WithSummary("Keeps new documents in a SharePoint library or Google shared drive, after a test file. Existing files stay where they are.");
        files.MapDelete("/{storeId:guid}", async (Guid organizationId, Guid storeId, HttpContext http, FileStoreService service, CancellationToken ct) =>
        {
            await service.StopAsync(http.User.RequireUserId(), organizationId, storeId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Stops using a drive for new documents. It is forgotten once no files are in it.");

        // Phase 84: existing documents follow.
        files.MapGet("/move", async (Guid organizationId, HttpContext http, FileMoveService service, CancellationToken ct) =>
            TypedResults.Ok(ToMove(await service.GetAsync(http.User.RequireUserId(), organizationId, ct))))
            .WithSummary("How many existing documents could move to where new ones go, limits they would meet, and the running or last move.");
        files.MapPost("/move", async (Guid organizationId, HttpContext http, FileMoveService service, CancellationToken ct) =>
            TypedResults.Ok(ToMove(await service.StartAsync(http.User.RequireUserId(), organizationId, ct))))
            .WithSummary("Moves existing documents to where new ones go, in the background. Each original is deleted once its copy is verified and in use.");
        files.MapDelete("/move", async (Guid organizationId, HttpContext http, FileMoveService service, CancellationToken ct) =>
        {
            await service.StopAsync(http.User.RequireUserId(), organizationId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Stops the running move. Documents that were moved stay moved.");

        v1.MapGet("/drives/{provider}/callback", async (
            string provider, string? code, string? state, string? error, HttpContext http, DriveService service, IDataProtectionProvider protection, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
        {
            var signIn = Read(http, protection);
            http.Response.Cookies.Delete(CookieName, Cookie(http, null));
            try
            {
                if (!string.IsNullOrEmpty(error))
                {
                    return Finished(provider, urls.Value, new ConflictException(error == "access_denied" ? "drive_connect_declined" : "drive_connect_failed"));
                }

                await service.CompleteSignInAsync(http.User.RequireUserId(), provider, signIn, state, code, Callback(provider, urls.Value), ct);
                return Finished(provider, urls.Value, null);
            }
            catch (ApplicationRuleException ex)
            {
                return Finished(provider, urls.Value, ex);
            }
        }).RequireAuthorization().WithTags("Drives").WithSummary("The provider sends the browser back here after the sign-in.");

        return v1;
    }

    private static FileStoreResponse ToStore(FileStoreView view) =>
        new(view.Store.Id, view.Store.Provider, view.Store.Name, view.Store.Address, view.Store.TenantId, view.Store.ClientId, view.Store.IsActive, view.Files, view.Bytes);

    private static FileMoveResponse ToMove(FileMoveView view) => new(
        view.Target?.Name, view.Plan.Files, view.Plan.Bytes, view.Plan.TooLarge, view.Limits,
        view.Latest is not { } m ? null : new FileMoveProgressResponse(m.State switch
        {
            FileMoveState.Running => "running",
            FileMoveState.Done => "done",
            FileMoveState.Stopped => "stopped",
            _ => "failed",
        }, m.Files, m.Bytes, m.MovedFiles, m.MovedBytes, m.Skipped, m.ErrorCode, new DateTimeOffset(m.StartedAtTicks, TimeSpan.Zero),
            m.FinishedAtTicks is { } finished ? new DateTimeOffset(finished, TimeSpan.Zero) : null));

    private static Uri Callback(string provider, PublicUrlSettings urls) => urls.Link($"api/v1/drives/{Uri.EscapeDataString(provider)}/callback");

    /// <summary>A small page of the web app that says how it went.</summary>
    private static RedirectHttpResult Finished(string provider, PublicUrlSettings urls, ApplicationRuleException? error)
    {
        var code = error is RequestValidationException { Errors: { Count: > 0 } errors } ? errors.First().Value.FirstOrDefault() : error?.Code;
        return TypedResults.Redirect((code is null ? urls.Link("drive-connected", ("provider", provider)) : urls.Link("drive-connected", ("provider", provider), ("error", code))).AbsoluteUri);
    }

    private static CookieOptions Cookie(HttpContext http, DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        IsEssential = true,
        Secure = http.Request.IsHttps,
        SameSite = SameSiteMode.Lax, // the provider's page navigates back to us
        Path = "/api/v1",
        Expires = expires,
    };

    private static DriveSignIn? Read(HttpContext http, IDataProtectionProvider protection)
    {
        try
        {
            return http.Request.Cookies[CookieName] is { Length: > 0 } value
                ? JsonSerializer.Deserialize<DriveSignIn>(protection.CreateProtector(CookiePurpose).Unprotect(value))
                : null;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            return null;
        }
    }

    private static DriveSettingsResponse ToSettings(OrganizationDrive? drive, string provider, PublicUrlSettings urls) =>
        new(drive is not null, drive?.TenantId, drive?.ClientId, Callback(provider, urls).AbsoluteUri);

    private static DrivePageResponse ToPage(DrivePage page) =>
        new(page.Items.Select(i => new DriveItemResponse(i.DriveId, i.Id, i.Kind, i.Name, i.ContentType, i.Size, i.ModifiedAtUtc)).ToList(), page.Next);
}
