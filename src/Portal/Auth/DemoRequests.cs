using CustomerPortal.Data;
using CustomerPortal.Requests;

namespace CustomerPortal.Auth;

/// <summary>A few requests in different states, so that the first look at the demo is not an empty queue.</summary>
public static class DemoRequests
{
    public static List<Request> Create(Dictionary<string, User> people, DateTimeOffset now)
    {
        var (ines, jonas) = (people["Ines Falk"], people["Jonas Wirth"]);

        var rails = Report(people["Anna Reuter"], now.AddHours(-50), "12400103", RequestCategory.WrongQuantity, "Fewer carriages than on the delivery note",
            "The delivery note says 32 carriages, we counted 24. The crate was sealed when it arrived. Can you check what was packed?", "40");
        Answer(rails, ines, now.AddHours(-46), "Thank you, I have asked the warehouse for the packing record.", RequestStatus.InProgress, ines);
        Note(rails, ines, now.AddHours(-45), "Packing record shows two crates, only one is on the freight papers.");
        Answer(rails, ines, now.AddHours(-28), "There was a second crate. Could you check whether your goods-in desk has it?", RequestStatus.Waiting, ines);

        var late = Report(people["Piet Lammers"], now.AddHours(-20), "12400101", RequestCategory.LateDelivery, "We need part of this order by the original date",
            "The confirmed date has moved. Our assembly starts on the date we asked for. Would a part delivery be possible?");

        var paper = Report(people["Marco Vieri"], now.AddHours(-31), null, RequestCategory.Paperwork, "Certificates of origin for the last quarter",
            "Our customs broker needs the certificates of origin for everything delivered since October.");
        Answer(paper, jonas, now.AddHours(-6), null, RequestStatus.InProgress, jonas);

        var seals = Report(people["Yuki Arata"], now.AddHours(-9), "12400302", RequestCategory.Damaged, "End seals damaged in transport",
            "Three end seal sets arrived with torn lips. Photos can be sent if you need them.", "40");

        var labels = Report(people["Helen Dace"], now.AddHours(-120), null, RequestCategory.Other, "Please print our part number on the labels",
            "Goods-in has to look up every item. Our own part number on the label would help.");
        Answer(labels, jonas, now.AddHours(-96), "Your part numbers are now on file and will be on every label from the next delivery on.",
            RequestStatus.Resolved, jonas);

        return [labels, rails, paper, late, seals];
    }

    private static Request Report(User by, DateTimeOffset at, string? order, RequestCategory category, string subject, string text,
        string? item = null)
    {
        string print = RequestDesk.Fingerprint(by.CompanyNo, order, item, category.ToString(), subject, text);
        return new Request
        {
            CompanyNo = by.CompanyNo!,
            OrderNo = order,
            ItemNo = item,
            Category = category,
            Subject = subject,
            Description = text,
            CreatedById = by.Id,
            CreatedBy = by,
            CreatedAt = at,
            UpdatedAt = at,
            SendKey = Guid.NewGuid(),
            Fingerprint = print,
            OpenFingerprint = print,
        };
    }

    private static void Answer(Request request, User by, DateTimeOffset at, string? text, RequestStatus status, User assignee)
    {
        var (oldStatus, oldAssignee) = (request.Status, request.Assignee);
        (request.Status, request.Assignee, request.AssigneeId) = (status, assignee, assignee.Id);
        if (status == RequestStatus.Resolved)
        {
            request.OpenFingerprint = null;
        }

        var entry = Note(request, by, at, text);
        entry.Kind = text is null ? EntryKind.Change : EntryKind.Message;
        if (oldStatus != status)
        {
            (entry.OldStatus, entry.NewStatus) = (oldStatus, status);
        }

        if (oldAssignee != assignee)
        {
            (entry.OldAssignee, entry.NewAssignee) = (oldAssignee?.Name, assignee.Name);
        }
    }

    private static RequestEntry Note(Request request, User by, DateTimeOffset at, string? text)
    {
        request.Version++;
        request.UpdatedAt = at;
        var entry = new RequestEntry { Kind = EntryKind.Note, AuthorId = by.Id, Author = by, At = at, Body = text, Version = request.Version, SendKey = Guid.NewGuid() };
        request.Entries.Add(entry);
        return entry;
    }
}
