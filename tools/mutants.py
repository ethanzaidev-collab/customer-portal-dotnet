#!/usr/bin/env python3
"""Breaks one rule at a time and checks that the tests notice.

    python3 tools/mutants.py            all of them
    python3 tools/mutants.py sync       those with "sync" in the name

Every mutant gets its own copy of the source and its own database. One that does not compile counts as an error here, not as noticed.
"""
import concurrent.futures
import os
import pathlib
import shutil
import subprocess
import sys
import tempfile

ROOT = pathlib.Path(__file__).resolve().parent.parent
P = "src/Portal/"
DB, DESK, COPY, RUN, READ, CLIENT = P + "Data/PortalDb.cs", P + "Requests/RequestDesk.cs", P + "Erp/ErpCopy.cs", P + "Erp/SyncRunner.cs", P + "Erp/ErpDocuments.cs", P + "Erp/ErpClient.cs"
RULES = next((ROOT / P / "Data/Migrations").glob("*_RowLevelSecurity.cs")).relative_to(ROOT).as_posix()
SIGN, VIEW, ORD, PROG, APP, HTTP, ENDS = P + "Auth/SignIn.cs", P + "Requests/RequestViews.cs", P + "Orders/OrderEndpoints.cs", P + "Orders/DeliveryProgress.cs", P + "PortalApp.cs", P + "Http.cs", P + "Requests/RequestEndpoints.cs"

TABLES = next((ROOT / P / "Data/Migrations").glob("*_Tables.cs")).relative_to(ROOT).as_posix()
COLUMNS = {
    "ux_requests_send_key": ("requests", '"created_by_id", "send_key"'),
    "ux_requests_open_fingerprint": ("requests", '"company_no", "open_fingerprint"'),
    "ux_request_entries_send_key": ("request_entries", '"request_number", "author_id", "send_key"'),
}


def unique(index, value="true"):
    table, columns = COLUMNS[index]
    gap = "\n                "
    return f'name: "{index}",{gap}table: "{table}",{gap}columns: new[] {{ {columns} }},{gap}unique: {value}'


# name, file, what stands there, what to put instead
MUTANTS = [
    # who sees what
    ("isolation: orders are not filtered", DB, "o => AllCompanies || o.CompanyNo == MyCompany", "o => true"),
    ("isolation: items are not filtered", DB, "i => AllCompanies || i.Order.CompanyNo == MyCompany", "i => true"),
    ("isolation: schedule lines are not filtered", DB, "l => AllCompanies || l.Item.Order.CompanyNo == MyCompany", "l => true"),
    ("isolation: deliveries are not filtered", DB, "d => AllCompanies || d.CompanyNo == MyCompany", "d => true"),
    ("isolation: delivery items are not filtered", DB, "i => AllCompanies || i.Delivery.CompanyNo == MyCompany", "i => true"),
    ("isolation: changes are not filtered", DB, "c => AllCompanies || c.CompanyNo == MyCompany", "c => true"),
    ("isolation: requests are not filtered", DB, "r => AllCompanies || r.CompanyNo == MyCompany", "r => true"),
    ("isolation: notes are not filtered", DB, " && (SeesNotes || e.Kind != EntryKind.Note)", ""),
    ("isolation: PostgreSQL lets customers see all", RULES, "(app_access() = 'Customer' AND company = app_company())", "app_access() = 'Customer'"),
    ("isolation: PostgreSQL forgets one table", RULES, "ALTER TABLE delivery_items ENABLE ROW LEVEL SECURITY;", ""),
    ("isolation: PostgreSQL shows notes", RULES, "(app_access() = 'Support' OR kind <> 'Note') AND EXISTS", "EXISTS"),
    ("isolation: PostgreSQL accepts reports for others", RULES, "app_access() = 'Customer' AND company_no = app_company());\n            CREATE POLICY work", "app_access() = 'Customer');\n            CREATE POLICY work"),
    ("isolation: customers may write orders", RULES, "CREATE POLICY sync_writes ON orders USING (app_access() = 'Sync')", "CREATE POLICY sync_writes ON orders USING (app_sees(company_no))"),
    ("isolation: the order in a report is not checked", DESK, "if (items is null)", "items ??= [];\n            if (items.Count < 0)"),
    ("isolation: history moves with the order", COPY, "stored.CompanyNo != next.CompanyNo", "stored.CompanyNo == \"\""),
    ("isolation: deliveries of others count", COPY, "i.OrderNo == order && i.Delivery.CompanyNo == company", "i.OrderNo == order"),
    ("isolation: assignments show to customers", VIEW, "entries.Where(e => e.Kind == EntryKind.Message || (e.Kind == EntryKind.Change && e.NewStatus != null))", "entries.Where(e => e.Kind != EntryKind.Note)"),
    ("access: an address without a rule is open", SIGN, "authorization.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();", ""),
    ("access: customers may use the support desk", ENDS, 'MapGroup("/api/support").RequireAuthorization(Policies.Support)', 'MapGroup("/api/support").RequireAuthorization()'),
    ("access: locked accounts stay in", SIGN, "u.Id == id && u.Active", "u.Id == id"),
    ("access: guessing is not slowed down", SIGN, " || !limit.Allows(email)", ""),
    ("access: requests from other sites pass", HTTP, 'context.Request.Headers[OwnHeader] != "1"', "false"),
    ("access: unknown fields are ignored", HTTP, "options.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;", ""),
    # one problem, one request; nobody overwrites anybody
    ("requests: a repeated key is not looked up", DESK, "r.CreatedById == caller.UserId && r.SendKey == sendKey", "r.CreatedById == -1 && r.SendKey == sendKey"),
    ("requests: the database allows a repeated send", TABLES, unique("ux_requests_send_key"), unique("ux_requests_send_key", "false")),
    ("requests: the database allows the same open problem twice", TABLES, unique("ux_requests_open_fingerprint"), unique("ux_requests_open_fingerprint", "false")),
    ("requests: the database allows a repeated reply", TABLES, unique("ux_request_entries_send_key"), unique("ux_request_entries_send_key", "false")),
    ("requests: one key, two texts", DESK, "before.Fingerprint == fingerprint ? Results", "before.Number != 0 ? Results"),
    ("requests: resolved problems block new ones", DESK, "request.OpenFingerprint = null;", ""),
    ("requests: the item is not part of the problem", DESK, "caller.CompanyNo!, orderNo, itemNo, category", "caller.CompanyNo!, orderNo, null, category"),
    ("requests: the version is not compared", DESK, "if (request.Version != basedOn)", "if (basedOn < 0)"),
    ("requests: the database does not compare the version", DB, "request.Property(r => r.Version).IsConcurrencyToken();", ""),
    ("requests: a clash is reported as saved", DESK, "        catch (DbUpdateConcurrencyException)\n        {\n            return false;", "        catch (DbUpdateConcurrencyException)\n        {\n            return true;"),
    ("requests: a repeated save looks like a clash", DESK, "e.AuthorId == caller.UserId && e.SendKey == sendKey", "e.AuthorId == -1 && e.SendKey == sendKey"),
    ("requests: resolving needs no answer", DESK, "(text == \"\" || form.Internal)", "false"),
    ("requests: resolving with a note is enough", DESK, "(text == \"\" || form.Internal)", "text == \"\""),
    ("requests: a reply does not reopen", DESK, "RequestStatus.Waiting or RequestStatus.Resolved", "RequestStatus.Waiting"),
    ("requests: customers can be given work", DESK, "u.Role == UserRole.Support && u.Active", "u.Active"),
    ("requests: the version header is optional", ENDS, 'int.TryParse(http.Headers.IfMatch.ToString().Trim(\'"\'), out int version)', 'int.TryParse(http.Headers.IfMatch.ToString().Trim(\'"\'), out int version) || true'),
    # the ERP
    ("sync: the last answer wins", COPY, "return byDate > 0 || (byDate == 0 && readNo > storedReadNo);", "return true;"),
    ("sync: within a day the first answer wins", COPY, "(byDate == 0 && readNo > storedReadNo)", "false"),
    ("sync: the change date is ignored", COPY, "return byDate > 0 || (byDate == 0 && readNo > storedReadNo);", "return readNo > storedReadNo;"),
    ("sync: the number is drawn after the answer", RUN, "                long readNo = await NextReadNoAsync();\n                var page = await read(after);", "                var page = await read(after);\n                long readNo = await NextReadNoAsync();"),
    ("sync: a date that did not move is announced", COPY, "if (Expected(item) != Expected(old))", "if (item.ItemNo != \"\")"),
    ("sync: a shipment is announced again", COPY, "after.GoodsIssuedOn is not null && before?.GoodsIssuedOn is null", "after.GoodsIssuedOn is not null"),
    ("sync: a failed run counts as done", RUN, ".SetProperty(x => x.LastError, e.Message)", ".SetProperty(x => x.LastError, e.Message).SetProperty(x => x.DataAsOf, started)"),
    ("sync: a failed run moves the start", RUN, ".SetProperty(x => x.LastError, e.Message)", ".SetProperty(x => x.LastError, e.Message).SetProperty(x => x.ChangedSince, started.AddDays(3))"),
    ("sync: no overlap", RUN, "state.ChangedSince - Overlap", "state.ChangedSince"),
    ("sync: deliveries of the ERP's own day only", RUN, "DateOnly.FromDateTime(time.UtcDateTime).AddDays(-1)", "DateOnly.FromDateTime(time.UtcDateTime)"),
    ("sync: everything is read every time", RUN, "bool full = state.ChangedSince is null ||", "bool full = true ||"),
    ("sync: a short page is the end", RUN, "                foreach (var document in page.Documents)\n", "                if (page.Documents.Count < 50 && after is not null) { break; }\n                foreach (var document in page.Documents)\n"),
    ("sync: the same page forever", RUN, "if (!seen.Add(number))", "if (!seen.Add(number) && number == \"\")"),
    ("sync: deleted documents stay", RUN, "            if (full)\n            {\n                await RemoveMissingAsync", "            if (full && firstReadNo < 0)\n            {\n                await RemoveMissingAsync"),
    ("sync: an empty answer wipes the portal", RUN, "if (missing.Count > 0 && missing.Count * 2 > stored.Count)", "if (missing.Count < 0)"),
    ("sync: unreadable documents are forgotten", RUN, "await run.AskAgainAsync(erp);", ""),
    ("sync: one unreadable document stops the run", RUN, "catch (UnreadableDocumentException e)\n            {\n                string name", "catch (UnreadableDocumentException e) when (e.Message == \"\")\n            {\n                string name"),
    ("sync: a shipment does not move the order", COPY, "        await UpdateStagesAsync(orders, cancel);\n        await transaction.CommitAsync(cancel);\n        return", "        await transaction.CommitAsync(cancel);\n        return"),
    ("sync: no time limit for the ERP", CLIENT, "http.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);", ""),
    ("sync: old data is not announced", ORD, "asOf is { } time && clock.GetUtcNow() - time <= TimeSpan.FromSeconds(erp.StaleAfterSeconds)", "asOf is not null"),
    # numbers and dates
    ("numbers: rounding instead of refusing", READ, "decimal.Round(number, 3) == number && ", ""),
    ("numbers: amounts go through a double", READ, "            ? number\n", "            ? (decimal)(double)number\n"),
    ("numbers: amounts are sent as JSON numbers", HTTP, 'writer.WriteStringValue(value.ToString("0.###", CultureInfo.InvariantCulture))', "writer.WriteNumberValue(value)"),
    ("numbers: exponents are accepted", READ, "NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint", "NumberStyles.Float"),
    ("progress: boxes are subtracted from pieces", PROG, "deliveries.All(d => d.Unit == item.Unit)", "true"),
    ("progress: packed counts as shipped", PROG, "var gone = deliveries.Where(d => d.Delivery.GoodsIssuedOn is not null).ToList();", "var gone = deliveries.ToList();"),
    ("progress: shipped goods are late", PROG, "bool late = open && (", "bool late = ("),
    ("progress: today is overdue already", PROG, "today > (expected", "today >= (expected"),
    ("progress: leading zeros matter", PROG, "a.TrimStart('0') == b.TrimStart('0')", "a == b"),
    ("progress: one shipped item ships the order", PROG, "alive.All(s => s is Stage.Shipped or Stage.Delivered)", "alive.Any(s => s is Stage.Shipped or Stage.Delivered)"),
]


def run(mutant):
    name, file, old, new = mutant
    with tempfile.TemporaryDirectory(prefix="mutant-", dir=ROOT / "var") as folder:
        copy = pathlib.Path(folder) / "repo"
        skip = shutil.ignore_patterns("bin", "obj", "node_modules", ".cache", ".git", "var", "web", "docs")
        shutil.copytree(ROOT, copy, ignore=skip)
        target = copy / file
        source = target.read_text()
        if source.count(old) != 1:
            return name, f"ERROR: the place to break was found {source.count(old)} times"
        target.write_text(source.replace(old, new))
        env = os.environ | {"NUGET_CACHE": str(ROOT / ".cache/nuget")}
        try:
            result = subprocess.run(["sh", "./test.sh"], cwd=copy, env=env, capture_output=True, text=True, timeout=420)
        except subprocess.TimeoutExpired:
            return name, "ERROR: did not finish"
        output = result.stdout + result.stderr
        if "Passed!" in output and result.returncode == 0:
            return name, "NOT NOTICED"
        if "Failed!" not in output:
            return name, "ERROR: " + next((line.strip()[:200] for line in output.splitlines() if "error" in line.lower()), "no test result")
        failed = [line.split()[1].split(".")[-1].split("(")[0] for line in output.splitlines() if line.startswith("  Failed ")]
        return name, f"noticed by {len(failed)}: {', '.join(sorted(set(failed))[:3])}"


def main():
    wanted = sys.argv[1] if len(sys.argv) > 1 else ""
    chosen = [m for m in MUTANTS if wanted in m[0]]
    (ROOT / "var").mkdir(exist_ok=True)
    (ROOT / ".cache/nuget").mkdir(parents=True, exist_ok=True)
    workers = max(1, min(6, (os.cpu_count() or 2) // 4))
    bad = 0
    with concurrent.futures.ThreadPoolExecutor(workers) as pool:
        for name, verdict in pool.map(run, chosen):
            bad += not verdict.startswith("noticed")
            print(f"{'ok  ' if verdict.startswith('noticed') else 'BAD '} {name}: {verdict}", flush=True)
    print(f"{len(chosen) - bad} of {len(chosen)} noticed")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
