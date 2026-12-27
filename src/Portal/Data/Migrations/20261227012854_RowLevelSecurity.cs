using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CustomerPortal.Data.Migrations;

/// <summary>
/// The second lock on the door. The queries of the portal filter by company already; here PostgreSQL does it again, for a role that
/// owns nothing and cannot switch the rules off. A query that forgets its filter gets no foreign rows. A connection on which nobody
/// said who is asking gets none at all.
/// </summary>
public partial class RowLevelSecurity : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $$ BEGIN
              IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'portal_app') THEN
                CREATE ROLE portal_app NOLOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE;
              END IF;
            END $$;

            CREATE FUNCTION app_access() RETURNS text LANGUAGE sql STABLE AS $$ SELECT coalesce(current_setting('app.access', true), '') $$;
            CREATE FUNCTION app_company() RETURNS text LANGUAGE sql STABLE AS $$ SELECT coalesce(current_setting('app.company', true), '') $$;
            CREATE FUNCTION app_sees(company text) RETURNS boolean LANGUAGE sql STABLE AS
              $$ SELECT app_access() IN ('Support', 'Sync') OR (app_access() = 'Customer' AND company = app_company()) $$;

            GRANT USAGE ON SCHEMA public TO portal_app;
            GRANT USAGE ON ALL SEQUENCES IN SCHEMA public TO portal_app;
            GRANT SELECT ON companies, users TO portal_app;

            -- Copies of ERP documents: everybody reads their own, only the sync writes.
            GRANT SELECT, INSERT, UPDATE, DELETE ON orders, order_items, schedule_lines, deliveries, delivery_items, order_changes, sync_problems TO portal_app;
            ALTER TABLE orders ENABLE ROW LEVEL SECURITY;
            ALTER TABLE order_items ENABLE ROW LEVEL SECURITY;
            ALTER TABLE schedule_lines ENABLE ROW LEVEL SECURITY;
            ALTER TABLE deliveries ENABLE ROW LEVEL SECURITY;
            ALTER TABLE delivery_items ENABLE ROW LEVEL SECURITY;
            ALTER TABLE order_changes ENABLE ROW LEVEL SECURITY;
            ALTER TABLE sync_problems ENABLE ROW LEVEL SECURITY;
            CREATE POLICY read_own ON orders FOR SELECT USING (app_sees(company_no));
            CREATE POLICY read_own ON deliveries FOR SELECT USING (app_sees(company_no));
            CREATE POLICY read_own ON order_changes FOR SELECT USING (app_sees(company_no));
            CREATE POLICY read_own ON order_items FOR SELECT USING (EXISTS (SELECT FROM orders o WHERE o.order_no = order_items.order_no));
            CREATE POLICY read_own ON schedule_lines FOR SELECT USING (EXISTS (SELECT FROM orders o WHERE o.order_no = schedule_lines.order_no));
            CREATE POLICY read_own ON delivery_items FOR SELECT USING (EXISTS (SELECT FROM deliveries d WHERE d.delivery_no = delivery_items.delivery_no));
            CREATE POLICY read_own ON sync_problems FOR SELECT USING (app_access() IN ('Support', 'Sync')
              OR (kind = 'Order' AND EXISTS (SELECT FROM orders o WHERE o.order_no = sync_problems.document_no)));
            CREATE POLICY sync_writes ON orders USING (app_access() = 'Sync');
            CREATE POLICY sync_writes ON order_items USING (app_access() = 'Sync');
            CREATE POLICY sync_writes ON schedule_lines USING (app_access() = 'Sync');
            CREATE POLICY sync_writes ON deliveries USING (app_access() = 'Sync');
            CREATE POLICY sync_writes ON delivery_items USING (app_access() = 'Sync');
            CREATE POLICY sync_writes ON order_changes USING (app_access() = 'Sync');
            CREATE POLICY sync_writes ON sync_problems USING (app_access() = 'Sync');

            INSERT INTO sync_states (id) VALUES (1);
            GRANT SELECT, UPDATE ON sync_states TO portal_app;
            ALTER TABLE sync_states ENABLE ROW LEVEL SECURITY;
            CREATE POLICY read_all ON sync_states FOR SELECT USING (app_access() <> 'None' AND app_access() <> '');
            CREATE POLICY sync_writes ON sync_states USING (app_access() = 'Sync');

            -- Requests: who reported what for which company can never be changed, and the log can only grow.
            GRANT SELECT, INSERT ON requests, request_entries TO portal_app;
            GRANT UPDATE (status, assignee_id, updated_at, version, open_fingerprint) ON requests TO portal_app;
            ALTER TABLE requests ENABLE ROW LEVEL SECURITY;
            ALTER TABLE request_entries ENABLE ROW LEVEL SECURITY;
            CREATE POLICY read_own ON requests FOR SELECT USING (app_access() <> 'Sync' AND app_sees(company_no));
            CREATE POLICY report ON requests FOR INSERT WITH CHECK (app_access() = 'Customer' AND company_no = app_company());
            CREATE POLICY work ON requests FOR UPDATE USING (app_access() <> 'Sync' AND app_sees(company_no));
            CREATE POLICY read_own ON request_entries FOR SELECT USING (
              (app_access() = 'Support' OR kind <> 'Note') AND EXISTS (SELECT FROM requests r WHERE r.number = request_entries.request_number));
            CREATE POLICY write_own ON request_entries FOR INSERT WITH CHECK (
              (app_access() = 'Support' OR kind = 'Message') AND EXISTS (SELECT FROM requests r WHERE r.number = request_entries.request_number));
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("The rules about who sees what are not taken back");
}
