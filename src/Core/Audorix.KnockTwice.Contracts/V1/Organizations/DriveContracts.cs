namespace Audorix.KnockTwice.Contracts.V1.Organizations;

/// <summary>The organization's app registration at Microsoft (Phase 81). The client secret is never returned.</summary>
/// <param name="RedirectUri">To enter in the app registration at Microsoft.</param>
public sealed record DriveSettingsResponse(bool Configured, string? TenantId, string? ClientId, string RedirectUri);

/// <param name="ClientSecret">Empty keeps the saved one, unless the tenant or client id changes.</param>
public sealed record UpdateDriveSettingsRequest(string? TenantId, string? ClientId, string? ClientSecret);

/// <param name="Available">The organization has set up its drive.</param>
/// <param name="Connected">The caller has connected their own account; false also when it has to be connected again.</param>
public sealed record DriveStatusResponse(bool Available, bool Connected, string? Account);

/// <param name="Kind"><c>file</c>, <c>folder</c>, <c>library</c> or <c>site</c>.</param>
public sealed record DriveItemResponse(string? DriveId, string Id, string Kind, string Name, string? ContentType, long? Size, DateTimeOffset? ModifiedAtUtc);

/// <param name="NextCursor">Pass as <c>cursor</c> for the next page.</param>
public sealed record DrivePageResponse(IReadOnlyList<DriveItemResponse> Items, string? NextCursor);
