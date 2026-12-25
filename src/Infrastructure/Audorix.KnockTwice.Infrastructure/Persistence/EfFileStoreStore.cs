using Audorix.KnockTwice.Application.Drives;
using Audorix.KnockTwice.Domain.Organizations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.KnockTwice.Infrastructure.Persistence;

/// <summary>Organizations' own storage for documents (Phase 83).</summary>
internal sealed class EfFileStoreStore(ChatXDbContext db) : IFileStoreStore
{
    public void Add(OrganizationFileStore store) => db.OrganizationFileStores.Add(store);

    public Task<OrganizationFileStore?> FindAsync(Guid storeId, CancellationToken cancellationToken) =>
        db.OrganizationFileStores.AsNoTracking().FirstOrDefaultAsync(s => s.Id == storeId, cancellationToken);

    public async Task<IReadOnlyList<OrganizationFileStore>> ListAsync(Guid organizationId, CancellationToken cancellationToken) =>
        await db.OrganizationFileStores.Where(s => s.OrganizationId == organizationId).ToListAsync(cancellationToken).ConfigureAwait(false);

    public async Task<string?> FindActiveAsync(Guid conversationId, CancellationToken cancellationToken) =>
        (await (from c in db.Conversations.AsNoTracking()
                join s in db.OrganizationFileStores.AsNoTracking() on c.OrganizationId equals s.OrganizationId
                where c.Id == conversationId && s.IsActive
                orderby s.Id
                select s).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false))?.StorageProvider;

    public async Task<(long Files, long Bytes)> CountFilesAsync(string storageProvider, CancellationToken cancellationToken)
    {
        var files = db.Attachments.AsNoTracking().Where(a => a.StorageProvider == storageProvider && !a.ContentRemoved);
        return (await files.LongCountAsync(cancellationToken).ConfigureAwait(false), await files.SumAsync(a => a.Size, cancellationToken).ConfigureAwait(false));
    }

    public void Remove(OrganizationFileStore store) => db.OrganizationFileStores.Remove(store);

    public Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken) => db.TrySaveChangesAsync(cancellationToken);
}

internal sealed class OrganizationFileStoreConfiguration : IEntityTypeConfiguration<OrganizationFileStore>
{
    public void Configure(EntityTypeBuilder<OrganizationFileStore> builder)
    {
        builder.ToTable("organization_file_stores");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Provider).HasMaxLength(16);
        builder.Property(s => s.TenantId).HasMaxLength(253);
        builder.Property(s => s.ClientId).HasMaxLength(OrganizationDrive.ClientIdMaxLength);
        builder.Property(s => s.DriveId).HasMaxLength(200);
        builder.Property(s => s.FolderId).HasMaxLength(200);
        builder.Property(s => s.Name).HasMaxLength(OrganizationFileStore.NameMaxLength);
        builder.Property(s => s.Address).HasMaxLength(OrganizationFileStore.AddressMaxLength);
        builder.Ignore(s => s.StorageProvider);
        builder.Ignore(s => s.FolderName);
        builder.HasIndex(s => new { s.OrganizationId, s.Provider, s.DriveId }).IsUnique();
        builder.HasOne<Organization>().WithMany().HasForeignKey(s => s.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}
