using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CustomerPortal.Data.Migrations
{
    /// <inheritdoc />
    public partial class Tables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "read_numbers");

            migrationBuilder.CreateTable(
                name: "companies",
                columns: table => new
                {
                    company_no = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_companies", x => x.company_no);
                });

            migrationBuilder.CreateTable(
                name: "deliveries",
                columns: table => new
                {
                    delivery_no = table.Column<string>(type: "text", nullable: false),
                    company_no = table.Column<string>(type: "text", nullable: false),
                    planned_goods_issue_on = table.Column<DateOnly>(type: "date", nullable: true),
                    deliver_on = table.Column<DateOnly>(type: "date", nullable: true),
                    goods_issued_on = table.Column<DateOnly>(type: "date", nullable: true),
                    received_on = table.Column<DateOnly>(type: "date", nullable: true),
                    changed_on = table.Column<DateOnly>(type: "date", nullable: false),
                    read_no = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_deliveries", x => x.delivery_no);
                });

            migrationBuilder.CreateTable(
                name: "order_changes",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    order_no = table.Column<string>(type: "text", nullable: false),
                    company_no = table.Column<string>(type: "text", nullable: false),
                    noticed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    subject = table.Column<string>(type: "text", nullable: false),
                    old_value = table.Column<string>(type: "text", nullable: true),
                    new_value = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_order_changes", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "orders",
                columns: table => new
                {
                    order_no = table.Column<string>(type: "text", nullable: false),
                    company_no = table.Column<string>(type: "text", nullable: false),
                    purchase_order = table.Column<string>(type: "text", nullable: false),
                    ordered_on = table.Column<DateOnly>(type: "date", nullable: true),
                    requested_on = table.Column<DateOnly>(type: "date", nullable: true),
                    currency = table.Column<string>(type: "text", nullable: false),
                    net_total = table.Column<decimal>(type: "numeric(16,3)", precision: 16, scale: 3, nullable: false),
                    stage = table.Column<string>(type: "text", nullable: false),
                    changed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    read_no = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_orders", x => x.order_no);
                });

            migrationBuilder.CreateTable(
                name: "sync_problems",
                columns: table => new
                {
                    kind = table.Column<string>(type: "text", nullable: false),
                    document_no = table.Column<string>(type: "text", nullable: false),
                    message = table.Column<string>(type: "text", nullable: false),
                    first_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_seen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sync_problems", x => new { x.kind, x.document_no });
                });

            migrationBuilder.CreateTable(
                name: "sync_states",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    data_as_of = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_full_pass_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "text", nullable: true),
                    failing_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    changed_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sync_states", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    email = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    password_hash = table.Column<string>(type: "text", nullable: false),
                    role = table.Column<string>(type: "text", nullable: false),
                    company_no = table.Column<string>(type: "text", nullable: true),
                    active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users", x => x.id);
                    table.CheckConstraint("ck_users_company", "(role = 'Customer') = (company_no IS NOT NULL)");
                    table.CheckConstraint("ck_users_email", "email = lower(email)");
                    table.ForeignKey(
                        name: "FK_users_companies_company_no",
                        column: x => x.company_no,
                        principalTable: "companies",
                        principalColumn: "company_no");
                });

            migrationBuilder.CreateTable(
                name: "delivery_items",
                columns: table => new
                {
                    delivery_no = table.Column<string>(type: "text", nullable: false),
                    item_no = table.Column<string>(type: "text", nullable: false),
                    order_no = table.Column<string>(type: "text", nullable: false),
                    order_item_no = table.Column<string>(type: "text", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(16,3)", precision: 16, scale: 3, nullable: false),
                    unit = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_delivery_items", x => new { x.delivery_no, x.item_no });
                    table.ForeignKey(
                        name: "FK_delivery_items_deliveries_delivery_no",
                        column: x => x.delivery_no,
                        principalTable: "deliveries",
                        principalColumn: "delivery_no",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "order_items",
                columns: table => new
                {
                    order_no = table.Column<string>(type: "text", nullable: false),
                    item_no = table.Column<string>(type: "text", nullable: false),
                    material = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(16,3)", precision: 16, scale: 3, nullable: false),
                    unit = table.Column<string>(type: "text", nullable: false),
                    net_amount = table.Column<decimal>(type: "numeric(16,3)", precision: 16, scale: 3, nullable: false),
                    cancelled = table.Column<bool>(type: "boolean", nullable: false),
                    erp_delivery_status = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_order_items", x => new { x.order_no, x.item_no });
                    table.ForeignKey(
                        name: "FK_order_items_orders_order_no",
                        column: x => x.order_no,
                        principalTable: "orders",
                        principalColumn: "order_no",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "requests",
                columns: table => new
                {
                    number = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:IdentitySequenceOptions", "'1001', '1', '', '', 'False', '1'")
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    company_no = table.Column<string>(type: "text", nullable: false),
                    order_no = table.Column<string>(type: "text", nullable: true),
                    item_no = table.Column<string>(type: "text", nullable: true),
                    category = table.Column<string>(type: "text", nullable: false),
                    subject = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    assignee_id = table.Column<int>(type: "integer", nullable: true),
                    created_by_id = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    send_key = table.Column<Guid>(type: "uuid", nullable: false),
                    open_fingerprint = table.Column<string>(type: "text", nullable: true),
                    fingerprint = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_requests", x => x.number);
                    table.ForeignKey(
                        name: "FK_requests_companies_company_no",
                        column: x => x.company_no,
                        principalTable: "companies",
                        principalColumn: "company_no",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_requests_users_assignee_id",
                        column: x => x.assignee_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_requests_users_created_by_id",
                        column: x => x.created_by_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "schedule_lines",
                columns: table => new
                {
                    order_no = table.Column<string>(type: "text", nullable: false),
                    item_no = table.Column<string>(type: "text", nullable: false),
                    line_no = table.Column<string>(type: "text", nullable: false),
                    requested_on = table.Column<DateOnly>(type: "date", nullable: true),
                    confirmed_on = table.Column<DateOnly>(type: "date", nullable: true),
                    confirmed_quantity = table.Column<decimal>(type: "numeric(16,3)", precision: 16, scale: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_schedule_lines", x => new { x.order_no, x.item_no, x.line_no });
                    table.ForeignKey(
                        name: "FK_schedule_lines_order_items_order_no_item_no",
                        columns: x => new { x.order_no, x.item_no },
                        principalTable: "order_items",
                        principalColumns: new[] { "order_no", "item_no" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "request_entries",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    request_number = table.Column<int>(type: "integer", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    author_id = table.Column<int>(type: "integer", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    body = table.Column<string>(type: "text", nullable: true),
                    old_status = table.Column<string>(type: "text", nullable: true),
                    new_status = table.Column<string>(type: "text", nullable: true),
                    old_assignee = table.Column<string>(type: "text", nullable: true),
                    new_assignee = table.Column<string>(type: "text", nullable: true),
                    version = table.Column<int>(type: "integer", nullable: false),
                    send_key = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_request_entries", x => x.id);
                    table.ForeignKey(
                        name: "FK_request_entries_requests_request_number",
                        column: x => x.request_number,
                        principalTable: "requests",
                        principalColumn: "number",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_request_entries_users_author_id",
                        column: x => x.author_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_deliveries_company_no",
                table: "deliveries",
                column: "company_no");

            migrationBuilder.CreateIndex(
                name: "IX_delivery_items_order_no",
                table: "delivery_items",
                column: "order_no");

            migrationBuilder.CreateIndex(
                name: "IX_order_changes_order_no",
                table: "order_changes",
                column: "order_no");

            migrationBuilder.CreateIndex(
                name: "IX_orders_company_no_requested_on",
                table: "orders",
                columns: new[] { "company_no", "requested_on" });

            migrationBuilder.CreateIndex(
                name: "IX_request_entries_author_id",
                table: "request_entries",
                column: "author_id");

            migrationBuilder.CreateIndex(
                name: "ux_request_entries_send_key",
                table: "request_entries",
                columns: new[] { "request_number", "author_id", "send_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_requests_assignee_id",
                table: "requests",
                column: "assignee_id");

            migrationBuilder.CreateIndex(
                name: "IX_requests_status_updated_at",
                table: "requests",
                columns: new[] { "status", "updated_at" });

            migrationBuilder.CreateIndex(
                name: "ux_requests_open_fingerprint",
                table: "requests",
                columns: new[] { "company_no", "open_fingerprint" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_requests_send_key",
                table: "requests",
                columns: new[] { "created_by_id", "send_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_users_company_no",
                table: "users",
                column: "company_no");

            migrationBuilder.CreateIndex(
                name: "IX_users_email",
                table: "users",
                column: "email",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "delivery_items");

            migrationBuilder.DropTable(
                name: "order_changes");

            migrationBuilder.DropTable(
                name: "request_entries");

            migrationBuilder.DropTable(
                name: "schedule_lines");

            migrationBuilder.DropTable(
                name: "sync_problems");

            migrationBuilder.DropTable(
                name: "sync_states");

            migrationBuilder.DropTable(
                name: "deliveries");

            migrationBuilder.DropTable(
                name: "requests");

            migrationBuilder.DropTable(
                name: "order_items");

            migrationBuilder.DropTable(
                name: "users");

            migrationBuilder.DropTable(
                name: "orders");

            migrationBuilder.DropTable(
                name: "companies");

            migrationBuilder.DropSequence(
                name: "read_numbers");
        }
    }
}
