namespace Audorix.KnockTwice.Contracts.V1.Organizations;

/// <summary>The organization's app registration at Microsoft or Google (Phases 81 and 82). The client secret is never returned.</summary>
/// <param name="TenantId">A Microsoft tenant (id or domain) or a Google Workspace domain.</param>
/// <param name="RedirectUri">To enter in the app registration.</param>
public sealed record DriveSettingsResponse(bool Configured, string? TenantId, string? ClientId, string RedirectUri);

/// <param name="ClientSecret">Empty keeps the saved one, unless the tenant or client id changes.</param>
public sealed record UpdateDriveSettingsRequest(string? TenantId, string? ClientId, string? ClientSecret);

/// <param name="Available">The organization has set up its drive.</param>
/// <param name="Connected">The caller has connected their own account; false also when it has to be connected again.</param>
/// <param name="Provider"><c>microsoft</c> or <c>google</c>.</param>
public sealed record DriveStatusResponse(string Provider, bool Available, bool Connected, string? Account);

/// <param name="Kind"><c>file</c>, <c>folder</c>, <c>library</c> or <c>site</c>.</param>
public sealed record DriveItemResponse(string? DriveId, string Id, string Kind, string Name, string? ContentType, long? Size, DateTimeOffset? ModifiedAtUtc);

/// <param name="NextCursor">Pass as <c>cursor</c> for the next page.</param>
public sealed record DrivePageResponse(IReadOnlyList<DriveItemResponse> Items, string? NextCursor);

/// <summary>A company drive that keeps documents of the organization's conversations (Phase 83). The credential is never returned.</summary>
/// <param name="Provider"><c>microsoft</c> or <c>google</c>.</param>
/// <param name="Active">New documents go here. Others only keep the files they have.</param>
/// <param name="ClientId">The app registration, or the service account's address.</param>
public sealed record FileStoreResponse(
    Guid Id, string Provider, string Name, string Address, string TenantId, string ClientId, bool Active, long Files, long Bytes);

/// <param name="Address">The address of the open SharePoint library or shared drive.</param>
/// <param name="TenantId">Microsoft only.</param>
/// <param name="ClientId">Microsoft only.</param>
/// <param name="Credential">The client secret, or the JSON key of the service account. Empty keeps the saved one of the same app.</param>
public sealed record SetFileStoreRequest(string? Provider, string? Address, string? TenantId, string? ClientId, string? Credential);
