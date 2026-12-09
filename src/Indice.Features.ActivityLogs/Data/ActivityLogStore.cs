using Indice.Features.ActivityLogs.Models;
using Indice.Types;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Indice.Features.ActivityLogs.EntityFrameworkCore;

/// <summary>An implementation of <see cref="IActivityLogStore"/>, using Entity Framework Core as a persistence mechanism.</summary>
public class ActivityLogStore : IActivityLogStore
{
    private readonly ActivityLogDbContext _dbContext;
    private readonly ActivityLogOptions _activityLogOptions;

    /// <summary>Creates a new instance of <see cref="ActivityLogStore"/> class.</summary>
    /// <param name="dbContext">The <see cref="ActivityLogDbContext"/> passing the configured options.</param>
    /// <param name="activityLogOptions">Options for configuring the IdentityServer activity logs mechanism.</param>
    public ActivityLogStore(
        ActivityLogDbContext dbContext,
        IOptions<ActivityLogOptions> activityLogOptions
    ) {
        _dbContext = dbContext ?? throw new ArgumentNullException(nameof(dbContext));
        _activityLogOptions = activityLogOptions?.Value ?? throw new ArgumentNullException(nameof(activityLogOptions));
    }

    /// <inheritdoc />
    public async Task<int> Cleanup(CancellationToken cancellationToken = default) {
        var retentionDays = _activityLogOptions.Cleanup.RetentionDays;
        var query = _dbContext.ActivityLogs.AsQueryable();
        switch (_dbContext.Database.ProviderName) {
            case "Npgsql.EntityFrameworkCore.PostgreSQL":
                // DateDiffDay is SQL Server only. Comparing against UTC midnight keeps the same day boundary semantics.
                var cutoff = new DateTimeOffset(DateTime.UtcNow.Date.AddDays(-retentionDays), TimeSpan.Zero);
                query = query.Where(x => x.CreatedAt < cutoff);
                break;
            case "Microsoft.EntityFrameworkCore.SqlServer":
            default:
                query = query.Where(x => EF.Functions.DateDiffDay(x.CreatedAt, DateTimeOffset.UtcNow) > retentionDays);
                break;
        }
        return await query.Take(_activityLogOptions.Cleanup.BatchSize).ExecuteDeleteAsync(cancellationToken);
    }

    /// <inheritdoc />
    public Task CreateAsync(ActivityLogEntry logEntry, CancellationToken cancellationToken = default) =>
        CreateManyAsync(new List<ActivityLogEntry> { logEntry }, cancellationToken);

    /// <inheritdoc />
    public async Task CreateManyAsync(IEnumerable<ActivityLogEntry> logEntries, CancellationToken cancellationToken = default) {
        _dbContext.ActivityLogs.AddRange(logEntries.ToDbActivityLogEntries());
        await _dbContext.SaveChangesAsync(cancellationToken);
        _dbContext.ChangeTracker.Clear();
    }

    /// <inheritdoc />
    public async Task<ResultSet<ActivityLogEntry>> ListAsync(ListOptions options, ActivityLogEntryFilter filter , CancellationToken cancellationToken = default) {
        IQueryable<Data.DbActivityLogEntry> query = _dbContext.ActivityLogs;
        if (filter is not null) {
            if (filter.From is DateTimeOffset from) {
                query = query.Where(log => log.CreatedAt >= from);
            }
            if (filter.To is DateTimeOffset to) {
                query = query.Where(log => log.CreatedAt < to.AddDays(1));
            }
            if (filter.Succeeded is bool succeeded) {
                query = query.Where(log => log.Succeeded == succeeded);
            }
            if (filter.Severity is ActivityLogSeverity severity) {
                query = query.Where(log => log.Severity == severity);
            }
            filter.SubjectFilterMode ??= SubjectFilterMode.Actor;
            switch (filter.SubjectFilterMode) {
                case SubjectFilterMode.Actor:
                    if(!string.IsNullOrWhiteSpace(filter.Subject)) {
                        query = query.Where(log => log.SubjectId == filter.Subject || log.SubjectName == filter.Subject);
                    }
                    break;
                case SubjectFilterMode.Resource:
                    if(!string.IsNullOrWhiteSpace(filter.Subject)) {
                        query = query.Where(log => log.ResourceId == filter.Subject);
                    }
                    break;
                case SubjectFilterMode.Any:
                    if(!string.IsNullOrWhiteSpace(filter.Subject)) {
                        query = query.Where(log => log.SubjectId == filter.Subject || log.SubjectName == filter.Subject || log.ResourceId == filter.Subject);
                    }
                    break;
            }
            if(!string.IsNullOrWhiteSpace(filter.ResourceId)) {
                query = query.Where(log => log.ResourceId == filter.ResourceId);
            }
            if (!string.IsNullOrWhiteSpace(filter.ActionName)) {
                query = query.Where(log => log.ActionName == filter.ActionName);
            }
            if (!string.IsNullOrWhiteSpace(filter.ApplicationId)) {
                query = query.Where(log => log.ApplicationId == filter.ApplicationId);
            }
            if (!string.IsNullOrWhiteSpace(filter.SessionId)) {
                query = query.Where(log => log.SessionId == filter.SessionId);
            }
            if (filter.MarkForReview is bool markForReview) {
                query = query.Where(log => log.Review == markForReview);
            }
            if (!string.IsNullOrWhiteSpace(filter.ResourceType)) {
                query = query.Where(log => log.ResourceType == filter.ResourceType);
            }
            if (!string.IsNullOrWhiteSpace(filter.Category)) {
                query = query.Where(log => log.Category == filter.Category);
            }
        }
        if (string.IsNullOrWhiteSpace(options?.Sort)) {
            query = query.OrderByDescending(log => log.CreatedAt);
        }
        return await query.Select(ObjectMapping.ToActivityLogEntry).ToResultSetAsync(options, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<int> UpdateAsync(Guid id, ActivityLogEntryRequest model, CancellationToken cancellationToken = default) {
        var query = _dbContext.ActivityLogs.Where(x => x.Id == id);
        return await query.ExecuteUpdateAsync(updates => updates.SetProperty(x => x.Review, model.Review));
    }

}
