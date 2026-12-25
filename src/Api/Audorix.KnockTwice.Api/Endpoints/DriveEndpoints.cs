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

/// <summary><c>/api/v1/organizations/{id}/drive</c>: linking OneDrive and SharePoint documents (Phase 81, ADR-045).</summary>
internal static class DriveEndpoints
{
    private const string CallbackPath = "/api/v1/drives/microsoft/callback";
    private const string CookieName = "chatx.drive";
    private const string CookiePurpose = "Audorix.KnockTwice.Drives.SignIn.v1";

    public static RouteGroupBuilder MapDriveEndpoints(this RouteGroupBuilder v1)
    {
        var drive = v1.MapGroup("/organizations/{organizationId:guid}/drive").RequireAuthorization().WithTags("Drives");

        drive.MapGet("/settings", async (Guid organizationId, HttpContext http, DriveService service, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
            TypedResults.Ok(ToSettings(await service.GetSettingsAsync(http.User.RequireUserId(), organizationId, ct), urls.Value)))
            .WithSummary("The organization's app registration at Microsoft, without the client secret (owners and administrators).");
        drive.MapPut("/settings", async (
            Guid organizationId, UpdateDriveSettingsRequest request, HttpContext http, DriveService service, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
            TypedResults.Ok(ToSettings(await service.SetSettingsAsync(
                http.User.RequireUserId(), organizationId, request.TenantId, request.ClientId, request.ClientSecret, ct), urls.Value)))
            .WithSummary("Saves the app registration (owners and administrators). Another tenant or app disconnects everyone.");
        drive.MapDelete("/settings", async (Guid organizationId, HttpContext http, DriveService service, CancellationToken ct) =>
        {
            await service.RemoveSettingsAsync(http.User.RequireUserId(), organizationId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Removes the app registration and everyone's connection. Links in messages stay.");

        drive.MapGet(string.Empty, async (Guid organizationId, HttpContext http, DriveService service, CancellationToken ct) =>
        {
            var status = await service.GetStatusAsync(http.User.RequireUserId(), organizationId, ct);
            return TypedResults.Ok(new DriveStatusResponse(status.Available, status.Connected, status.Account));
        }).WithSummary("Whether documents can be linked and the caller's account is connected.");
        drive.MapGet("/connect", async (
            Guid organizationId, HttpContext http, DriveService service, IDataProtectionProvider protection, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
        {
            try
            {
                var (url, signIn) = await service.BeginSignInAsync(http.User.RequireUserId(), organizationId, Callback(urls.Value), ct);
                http.Response.Cookies.Append(CookieName, protection.CreateProtector(CookiePurpose).Protect(JsonSerializer.Serialize(signIn)), Cookie(http, signIn.ExpiresAtUtc));
                return TypedResults.Redirect(url.AbsoluteUri);
            }
            catch (ApplicationRuleException ex)
            {
                return Finished(urls.Value, ex);
            }
        }).WithSummary("Opens the sign-in at Microsoft (navigate a browser window here).");
        drive.MapDelete("/connection", async (Guid organizationId, HttpContext http, DriveService service, CancellationToken ct) =>
        {
            await service.DisconnectAsync(http.User.RequireUserId(), organizationId, ct);
            return TypedResults.NoContent();
        }).WithSummary("Forgets the caller's own connection.");

        drive.MapGet("/items", async (
            Guid organizationId, string? driveId, string? itemId, string? query, string? cursor, HttpContext http, DriveService service, CancellationToken ct) =>
            TypedResults.Ok(ToPage(await service.ListAsync(http.User.RequireUserId(), organizationId, driveId, itemId, query, cursor, ct))))
            .WithSummary("A folder, or search results in it, as the caller sees it. Without driveId: their own OneDrive.");
        drive.MapGet("/sites", async (Guid organizationId, string? query, string? cursor, HttpContext http, DriveService service, CancellationToken ct) =>
            TypedResults.Ok(ToPage(await service.SearchSitesAsync(http.User.RequireUserId(), organizationId, query, cursor, ct))))
            .WithSummary("SharePoint sites whose name matches.");
        drive.MapGet("/libraries", async (Guid organizationId, string? siteId, string? cursor, HttpContext http, DriveService service, CancellationToken ct) =>
            TypedResults.Ok(ToPage(await service.ListLibrariesAsync(http.User.RequireUserId(), organizationId, siteId, cursor, ct))))
            .WithSummary("The document libraries of a site.");

        v1.MapGet(CallbackPath["/api/v1".Length..], async (
            string? code, string? state, string? error, HttpContext http, DriveService service, IDataProtectionProvider protection, IOptions<PublicUrlSettings> urls, CancellationToken ct) =>
        {
            var signIn = Read(http, protection);
            http.Response.Cookies.Delete(CookieName, Cookie(http, null));
            try
            {
                if (!string.IsNullOrEmpty(error))
                {
                    return Finished(urls.Value, new ConflictException(error == "access_denied" ? "drive_connect_declined" : "drive_connect_failed"));
                }

                await service.CompleteSignInAsync(http.User.RequireUserId(), signIn, state, code, Callback(urls.Value), ct);
                return Finished(urls.Value, null);
            }
            catch (ApplicationRuleException ex)
            {
                return Finished(urls.Value, ex);
            }
        }).RequireAuthorization().WithTags("Drives").WithSummary("Microsoft sends the browser back here after the sign-in.");

        return v1;
    }

    private static Uri Callback(PublicUrlSettings urls) => urls.Link(CallbackPath.TrimStart('/'));

    /// <summary>A small page of the web app that says how it went.</summary>
    private static RedirectHttpResult Finished(PublicUrlSettings urls, ApplicationRuleException? error)
    {
        var code = error is RequestValidationException { Errors: { Count: > 0 } errors } ? errors.First().Value.FirstOrDefault() : error?.Code;
        return TypedResults.Redirect((code is null ? urls.Link("drive-connected") : urls.Link("drive-connected", ("error", code))).AbsoluteUri);
    }

    private static CookieOptions Cookie(HttpContext http, DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        IsEssential = true,
        Secure = http.Request.IsHttps,
        SameSite = SameSiteMode.Lax, // Microsoft's page navigates back to us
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

    private static DriveSettingsResponse ToSettings(OrganizationDrive? drive, PublicUrlSettings urls) =>
        new(drive is not null, drive?.TenantId, drive?.ClientId, Callback(urls).AbsoluteUri);

    private static DrivePageResponse ToPage(DrivePage page) =>
        new(page.Items.Select(i => new DriveItemResponse(i.DriveId, i.Id, i.Kind, i.Name, i.ContentType, i.Size, i.ModifiedAtUtc)).ToList(), page.Next);
}
