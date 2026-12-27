namespace CustomerPortal.Data;

public sealed class Company
{
    /// <summary>The ERP's customer number (SoldToParty). It ties an account to its orders.</summary>
    public required string CompanyNo { get; set; }
    public required string Name { get; set; }
}

public enum UserRole { Customer, Support }

public sealed class User
{
    public int Id { get; set; }
    public required string Email { get; set; }
    public required string Name { get; set; }
    public required string PasswordHash { get; set; }
    public required UserRole Role { get; set; }

    /// <summary>Set for customers, null for support staff. A check constraint keeps it that way.</summary>
    public string? CompanyNo { get; set; }
    public Company? Company { get; set; }
    public bool Active { get; set; } = true;
}

// ---- Copies of ERP documents. Only the sync writes them. ----

/// <summary>How far an order or an item has come. Lateness is not part of it, because it depends on the day.</summary>
public enum Stage { Unconfirmed, PartlyConfirmed, Confirmed, InPreparation, PartlyShipped, Shipped, Delivered, Cancelled }

public sealed class Order
{
    public required string OrderNo { get; set; }
    public required string CompanyNo { get; set; }
    public required string PurchaseOrder { get; set; }
    public DateOnly? OrderedOn { get; set; }
    public DateOnly? RequestedOn { get; set; }
    public required string Currency { get; set; }
    public required decimal NetTotal { get; set; }

    /// <summary>Worked out by the portal from the items and the deliveries, whenever one of them changes.</summary>
    public Stage Stage { get; set; }

    /// <summary>LastChangeDateTime of the ERP.</summary>
    public required DateTimeOffset ChangedAt { get; set; }

    /// <summary>Drawn before the request that brought this state. A higher number was asked for later.</summary>
    public required long ReadNo { get; set; }
    public List<OrderItem> Items { get; set; } = [];
}

public sealed class OrderItem
{
    public required string OrderNo { get; set; }
    public required string ItemNo { get; set; }
    public Order Order { get; set; } = null!;
    public required string Material { get; set; }
    public required string Description { get; set; }
    public required decimal Quantity { get; set; }
    public required string Unit { get; set; }
    public required decimal NetAmount { get; set; }
    public required bool Cancelled { get; set; }

    /// <summary>The ERP's own delivery status of the item: A nothing, B part, C all.</summary>
    public required string ErpDeliveryStatus { get; set; }
    public List<ScheduleLine> Schedule { get; set; } = [];
}

public sealed class ScheduleLine
{
    public required string OrderNo { get; set; }
    public required string ItemNo { get; set; }
    public required string LineNo { get; set; }
    public OrderItem Item { get; set; } = null!;
    public DateOnly? RequestedOn { get; set; }
    public DateOnly? ConfirmedOn { get; set; }
    public required decimal ConfirmedQuantity { get; set; }
}

public sealed class Delivery
{
    public required string DeliveryNo { get; set; }
    public required string CompanyNo { get; set; }
    public DateOnly? PlannedGoodsIssueOn { get; set; }
    public DateOnly? DeliverOn { get; set; }
    public DateOnly? GoodsIssuedOn { get; set; }
    public DateOnly? ReceivedOn { get; set; }

    /// <summary>LastChangeDate of the ERP: a day, no time. That is why ReadNo has to decide within a day.</summary>
    public required DateOnly ChangedOn { get; set; }
    public required long ReadNo { get; set; }
    public List<DeliveryItem> Items { get; set; } = [];
}

public sealed class DeliveryItem
{
    public required string DeliveryNo { get; set; }
    public required string ItemNo { get; set; }
    public Delivery Delivery { get; set; } = null!;
    public required string OrderNo { get; set; }
    public required string OrderItemNo { get; set; }
    public required decimal Quantity { get; set; }
    public required string Unit { get; set; }
}

public enum ChangeKind
{
    ConfirmedDateMoved, QuantityChanged, ItemAdded, ItemCancelled, ItemRemoved,
    DeliveryPlanned, DeliveryShipped, DeliveryReceived, DeliveryWithdrawn,
}

/// <summary>What the customer sees under "What changed". One row per real change, however often the ERP repeats it.</summary>
public sealed class OrderChange
{
    public long Id { get; set; }
    public required string OrderNo { get; set; }
    public required string CompanyNo { get; set; }
    public required DateTimeOffset NoticedAt { get; set; }
    public required ChangeKind Kind { get; set; }

    /// <summary>The item number, or the delivery number for the delivery kinds.</summary>
    public required string Subject { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
}

public sealed class SyncState
{
    public int Id { get; set; } = 1;

    /// <summary>The start of the last run that went through completely, on the portal's clock. Shown as "Order data from".</summary>
    public DateTimeOffset? DataAsOf { get; set; }
    public DateTimeOffset? LastAttemptAt { get; set; }
    public DateTimeOffset? LastFullPassAt { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset? FailingSince { get; set; }

    /// <summary>Where the next run starts, on the ERP's clock.</summary>
    public DateTimeOffset? ChangedSince { get; set; }
}

public enum DocumentKind { Order, Delivery }

/// <summary>A document the ERP sent that the portal could not read. It is asked for again with every run.</summary>
public sealed class SyncProblem
{
    public required DocumentKind Kind { get; set; }
    public required string DocumentNo { get; set; }
    public required string Message { get; set; }
    public required DateTimeOffset FirstSeenAt { get; set; }
    public required DateTimeOffset LastSeenAt { get; set; }
}

// ---- Requests: the problems customers report. The portal owns them. ----

public enum RequestStatus { New, InProgress, Waiting, Resolved }

public enum RequestCategory { LateDelivery, WrongQuantity, Damaged, WrongItem, Paperwork, Other }

public sealed class Request
{
    public int Number { get; set; }
    public required string CompanyNo { get; set; }
    public Company Company { get; set; } = null!;
    public string? OrderNo { get; set; }
    public string? ItemNo { get; set; }
    public required RequestCategory Category { get; set; }
    public required string Subject { get; set; }
    public required string Description { get; set; }
    public RequestStatus Status { get; set; } = RequestStatus.New;
    public int? AssigneeId { get; set; }
    public User? Assignee { get; set; }
    public required int CreatedById { get; set; }
    public User CreatedBy { get; set; } = null!;
    public required DateTimeOffset CreatedAt { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Goes up with every change. An update must name the version it was based on.</summary>
    public int Version { get; set; } = 1;

    /// <summary>Made by the browser when the form is opened, so that a repeated send is recognised.</summary>
    public required Guid SendKey { get; set; }

    /// <summary>A hash of what was reported. Unique per company while the request is open, null afterwards.</summary>
    public string? OpenFingerprint { get; set; }
    public required string Fingerprint { get; set; }
    public List<RequestEntry> Entries { get; set; } = [];
}

public enum EntryKind
{
    /// <summary>Between customer and support.</summary>
    Message,

    /// <summary>For support only. Customers never get to see one.</summary>
    Note,

    /// <summary>A change of status or assignee without a text.</summary>
    Change,
}

public sealed class RequestEntry
{
    public long Id { get; set; }
    public int RequestNumber { get; set; }
    public Request Request { get; set; } = null!;
    public required EntryKind Kind { get; set; }
    public required int AuthorId { get; set; }
    public User Author { get; set; } = null!;
    public required DateTimeOffset At { get; set; }
    public string? Body { get; set; }
    public RequestStatus? OldStatus { get; set; }
    public RequestStatus? NewStatus { get; set; }

    /// <summary>Names, not references: the log says what was true then.</summary>
    public string? OldAssignee { get; set; }
    public string? NewAssignee { get; set; }

    /// <summary>The version of the request that this entry led to.</summary>
    public required int Version { get; set; }
    public required Guid SendKey { get; set; }
}
