using System.Buffers.Text;
using System.Data.Common;
using System.Security.Cryptography;
using Audorix.KnockTwice.Application.Attachments;
using Audorix.KnockTwice.Application.Recovery;
using Audorix.KnockTwice.Domain.Attachments;
using Audorix.KnockTwice.Domain.Authorization;
using Audorix.KnockTwice.Domain.Organizations;
using Audorix.KnockTwice.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Audorix.KnockTwice.Infrastructure.Recovery;

/// <summary>
/// Checks a restored copy (Phase 87): the database's structure and content, who has access, whether stored
/// secrets can be read, and every file's size and SHA-256. It reads only, and never contacts organizations' own drives.
/// </summary>
internal sealed class RestoreVerifier(ChatXDbContext db, IAttachmentStorageProviderRegistry storages, TimeProvider time) : IRestoreVerifier
{
    private const int MaxExamples = 20;
    private const int ParallelFiles = 4;

    /// <summary>After so many files that could not be asked for, the storage itself is the problem.</summary>
    private const int MaxUnavailable = 20;

    private bool IsSqlite => db.Database.ProviderName?.EndsWith("Sqlite", StringComparison.Ordinal) == true;

    private readonly Dictionary<string, (bool Blocking, long Count, List<string> Examples)> _problems = [];

    public async Task<RestoreResult> VerifyAsync(IProgress<long> filesChecked, CancellationToken cancellationToken)
    {
        db.Database.SetCommandTimeout(TimeSpan.FromHours(1)); // Large tables are read completely.
        var result = new RestoreResult(RestoreResult.CurrentFormat, Guid.Empty, time.GetUtcNow(), null, 0, 0, 0, 0, 0, 0, 0, []);
        try
        {
            result = await CheckDatabaseAsync(result, cancellationToken).ConfigureAwait(false);
            if (!_problems.ContainsKey(RestoreProblems.MigrationsPending))
            {
                result = await CheckFilesAsync(result, filesChecked, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is DbException || ex.InnerException is DbException)
        {
            // Without the message: it can name the server.
            Add(RestoreProblems.DatabaseUnreadable, 1, [((ex as DbException) ?? (DbException)ex.InnerException!).SqlState ?? ex.GetType().Name]);
        }

        return result with { Problems = _problems.Select(p => new RestoreProblem(p.Key, p.Value.Blocking, p.Value.Count, p.Value.Examples)).ToList() };
    }

    private async Task<RestoreResult> CheckDatabaseAsync(RestoreResult result, CancellationToken cancellationToken)
    {
        if (IsSqlite)
        {
            var damage = await db.Database.SqlQueryRaw<string>("SELECT integrity_check AS \"Value\" FROM pragma_integrity_check").ToListAsync(cancellationToken).ConfigureAwait(false);
            Add(RestoreProblems.DatabaseDamaged, damage.Count(d => d != "ok"), damage.Where(d => d != "ok"));
        }

        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).ToList();
        if (pending.Count > 0)
        {
            Add(RestoreProblems.MigrationsPending, pending.Count, pending);
            return result;
        }

        var tables = db.Model.GetRelationalModel().Tables.ToList();
        if (IsSqlite)
        {
            var broken = await db.Database.SqlQueryRaw<string>("SELECT \"table\" AS \"Value\" FROM pragma_foreign_key_check").ToListAsync(cancellationToken).ConfigureAwait(false);
            Add(RestoreProblems.BrokenReferences, broken.Count, broken.Distinct());
        }
        else
        {
            // pg_restore goes on after errors unless told otherwise; then constraints or indexes are missing, or a table is empty.
            var constraints = await db.Database.SqlQueryRaw<string>(
                "SELECT conname::text AS \"Value\" FROM pg_constraint WHERE convalidated AND connamespace = current_schema()::regnamespace").ToListAsync(cancellationToken).ConfigureAwait(false);
            var indexes = await db.Database.SqlQueryRaw<string>(
                "SELECT c.relname::text AS \"Value\" FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid WHERE i.indisvalid AND c.relnamespace = current_schema()::regnamespace").ToListAsync(cancellationToken).ConfigureAwait(false);
            var missing = tables.SelectMany(t => t.ForeignKeyConstraints.Select(f => f.Name).Concat(t.UniqueConstraints.Select(u => u.Name))).Except(constraints)
                .Concat(tables.SelectMany(t => t.Indexes.Select(i => i.Name)).Except(indexes)).ToList();
            Add(RestoreProblems.SchemaIncomplete, missing.Count, missing);
        }

        foreach (var table in tables)
        {
            _ = await ReadModelSql<long>($"SELECT count(*) AS \"Value\" FROM {Quote(table.Name)}").SingleAsync(cancellationToken).ConfigureAwait(false);
        }

        await CheckAccessAsync(cancellationToken).ConfigureAwait(false);
        await CheckSecretsAsync(tables, cancellationToken).ConfigureAwait(false);
        var messages = db.ConversationEvents.AsNoTracking().Where(e => e.Body != null);
        return result with
        {
            InstallationId = await db.Installations.Select(i => i.Id).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false),
            // Not with LINQ: SQLite stores these times as text, which sorts right because all are UTC.
            DataUntilUtc = await db.Database.SqlQueryRaw<DateTimeOffset?>("SELECT max(created_at_utc) AS \"Value\" FROM conversation_events WHERE body IS NOT NULL").SingleAsync(cancellationToken).ConfigureAwait(false),
            Accounts = await db.UserProfiles.LongCountAsync(cancellationToken).ConfigureAwait(false),
            Organizations = await db.Organizations.LongCountAsync(cancellationToken).ConfigureAwait(false),
            Conversations = await db.Conversations.LongCountAsync(cancellationToken).ConfigureAwait(false),
            Messages = await messages.LongCountAsync(cancellationToken).ConfigureAwait(false),
        };
    }

    private async Task CheckAccessAsync(CancellationToken cancellationToken)
    {
        var administrators = await (from ur in db.UserRoles
                                    join r in db.Roles on ur.RoleId equals r.Id
                                    join u in db.Users on ur.UserId equals u.Id
                                    where r.Name == Roles.InstallationAdministrator && u.DisabledAtUtc == null
                                    select u.Id).CountAsync(cancellationToken).ConfigureAwait(false);
        Add(RestoreProblems.NoAdministrator, administrators == 0 ? 1 : 0, []);

        await AddAsync(RestoreProblems.AccountsWithoutProfile, db.Users.Where(u => !db.UserProfiles.Any(p => p.UserId == u.Id)).Select(u => u.Id), true, cancellationToken).ConfigureAwait(false);
        await AddAsync(RestoreProblems.WorkspaceAccessWithoutMembership,
            db.WorkspaceMembers.Where(w => w.Status == MembershipStatus.Active
                && !db.OrganizationMembers.Any(m => m.OrganizationId == w.OrganizationId && m.UserId == w.UserId && m.Status == MembershipStatus.Active)).Select(w => w.Id), true, cancellationToken).ConfigureAwait(false);
        await AddAsync(RestoreProblems.OrganizationsWithoutOwner,
            db.Organizations.Where(o => !db.OrganizationMembers.Any(m => m.OrganizationId == o.Id && m.Role == OrganizationRole.Owner && m.Status == MembershipStatus.Active)).Select(o => o.Id),
            false, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Protected values name the key they were made with. Looking it up is enough, and unlike reading the
    /// value it cannot make the copy create a new key.
    /// </summary>
    private async Task CheckSecretsAsync(List<ITable> tables, CancellationToken cancellationToken)
    {
        var keys = (await db.DataProtectionKeys.Select(k => k.FriendlyName).ToListAsync(cancellationToken).ConfigureAwait(false))
            .Select(n => n?.StartsWith("key-", StringComparison.Ordinal) == true && Guid.TryParse(n.AsSpan(4), out var id) ? id : Guid.Empty).ToHashSet();
        foreach (var (table, column) in tables.SelectMany(t => t.Columns.Where(c => c.PropertyMappings.Any(m => m.Property.Name.StartsWith("Protected", StringComparison.Ordinal))).Select(c => (t, c))))
        {
            var values = await ReadModelSql<string>($"SELECT {Quote(column.Name)} AS \"Value\" FROM {Quote(table.Name)} WHERE {Quote(column.Name)} <> ''")
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            Add(RestoreProblems.SecretsUnreadable, values.Count(v => KeyOf(v) is not { } key || !keys.Contains(key)), [$"{table.Name}.{column.Name}"]);
        }
    }

    /// <summary>Data Protection's format: four fixed bytes, then the key's identifier.</summary>
    private static Guid? KeyOf(string value)
    {
        try
        {
            var bytes = Base64Url.DecodeFromChars(value);
            return bytes.Length > 20 && bytes.AsSpan(0, 4).SequenceEqual<byte>([0x09, 0xF0, 0xC9, 0xF0]) ? new Guid(bytes.AsSpan(4, 16)) : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private async Task<RestoreResult> CheckFilesAsync(RestoreResult result, IProgress<long> progress, CancellationToken cancellationToken)
    {
        var expected = db.Attachments.AsNoTracking()
            .Where(a => !a.ContentRemoved && (a.Status == AttachmentStatus.Ready || a.Status == AttachmentStatus.Quarantined || a.Status == AttachmentStatus.Retained));
        long files = 0, bytes = 0, elsewhere = 0;
        var unavailable = 0;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            await Parallel.ForEachAsync(
                expected.Select(a => new { a.Id, a.StorageProvider, a.StorageKey, a.Size, a.Sha256 }).AsAsyncEnumerable(),
                new ParallelOptions { MaxDegreeOfParallelism = ParallelFiles, CancellationToken = stop.Token },
                async (file, token) =>
                {
                    if (OrganizationFileStore.IsCompanyStorage(file.StorageProvider))
                    {
                        Interlocked.Increment(ref elsewhere);
                        return;
                    }

                    var (problem, size) = await CheckFileAsync(file.StorageProvider, file.StorageKey, file.Size, file.Sha256, token).ConfigureAwait(false);
                    if (problem is not null)
                    {
                        lock (_problems)
                        {
                            Add(problem, 1, [file.Id.ToString()]);
                        }

                        if (problem == RestoreProblems.FilesUnavailable && Interlocked.Increment(ref unavailable) >= MaxUnavailable)
                        {
                            await stop.CancelAsync().ConfigureAwait(false);
                        }
                    }

                    Interlocked.Add(ref bytes, size);
                    progress.Report(Interlocked.Increment(ref files));
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Stopped here: the storage does not answer.
        }

        return result with { Files = files, FileBytes = bytes, FilesElsewhere = elsewhere };
    }

    private async Task<(string? Problem, long Size)> CheckFileAsync(string? provider, string key, long size, string sha256, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var content = await storages.Resolve(provider).OpenReadAsync(key, cancellationToken).ConfigureAwait(false);
                if (content is null)
                {
                    return (RestoreProblems.FilesMissing, 0);
                }

                await using (content.ConfigureAwait(false))
                {
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var buffer = new byte[128 * 1024];
                    long read = 0;
                    for (int count; (count = await content.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0; read += count)
                    {
                        hash.AppendData(buffer, 0, count);
                    }

                    var same = read == size && (sha256.Length == 0 || Convert.ToHexStringLower(hash.GetHashAndReset()) == sha256);
                    return (same ? null : RestoreProblems.FilesChanged, read);
                }
            }
            catch (Exception ex) when (ex is StorageUnavailableException or IOException or HttpRequestException or InvalidOperationException or UnauthorizedAccessException)
            {
                if (attempt == 3)
                {
                    return (RestoreProblems.FilesUnavailable, 0);
                }

                await Task.Delay(TimeSpan.FromSeconds(attempt), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task AddAsync(string code, IQueryable<Guid> ids, bool blocking, CancellationToken cancellationToken)
    {
        var count = await ids.LongCountAsync(cancellationToken).ConfigureAwait(false);
        if (count > 0)
        {
            Add(code, count, (await ids.Take(MaxExamples).ToListAsync(cancellationToken).ConfigureAwait(false)).Select(i => i.ToString()), blocking);
        }
    }

    private void Add(string code, long count, IEnumerable<string> examples, bool blocking = true)
    {
        if (count <= 0)
        {
            return;
        }

        var known = _problems.GetValueOrDefault(code, (blocking, 0, []));
        known.Examples.AddRange(examples.Take(MaxExamples - known.Examples.Count));
        _problems[code] = known with { Count = known.Count + count };
    }

#pragma warning disable EF1002 // Only names from the model are put in.
    private IQueryable<T> ReadModelSql<T>(string sql) => db.Database.SqlQueryRaw<T>(sql);
#pragma warning restore EF1002

    private static string Quote(string name) => '"' + name + '"';
}
