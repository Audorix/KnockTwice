using System.Security.Cryptography;
using Audorix.KnockTwice.Application.Drives;
using Audorix.KnockTwice.Domain.Organizations;
using Audorix.KnockTwice.Infrastructure.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Audorix.KnockTwice.Infrastructure.Persistence;

/// <summary>Company drives (Phase 81).</summary>
internal sealed class EfDriveStore(ChatXDbContext db) : IDriveStore
{
    public void Add(OrganizationDrive drive) => db.OrganizationDrives.Add(drive);

    public void Add(DriveConnection connection) => db.DriveConnections.Add(connection);

    public Task<OrganizationDrive?> FindDriveAsync(Guid organizationId, string provider, CancellationToken cancellationToken) =>
        db.OrganizationDrives.FirstOrDefaultAsync(d => d.OrganizationId == organizationId && d.Provider == provider, cancellationToken);

    public Task<DriveConnection?> FindConnectionAsync(Guid organizationId, Guid userId, string provider, CancellationToken cancellationToken) =>
        db.DriveConnections.FirstOrDefaultAsync(c => c.OrganizationId == organizationId && c.UserId == userId && c.Provider == provider, cancellationToken);

    public Task RenewAsync(DriveConnection connection, string protectedRefreshToken, CancellationToken cancellationToken) =>
        db.DriveConnections.Where(c => c.OrganizationId == connection.OrganizationId && c.UserId == connection.UserId && c.Provider == connection.Provider && c.Stamp == connection.Stamp)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ProtectedRefreshToken, protectedRefreshToken), cancellationToken);

    public Task RemoveDriveAsync(Guid organizationId, string provider, CancellationToken cancellationToken) =>
        db.OrganizationDrives.Where(d => d.OrganizationId == organizationId && d.Provider == provider).ExecuteDeleteAsync(cancellationToken);

    public Task RemoveConnectionsAsync(Guid organizationId, Guid? userId, string provider, CancellationToken cancellationToken) =>
        db.DriveConnections.Where(c => c.OrganizationId == organizationId && c.Provider == provider && (userId == null || c.UserId == userId)).ExecuteDeleteAsync(cancellationToken);

    public Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken) => db.TrySaveChangesAsync(cancellationToken);
}

/// <summary>Client secrets and refresh tokens at rest, protected with the installation's Data Protection key ring.</summary>
internal sealed class DataProtectionDriveSecretProtector(IDataProtectionProvider provider) : IDriveSecretProtector
{
    // Never rename: stored secrets are protected with this purpose.
    private readonly IDataProtector _protector = provider.CreateProtector("Audorix.KnockTwice.Drives.v1");

    public string Protect(string value) => _protector.Protect(value);

    public string? Unprotect(string value)
    {
        try
        {
            return _protector.Unprotect(value);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}

internal sealed class OrganizationDriveConfiguration : IEntityTypeConfiguration<OrganizationDrive>
{
    public void Configure(EntityTypeBuilder<OrganizationDrive> builder)
    {
        builder.ToTable("organization_drives");
        builder.HasKey(d => new { d.OrganizationId, d.Provider });
        builder.Property(d => d.Provider).HasMaxLength(16);
        builder.Property(d => d.TenantId).HasMaxLength(253);
        builder.Property(d => d.ClientId).HasMaxLength(OrganizationDrive.ClientIdMaxLength);
        builder.HasOne<Organization>().WithMany().HasForeignKey(d => d.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class DriveConnectionConfiguration : IEntityTypeConfiguration<DriveConnection>
{
    public void Configure(EntityTypeBuilder<DriveConnection> builder)
    {
        builder.ToTable("drive_connections");
        builder.HasKey(c => new { c.OrganizationId, c.UserId, c.Provider });
        builder.Property(c => c.Provider).HasMaxLength(16);
        builder.Property(c => c.Account).HasMaxLength(256);
        builder.Ignore(c => c.IsUsable);
        builder.HasOne<Organization>().WithMany().HasForeignKey(c => c.OrganizationId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<ChatXUser>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
