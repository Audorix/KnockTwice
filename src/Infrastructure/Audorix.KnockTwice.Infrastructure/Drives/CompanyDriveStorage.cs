using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Application.Drives;
using Audorix.KnockTwice.Domain.Organizations;
using Microsoft.Extensions.DependencyInjection;

namespace Audorix.KnockTwice.Infrastructure.Drives;

/// <summary>An organization's own SharePoint library or shared drive as attachment storage (Phase 83).</summary>
internal sealed class CompanyDriveStorage(Guid storeId, FileStoreClient client, IServiceScopeFactory scopes) : IAttachmentStorage
{
    public string Name => "CompanyDrive";

    public async Task<string> NewKeyAsync(DateTimeOffset nowUtc, CancellationToken cancellationToken) =>
        await UseAsync<string>(async (drive, token, _) => await drive.NewKeyAsync(token, cancellationToken).ConfigureAwait(false), null, cancellationToken).ConfigureAwait(false) ?? throw Unavailable(null);

    public Task PutAsync(string key, Stream content, long length, string contentType, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        return UseAsync<string>(async (drive, token, store) =>
        {
            if (content.CanSeek)
            {
                content.Position = 0;
            }

            await drive.PutAsync(token, store, key, content, length, cancellationToken).ConfigureAwait(false);
            return key;
        }, null, cancellationToken, required: true);
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken) =>
        UseAsync((drive, token, store) => drive.OpenAsync(token, store, key, cancellationToken), null, cancellationToken);

    public Task DeleteAsync(string key, CancellationToken cancellationToken) =>
        UseAsync<string>(async (drive, token, store) =>
        {
            await drive.DeleteAsync(token, store, key, cancellationToken).ConfigureAwait(false);
            return key;
        }, null, cancellationToken);

    private async Task<T?> UseAsync<T>(Func<IFileStoreProvider, string, OrganizationFileStore, Task<T?>> action, T? missing, CancellationToken cancellationToken, bool required = false)
        where T : class
    {
        OrganizationFileStore? store;
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            store = await scope.ServiceProvider.GetRequiredService<IFileStoreStore>().FindAsync(storeId, cancellationToken).ConfigureAwait(false);
        }

        if (store is null)
        {
            // Forgotten because no files were left in it.
            return required ? throw Unavailable(null) : missing;
        }

        try
        {
            return await client.UseAsync(store, (drive, token) => action(drive, token, store), cancellationToken).ConfigureAwait(false);
        }
        catch (DriveException ex)
        {
            throw Unavailable(ex);
        }
    }

    private static StorageUnavailableException Unavailable(DriveException? ex) => new("The company drive refused or is unreachable.", ex)
    {
        Code = ex?.Failure == DriveFailure.Full ? "company_storage_full" : "company_storage_unavailable",
    };
}
