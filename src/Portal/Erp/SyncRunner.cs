using System.Text.Json;
using CustomerPortal.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CustomerPortal.Erp;

/// <summary>
/// Copies what changed in the ERP into the portal's database. Pages are served from that copy only, so the state of the ERP
/// decides how old the data is, never whether a page opens.
/// </summary>
public sealed partial class SyncRunner(IServiceScopeFactory scopes, IOptions<ErpOptions> options, TimeProvider clock, ILogger<SyncRunner> log)
{
    /// <summary>
    /// How far a run reaches back before the start of the last one. The ERP sets a change date before it commits, so a document
    /// can appear with a date that has already been passed.
    /// </summary>
    public static readonly TimeSpan Overlap = TimeSpan.FromMinutes(5);

    /// <summary>True if the ERP was read completely.</summary>
    public async Task<bool> RunAsync(CancellationToken cancel = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<Caller>().BecomeSync();
        var db = scope.ServiceProvider.GetRequiredService<PortalDb>();
        var erp = scope.ServiceProvider.GetRequiredService<ErpClient>();

        var started = clock.GetUtcNow();
        var state = await db.SyncStates.AsNoTracking().SingleAsync(cancel);
        try
        {
            bool full = state.ChangedSince is null || state.LastFullPassAt is not { } last
                || last.AddMinutes(options.Value.FullPassEveryMinutes) <= started;
            var since = full ? null : state.ChangedSince - Overlap;
            var copy = new ErpCopy(db, started, firstImport: state.DataAsOf is null);
            var run = new Run(db, copy, started, full, cancel);

            await run.AskAgainAsync(erp);
            var erpTime = await run.PassAsync(DocumentKind.Order, after => erp.OrdersAsync(since, after, cancel));

            // Deliveries only carry a day, and the ERP's day need not be the UTC day: one more day back covers every time zone.
            DateOnly? sinceDay = since is { } time ? DateOnly.FromDateTime(time.UtcDateTime).AddDays(-1) : null;
            await run.PassAsync(DocumentKind.Delivery, after => erp.DeliveriesAsync(sinceDay, after, cancel));

            await db.SyncStates.ExecuteUpdateAsync(s => s
                .SetProperty(x => x.DataAsOf, x => x.DataAsOf > started ? x.DataAsOf : started)
                .SetProperty(x => x.LastAttemptAt, started)
                .SetProperty(x => x.LastFullPassAt, x => full ? started : x.LastFullPassAt)
                // Without the ERP's clock the next run starts where this one did.
                .SetProperty(x => x.ChangedSince, x => erpTime ?? x.ChangedSince)
                .SetProperty(x => x.LastError, (string?)null)
                .SetProperty(x => x.FailingSince, (DateTimeOffset?)null), cancel);
            return true;
        }
        catch (ErpUnavailableException e)
        {
            LogFailed(e.Message);
            await db.SyncStates.ExecuteUpdateAsync(s => s
                .SetProperty(x => x.LastAttemptAt, started)
                .SetProperty(x => x.LastError, e.Message)
                .SetProperty(x => x.FailingSince, x => x.FailingSince ?? started), cancel);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "ERP sync did not finish, customers keep seeing the last copy: {Reason}")]
    private partial void LogFailed(string reason);

    /// <summary>One run over both kinds of documents.</summary>
    private sealed class Run(PortalDb db, ErpCopy copy, DateTimeOffset now, bool full, CancellationToken cancel)
    {
        private readonly PortalDb _db = db;

        public async Task<DateTimeOffset?> PassAsync(DocumentKind kind, Func<string?, Task<ErpPage>> read)
        {
            var seen = new HashSet<string>();
            DateTimeOffset? erpTime = null;
            long firstReadNo = 0;
            string? after = null;
            while (true)
            {
                long readNo = await NextReadNoAsync();
                var page = await read(after);
                if (after is null)
                {
                    (erpTime, firstReadNo) = (page.ServerTime, readNo);
                }

                // Only an empty page is the end. A short one may just be all that the ERP sends at once.
                if (page.Documents.Count == 0)
                {
                    break;
                }

                foreach (var document in page.Documents)
                {
                    string number = NumberOf(kind, document);
                    if (!seen.Add(number))
                    {
                        throw new ErpUnavailableException("The ERP sent the same page again");
                    }

                    await TakeAsync(kind, number, document, readNo);
                    after = number;
                }
            }

            if (full)
            {
                await RemoveMissingAsync(kind, seen, firstReadNo);
            }

            return erpTime;
        }

        /// <summary>Documents that could not be read last time, whatever their change date says.</summary>
        public async Task AskAgainAsync(ErpClient erp)
        {
            foreach (var problem in await _db.SyncProblems.AsNoTracking().OrderBy(p => p.DocumentNo).ToListAsync(cancel))
            {
                long readNo = await NextReadNoAsync();
                var document = problem.Kind == DocumentKind.Order
                    ? await erp.OrderAsync(problem.DocumentNo, cancel)
                    : await erp.DeliveryAsync(problem.DocumentNo, cancel);
                if (document is { } found)
                {
                    await TakeAsync(problem.Kind, problem.DocumentNo, found, readNo);
                }
                else
                {
                    await ForgetProblemAsync(problem.Kind, problem.DocumentNo);
                }
            }
        }

        private async Task TakeAsync(DocumentKind kind, string number, JsonElement document, long readNo)
        {
            try
            {
                if (kind == DocumentKind.Order)
                {
                    await copy.OrderAsync(ErpReader.Order(document), readNo, cancel);
                }
                else
                {
                    await copy.DeliveryAsync(ErpReader.Delivery(document), readNo, cancel);
                }

                await ForgetProblemAsync(kind, number);
            }
            catch (UnreadableDocumentException e)
            {
                string name = kind.ToString();
                await _db.Database.ExecuteSqlAsync($"""
                    INSERT INTO sync_problems (kind, document_no, message, first_seen_at, last_seen_at) VALUES ({name}, {number}, {e.Message}, {now}, {now})
                    ON CONFLICT (kind, document_no) DO UPDATE SET message = excluded.message, last_seen_at = excluded.last_seen_at
                    """, cancel);
            }
        }

        private async Task RemoveMissingAsync(DocumentKind kind, HashSet<string> seen, long firstReadNo)
        {
            var stored = kind == DocumentKind.Order
                ? await _db.Orders.Select(o => o.OrderNo).ToListAsync(cancel)
                : await _db.Deliveries.Select(d => d.DeliveryNo).ToListAsync(cancel);
            var missing = stored.Where(n => !seen.Contains(n)).ToList();

            // An account that lost its authorisation gets an empty list, not an error. That must not wipe the portal.
            if (missing.Count > 0 && missing.Count * 2 > stored.Count)
            {
                throw new ErpUnavailableException(
                    $"The ERP sent {seen.Count} of {stored.Count} known {(kind == DocumentKind.Order ? "orders" : "deliveries")}. Nothing was removed");
            }

            foreach (string number in missing)
            {
                await (kind == DocumentKind.Order
                    ? copy.RemoveOrderAsync(number, firstReadNo, cancel)
                    : copy.RemoveDeliveryAsync(number, firstReadNo, cancel));
                await ForgetProblemAsync(kind, number);
            }
        }

        private static string NumberOf(DocumentKind kind, JsonElement document)
        {
            try
            {
                return ErpReader.Key(document, kind == DocumentKind.Order ? "SalesOrder" : "DeliveryDocument");
            }
            catch (UnreadableDocumentException e)
            {
                throw new ErpUnavailableException($"The ERP sent a document without a number: {e.Message}", e);
            }
        }

        private Task ForgetProblemAsync(DocumentKind kind, string number) =>
            _db.SyncProblems.Where(p => p.Kind == kind && p.DocumentNo == number).ExecuteDeleteAsync(cancel);

        private Task<long> NextReadNoAsync() =>
            _db.Database.SqlQuery<long>($"SELECT nextval('read_numbers') AS \"Value\"").SingleAsync(cancel);
    }
}

/// <summary>Runs the sync at a steady pace. A failed run is simply followed by the next one.</summary>
public sealed partial class SyncWorker(SyncRunner runner, IOptions<ErpOptions> options, TimeProvider clock, ILogger<SyncWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (options.Value.SyncEnabled && !stoppingToken.IsCancellationRequested)
        {
            try
            {
                await runner.RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                // Most likely the database. The next run finds out whether it is back.
                LogError(e);
            }

            await Task.Delay(TimeSpan.FromSeconds(options.Value.SyncEverySeconds), clock, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "ERP sync broke off")]
    private partial void LogError(Exception e);
}
