using CustomerPortal.Data;
using Microsoft.EntityFrameworkCore;

namespace CustomerPortal.Requests;

// Two sets of records on purpose. What only support may know has no place in the ones for customers.

public sealed record CustomerRequestRow(int Number, string Subject, RequestCategory Category, string? OrderNo, RequestStatus Status,
    string ReportedBy, DateTimeOffset CreatedAt, DateTimeOffset LastActivityAt);

public sealed record CustomerEntry(DateTimeOffset At, string Author, bool FromSupport, string? Body, RequestStatus? NewStatus);

public sealed record CustomerRequestView(int Number, string Subject, RequestCategory Category, string? OrderNo, string? ItemNo, RequestStatus Status,
    string Description, string ReportedBy, DateTimeOffset CreatedAt, IReadOnlyList<CustomerEntry> Entries);

public sealed record SupportRequestRow(int Number, string Company, string Subject, RequestCategory Category, string? OrderNo, RequestStatus Status,
    string? Assignee, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record SupportEntry(DateTimeOffset At, EntryKind Kind, string Author, bool FromSupport, string? Body, RequestStatus? OldStatus,
    RequestStatus? NewStatus, string? OldAssignee, string? NewAssignee, int Version);

public sealed record SupportRequestView(int Number, int Version, string Company, string Subject, RequestCategory Category, string? OrderNo, string? ItemNo,
    RequestStatus Status, int? AssigneeId, string? Assignee, string Description, string ReportedBy, DateTimeOffset CreatedAt,
    IReadOnlyList<SupportEntry> Entries);

public static class RequestViews
{
    /// <summary>What a customer may see of the log: messages, and changes of the status. Not who works on it.</summary>
    private static IQueryable<RequestEntry> ForCustomer(IQueryable<RequestEntry> entries) =>
        entries.Where(e => e.Kind == EntryKind.Message || (e.Kind == EntryKind.Change && e.NewStatus != null));

    public static async Task<List<CustomerRequestRow>> ListForCustomerAsync(PortalDb db, CancellationToken cancel)
    {
        var rows = await db.Requests.AsNoTracking()
            .Select(r => new
            {
                Row = r,
                ReportedBy = r.CreatedBy.Name,
                Last = r.Entries.Where(e => e.Kind == EntryKind.Message || (e.Kind == EntryKind.Change && e.NewStatus != null)).Max(e => (DateTimeOffset?)e.At),
            }).ToListAsync(cancel);
        return rows.Select(r => new CustomerRequestRow(r.Row.Number, r.Row.Subject, r.Row.Category, r.Row.OrderNo, r.Row.Status, r.ReportedBy,
            r.Row.CreatedAt, r.Last ?? r.Row.CreatedAt)).OrderBy(r => r.Status == RequestStatus.Resolved).ThenByDescending(r => r.LastActivityAt).ToList();
    }

    public static async Task<CustomerRequestView?> ForCustomerAsync(PortalDb db, int number, CancellationToken cancel)
    {
        var request = await db.Requests.AsNoTracking().Include(r => r.CreatedBy).FirstOrDefaultAsync(r => r.Number == number, cancel);
        if (request is null)
        {
            return null;
        }

        var entries = await ForCustomer(db.RequestEntries.AsNoTracking().Where(e => e.RequestNumber == number)).OrderBy(e => e.Id)
            .Select(e => new CustomerEntry(e.At, e.Author.Name, e.Author.Role == UserRole.Support, e.Body, e.NewStatus)).ToListAsync(cancel);
        return new CustomerRequestView(request.Number, request.Subject, request.Category, request.OrderNo, request.ItemNo, request.Status,
            request.Description, request.CreatedBy.Name, request.CreatedAt, entries);
    }

    public static async Task<SupportRequestView?> ForSupportAsync(PortalDb db, int number, CancellationToken cancel)
    {
        var request = await db.Requests.AsNoTracking().Include(r => r.CreatedBy).Include(r => r.Company).Include(r => r.Assignee)
            .FirstOrDefaultAsync(r => r.Number == number, cancel);
        if (request is null)
        {
            return null;
        }

        var entries = await db.RequestEntries.AsNoTracking().Where(e => e.RequestNumber == number).OrderBy(e => e.Id)
            .Select(e => new SupportEntry(e.At, e.Kind, e.Author.Name, e.Author.Role == UserRole.Support, e.Body, e.OldStatus, e.NewStatus,
                e.OldAssignee, e.NewAssignee, e.Version)).ToListAsync(cancel);
        return new SupportRequestView(request.Number, request.Version, request.Company.Name, request.Subject, request.Category, request.OrderNo,
            request.ItemNo, request.Status, request.AssigneeId, request.Assignee?.Name, request.Description, request.CreatedBy.Name,
            request.CreatedAt, entries);
    }
}
