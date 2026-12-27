using System.Data.Common;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CustomerPortal.Data;

public sealed partial class PortalDb(DbContextOptions<PortalDb> options, Caller caller) : DbContext(options)
{
    public Caller Caller { get; } = caller;

    public DbSet<Company> Companies => Set<Company>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<ScheduleLine> ScheduleLines => Set<ScheduleLine>();
    public DbSet<Delivery> Deliveries => Set<Delivery>();
    public DbSet<DeliveryItem> DeliveryItems => Set<DeliveryItem>();
    public DbSet<OrderChange> OrderChanges => Set<OrderChange>();
    public DbSet<SyncState> SyncStates => Set<SyncState>();
    public DbSet<SyncProblem> SyncProblems => Set<SyncProblem>();
    public DbSet<Request> Requests => Set<Request>();
    public DbSet<RequestEntry> RequestEntries => Set<RequestEntry>();

    // The filters below read these for every query.
    private bool AllCompanies => Caller.Access is Access.Support or Access.Sync;
    private bool SeesNotes => Caller.Access == Access.Support;
    private string? MyCompany => Caller.CompanyNo;

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => optionsBuilder.AddInterceptors(CallerToDatabase.Instance);

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // 16 digits with 3 decimals is what the ERP sends for amounts, 15 with 3 for quantities.
        configurationBuilder.Properties<decimal>().HavePrecision(16, 3);
        configurationBuilder.Properties<Stage>().HaveConversion<string>();
        configurationBuilder.Properties<UserRole>().HaveConversion<string>();
        configurationBuilder.Properties<ChangeKind>().HaveConversion<string>();
        configurationBuilder.Properties<DocumentKind>().HaveConversion<string>();
        configurationBuilder.Properties<RequestStatus>().HaveConversion<string>();
        configurationBuilder.Properties<RequestCategory>().HaveConversion<string>();
        configurationBuilder.Properties<EntryKind>().HaveConversion<string>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Company>().HasKey(c => c.CompanyNo);
        modelBuilder.Entity<User>(user =>
        {
            user.HasIndex(u => u.Email).IsUnique();
            user.HasOne(u => u.Company).WithMany().HasForeignKey(u => u.CompanyNo);
            user.ToTable(t =>
            {
                t.HasCheckConstraint("ck_users_company", "(role = 'Customer') = (company_no IS NOT NULL)");
                t.HasCheckConstraint("ck_users_email", "email = lower(email)");
            });
        });

        modelBuilder.Entity<Order>(order =>
        {
            order.HasKey(o => o.OrderNo);
            order.HasIndex(o => new { o.CompanyNo, o.RequestedOn });
            order.HasMany(o => o.Items).WithOne(i => i.Order).HasForeignKey(i => i.OrderNo);
            order.HasQueryFilter(o => AllCompanies || o.CompanyNo == MyCompany);
        });
        modelBuilder.Entity<OrderItem>(item =>
        {
            item.HasKey(i => new { i.OrderNo, i.ItemNo });
            item.HasMany(i => i.Schedule).WithOne(l => l.Item).HasForeignKey(l => new { l.OrderNo, l.ItemNo });
            item.HasQueryFilter(i => AllCompanies || i.Order.CompanyNo == MyCompany);
        });
        modelBuilder.Entity<ScheduleLine>(line =>
        {
            line.HasKey(l => new { l.OrderNo, l.ItemNo, l.LineNo });
            line.HasQueryFilter(l => AllCompanies || l.Item.Order.CompanyNo == MyCompany);
        });
        modelBuilder.Entity<Delivery>(delivery =>
        {
            delivery.HasKey(d => d.DeliveryNo);
            delivery.HasIndex(d => d.CompanyNo);
            delivery.HasMany(d => d.Items).WithOne(i => i.Delivery).HasForeignKey(i => i.DeliveryNo);
            delivery.HasQueryFilter(d => AllCompanies || d.CompanyNo == MyCompany);
        });
        modelBuilder.Entity<DeliveryItem>(item =>
        {
            item.HasKey(i => new { i.DeliveryNo, i.ItemNo });
            item.HasIndex(i => i.OrderNo);
            item.HasQueryFilter(i => AllCompanies || i.Delivery.CompanyNo == MyCompany);
        });
        modelBuilder.Entity<OrderChange>(change =>
        {
            change.HasIndex(c => c.OrderNo);
            change.HasQueryFilter(c => AllCompanies || c.CompanyNo == MyCompany);
        });
        modelBuilder.Entity<SyncState>().Property(s => s.Id).ValueGeneratedNever();
        modelBuilder.Entity<SyncProblem>().HasKey(p => new { p.Kind, p.DocumentNo });

        modelBuilder.Entity<Request>(request =>
        {
            request.HasKey(r => r.Number);
            request.Property(r => r.Number).UseIdentityAlwaysColumn().HasIdentityOptions(startValue: 1001);
            request.Property(r => r.Version).IsConcurrencyToken();
            request.HasOne(r => r.Company).WithMany().HasForeignKey(r => r.CompanyNo);
            request.HasOne(r => r.CreatedBy).WithMany().HasForeignKey(r => r.CreatedById);
            request.HasOne(r => r.Assignee).WithMany().HasForeignKey(r => r.AssigneeId);
            request.HasMany(r => r.Entries).WithOne(e => e.Request).HasForeignKey(e => e.RequestNumber);
            request.HasIndex(r => new { r.CreatedById, r.SendKey }).IsUnique().HasDatabaseName(SameSend);
            request.HasIndex(r => new { r.CompanyNo, r.OpenFingerprint }).IsUnique().HasDatabaseName(SameProblem);
            request.HasIndex(r => new { r.Status, r.UpdatedAt });
            request.HasQueryFilter(r => AllCompanies || r.CompanyNo == MyCompany);
        });
        modelBuilder.Entity<RequestEntry>(entry =>
        {
            entry.HasIndex(e => new { e.RequestNumber, e.AuthorId, e.SendKey }).IsUnique().HasDatabaseName(SameEntry);
            entry.HasQueryFilter(e => (AllCompanies || e.Request.CompanyNo == MyCompany) && (SeesNotes || e.Kind != EntryKind.Note));
        });

        modelBuilder.HasSequence<long>("read_numbers");
        UseSnakeCase(modelBuilder);
    }

    public const string SameSend = "ux_requests_send_key";
    public const string SameProblem = "ux_requests_open_fingerprint";
    public const string SameEntry = "ux_request_entries_send_key";

    [GeneratedRegex("(?<=[a-z0-9])[A-Z]")]
    private static partial Regex Hump();

    private static void UseSnakeCase(ModelBuilder modelBuilder)
    {
        static string Snake(string name) => Hump().Replace(name, m => "_" + m.Value).ToLowerInvariant();
        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            entity.SetTableName(Snake(entity.GetTableName()!));
            foreach (var property in entity.GetProperties())
            {
                property.SetColumnName(Snake(property.Name));
            }
        }
    }

    /// <summary>Tells PostgreSQL who is asking, each time a connection is taken from the pool.</summary>
    private sealed class CallerToDatabase : DbConnectionInterceptor
    {
        public static readonly CallerToDatabase Instance = new();

        public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
        {
            using var command = Command(connection, eventData);
            command.ExecuteNonQuery();
        }

        public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            await using var command = Command(connection, eventData);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        private static DbCommand Command(DbConnection connection, ConnectionEndEventData eventData)
        {
            var caller = (eventData.Context as PortalDb)?.Caller ?? new Caller();
            var command = connection.CreateCommand();
            command.CommandText = "SELECT set_config('app.access', @access, false), set_config('app.company', @company, false)";
            Add("access", caller.Access.ToString());
            Add("company", caller.CompanyNo ?? "");
            return command;

            void Add(string name, string value)
            {
                var parameter = command.CreateParameter();
                parameter.ParameterName = name;
                parameter.Value = value;
                command.Parameters.Add(parameter);
            }
        }
    }
}

/// <summary>Only for "dotnet ef migrations add". It never connects.</summary>
public sealed class PortalDbDesign : IDesignTimeDbContextFactory<PortalDb>
{
    public PortalDb CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PortalDb>().UseNpgsql("Host=design-time-only").Options, new Caller());
}
