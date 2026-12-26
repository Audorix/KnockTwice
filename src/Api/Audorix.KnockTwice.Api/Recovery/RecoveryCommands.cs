using System.Globalization;
using System.Text.Json;
using Audorix.KnockTwice.Application.Recovery;
using Audorix.KnockTwice.Infrastructure.Persistence;
using Microsoft.Extensions.Options;

namespace Audorix.KnockTwice.Api.Recovery;

/// <summary>
/// Operator commands for backups and restores (Phase 87). Like the others they start no server and no
/// background work, so a restored copy sends and deletes nothing while it is checked.
/// </summary>
internal static class RecoveryCommands
{
    private const int Failed = Hosting.ChatXHost.CommandFailedExitCode;
    private const int Usage = Hosting.ChatXHost.UsageErrorExitCode;
    private const int MaxResultBytes = 256 * 1024;

    public static async Task<int> RunAsync(WebApplication app, string command, string[] args, ILogger logger)
    {
        // Settings can follow as --Name=value, as with the other commands.
        var values = args.Skip(1).TakeWhile(a => !a.StartsWith("--", StringComparison.Ordinal)).ToList();
        _ = app.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        var stopping = app.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        await using var scope = app.Services.CreateAsyncScope();
        try
        {
            return command switch
            {
                "REPORT-BACKUP" => await ReportBackupAsync(scope.ServiceProvider, values, logger, stopping).ConfigureAwait(false),
                "VERIFY-RESTORE" => await VerifyAsync(scope.ServiceProvider, values, logger, stopping).ConfigureAwait(false),
                _ => await ReportRestoreAsync(scope.ServiceProvider, values, logger, stopping).ConfigureAwait(false),
            };
        }
        catch (Exception ex) when (ex is not OptionsValidationException)
        {
            // Without the message: it can name the server.
            logger.LogError("{Command} failed ({ExceptionType}).", args[0], (ex.InnerException ?? ex).GetType().Name);
            return Failed;
        }
    }

    private static async Task<int> ReportBackupAsync(IServiceProvider services, List<string> values, ILogger logger, CancellationToken ct)
    {
        var part = values.Count > 1 ? values[1].ToUpperInvariant() : "ALL";
        if (values.Count is 0 or > 3 || values[0].ToUpperInvariant() is not ("OK" or "FAILED") || part is not ("ALL" or "DATABASE" or "FILES"))
        {
            logger.LogError("Usage: report-backup <ok|failed> [all|database|files] [\"note\"]");
            return Usage;
        }

        var succeeded = values[0].Equals("ok", StringComparison.OrdinalIgnoreCase);
        await services.GetRequiredService<RecoveryService>()
            .ReportBackupAsync(succeeded, part != "FILES", part != "DATABASE", values.ElementAtOrDefault(2), ct).ConfigureAwait(false);
        logger.LogInformation("Recorded: backup {Result}.", succeeded ? "succeeded" : "failed");
        return 0;
    }

    private static async Task<int> VerifyAsync(IServiceProvider services, List<string> values, ILogger logger, CancellationToken ct)
    {
        if (values.Count > 1)
        {
            logger.LogError("Usage: verify-restore [result.json]");
            return Usage;
        }

        logger.LogInformation("Checking the database and files of this configuration. Nothing is changed.");
        var result = await services.GetRequiredService<IRestoreVerifier>().VerifyAsync(new FileProgress(logger), ct).ConfigureAwait(false);
        logger.LogInformation(
            "{Accounts} accounts, {Organizations} organizations, {Conversations} conversations, {Messages} messages until {Until}; {Files} files ({Megabytes} MB) read, {Elsewhere} on organizations' own drives not checked.",
            result.Accounts, result.Organizations, result.Conversations, result.Messages, result.DataUntilUtc?.ToString("u", CultureInfo.InvariantCulture) ?? "-",
            result.Files, result.FileBytes / (1024 * 1024), result.FilesElsewhere);
        foreach (var problem in result.Problems)
        {
            logger.Log(problem.Blocking ? LogLevel.Error : LogLevel.Warning, "{Problem}: {Count} ({Examples})", problem.Code, problem.Count, string.Join(", ", problem.Examples));
        }

        if (values.Count == 1)
        {
            await File.WriteAllTextAsync(values[0], JsonSerializer.Serialize(result, RecoveryService.Json), ct).ConfigureAwait(false);
        }

        if (result.Succeeded)
        {
            logger.LogInformation("The restored copy is complete.");
            return 0;
        }

        logger.LogError("The restored copy is not complete.");
        return Failed;
    }

    private static async Task<int> ReportRestoreAsync(IServiceProvider services, List<string> values, ILogger logger, CancellationToken ct)
    {
        if (values.Count != 1)
        {
            logger.LogError("Usage: report-restore <result.json>");
            return Usage;
        }

        var file = new FileInfo(values[0]);
        if (!file.Exists || file.Length > MaxResultBytes)
        {
            logger.LogError("There is no result of verify-restore at this path.");
            return Failed;
        }

        var result = await services.GetRequiredService<RecoveryService>().ReportRestoreAsync(await File.ReadAllTextAsync(file.FullName, ct).ConfigureAwait(false), ct).ConfigureAwait(false);
        if (result is null)
        {
            logger.LogError("The file is not a result of verify-restore for a copy of this installation.");
            return Failed;
        }

        logger.LogInformation("Recorded: restore check {Result}.", result.Succeeded ? "succeeded" : "failed");
        return 0;
    }

    private sealed class FileProgress(ILogger logger) : IProgress<long>
    {
        public void Report(long value)
        {
            if (value % 1000 == 0)
            {
                logger.LogInformation("{Files} files read…", value);
            }
        }
    }
}
