# Customer portal

[![tests](https://github.com/ethanzaidev-collab/customer-portal-dotnet/actions/workflows/tests.yml/badge.svg)](https://github.com/ethanzaidev-collab/customer-portal-dotnet/actions/workflows/tests.yml)

A portal where business customers see their own orders and delivery dates and report problems, and where support works on them. Orders come from an ERP over OData. The portal keeps working when the ERP is slow or down, and says how old the data is. C#, ASP.NET Core 10, EF Core, PostgreSQL, TypeScript and Vue.

> *This is a personal demo project on synthetic data.* **It has never been connected to a real SAP system.** The ERP is a stand-in written for it, after the names and types SAP publishes for two of its OData services. What was run is under [Results](#results), what was not under [Known limits](#known-limits). There is no AI in it.

## Demo

[![The order list while the ERP is down: every order is a carriage on a rail, and a notice says how old the data is](docs/images/orders-erp-down.png)](docs/demo.mp4)

**[Watch the demo (1 min 54 s)](docs/demo.mp4).** A date moves in the ERP, the ERP goes away and comes back, a lost answer does not make a second request, another company gets nowhere, and two colleagues work on one request. Recorded in the real portal; three waits are shortened ([how it was recorded](docs/demo_video_script.md)).

The supplier in this demo makes linear guides, so an order is drawn as a carriage on a rail. It stands on the confirmed day, the black mark is the day the customer asked for, and red is the distance between them.

| An order, and what changed | Two colleagues, one request |
|---|---|
| ![Order](docs/images/order.png) | ![Conflict](docs/images/conflict.png) |

## What it does

**Customers**

- see their open and shipped orders on one date scale, with what is late and by how many days
- open an order: items, part deliveries, and a list of what changed since the order appeared ("confirmed date moved from 9 Jan to 15 Jan")
- report a problem with an order or an item, follow the answers and reply

**Support**

- works through one queue, longest wait first, with assignment, status, messages to the customer and notes the customer never sees
- is told when somebody else changed the same request, sees both versions side by side, and decides
- sees whether the ERP can be read, since when not and why, and which documents made no sense

## How it works

```
 browser ──► portal ──► PostgreSQL ◄── sync, every 15 s ◄── ERP (OData V2)
             pages read only from here     GET, what changed since last time
```

A page never asks the ERP. A background job copies what changed into PostgreSQL, and pages read the copy. If the ERP is slow, pages are not. If it is gone, the copy stays, with its date. The price is that data can be some seconds old when everything works.

**Which state wins.** Every ERP document is a full snapshot, so the only question is which one is newer. The later change date wins. SAP's delivery has a change *date* but no time, so within a day something else has to decide: each request draws a number from the database before it is sent, and the later question wins. A slow answer to an early question cannot overwrite a quick answer to a late one.

**What is late to appear, vanishes or makes no sense.** Each run reaches back five minutes, for documents that were dated before they were committed. Once an hour all numbers are compared, which finds deleted documents; if more than half are missing, nothing is removed, because an account that lost its authorisation gets an empty list and not an error. A document with an unreadable value is set aside with the reason and asked for again; the others are not held up.

**Numbers.** `decimal` in C#, `numeric` in PostgreSQL, text in JSON. JavaScript has no decimal type, so the browser formats the text and never turns it into a number. A value with too many decimals is refused, not rounded.

## Safety

| What could go wrong | What stops it |
|---|---|
| A customer changes the number in the address or in a request | The company comes from the account in the database, never from the browser. Every query is filtered by it. A foreign number gets the same answer as an invented one. |
| A developer forgets that filter | PostgreSQL checks again with row level security. The portal signs in with a role that owns nothing and cannot switch the rules off. Each of the two locks is tested with the other one taken away. |
| A new page is added without a rule | Addresses are closed by default, and a test compares all of them with a list of who may use what. |
| An order moves to another company | Its history is deleted, and deliveries of the old owner no longer count. |
| An account is locked or moved | Role and company are read with every request. The next click has the new rights. |
| Send is pressed twice, or the answer gets lost | The form has a key. The same key gives the same request. |
| The same problem is typed in again, or by a colleague | It leads to the open request. A unique index decides when both arrive at the same moment. |
| Two colleagues save the same request | The second one is told what changed and by whom. Nothing is saved until they decide. A customer's reply counts as a change too. |
| An update arrives twice or in the wrong order | See above. It changes nothing, and "What changed" lists it once. |
| Another website sends requests in the customer's name | Strict cookies, and a header another site cannot set. |
| Hostile text in a report | Vue escapes it. The Content-Security-Policy allows no inline script. |
| Guessing passwords | Ten tries per account and minute. A wrong password and an unknown account look the same. |

## Results

Measured on 27 December 2026 with .NET 10.0.16 and PostgreSQL 17 on a 32-core Linux machine, everything in containers.

**Customers and other companies' data.** Each of the five customer accounts asked for every order and every request in the system, by address and by search, and tried to reply to all foreign requests. The answers were searched for anything that belongs to another company: numbers, names, texts. Nothing was found. (`IsolationTests`)

**The ERP in trouble.** Time to load the list of all 14 orders of one customer, 300 requests each, one after the other (`python3 tools/measure.py`):

| ERP | median | 95th percentile |
|---|---:|---:|
| answers normally | 6.1 ms | 8.2 ms |
| needs 30 seconds | 6.2 ms | 7.1 ms |
| answers 503 | 5.5 ms | 6.4 ms |
| drops the connection | 5.6 ms | 6.5 ms |
| breaks off in the middle | 5.0 ms | 5.8 ms |
| sends a web page instead | 5.8 ms | 6.6 ms |

After the ERP went down, customers were told after 46 seconds. The setting is 60 seconds since the last complete reading, so it depends on when that was. After it came back, the data was current again after 1 second; it can take up to the 15 seconds between two runs.

**At the same moment.** Forty sends of one form give one request. Of twenty changes to one request, one is saved and nineteen are told. Four states of an order and a delivery, in all 24 orders of arrival and each twice, end in the same state. (`RequestTests`, `SyncTests`)

**Broken on purpose.** 69 single rules were broken one at a time, and the .NET tests noticed all of them (`python3 tools/mutants.py`). In the first round they noticed 60 of 66. Three of the six had been written wrongly; the other three showed what was not tested:

- Two readings of a *delivery* on the same day that overtake each other. Only orders had been held back.
- An order that moves to another company while deliveries of the old owner exist.
- Two *different* reports with one key at the same moment. That test was added and still noticed nothing in the full run: with a cold connection pool, the first request was done before the others had a connection. The races now start with open connections.

## What is sent to the model

Nothing. There is no model.

## Run it

You need Docker with Compose. No .NET, no Node.

```
git clone https://github.com/ethanzaidev-collab/customer-portal-dotnet.git
cd customer-portal-dotnet
docker compose up --build --wait
```

Open <http://localhost:8350> and pick one of the demo accounts. Then play the ERP:

```
tools/erp.sh delay 12400105 6     move the confirmed dates of an order by six days
tools/erp.sh ship 12400102        ship what has not left yet
tools/erp.sh mode down            also: slow, error, cut, webpage, normal
```

With `down`, the notice for customers appears after about a minute. `docker compose down -v` removes everything. The first start downloads about 600 MB of images. All ports listen on 127.0.0.1 only; `.env.example` lists what can be set.

## Tests

| | Needs | |
|---|---|---|
| `./test.sh` | Docker | 131 .NET tests against a real PostgreSQL and the stand-in on a real port |
| `./e2e.sh` | Docker, Node 22+, Chrome | 11 browser tests against a fresh copy of the whole system |
| `cd web && npm ci && npm test` | Node 22+ | 10 tests for amounts, dates and the date scale |
| `python3 tools/mutants.py` | Docker, Python 3 | breaks each rule once; about eight minutes on 32 cores |

The workflow in `.github/workflows` runs all of it.

## Known limits

- **No real SAP system.** Names and types were checked against the type definitions SAP publishes on npm, version 2.1.0. How a real system behaves was not checked, and SAP's reference pages were not read. [The subset used and the assumptions behind it](docs/odata-subset.md) are listed one by one.
- **Not tested with large amounts of data.** The stand-in has 46 orders. The hourly comparison reads all documents; with hundreds of thousands it would need another way.
- **If a delivery counts in another unit than the order** (boxes and pieces), the portal does not convert. It shows the ERP's own status, which can lag behind.
- **"Today" is the UTC day.** Around midnight, an order can be called overdue some hours early or late.
- **Within a day, two portals that read the same delivery at the same moment** can show the older state until the next run, 15 seconds later.
- **No page to manage accounts**, no password reset, no second factor. Accounts are rows in the database. A company would connect its own sign-in.
- **Support sees all companies.** There are no teams or regions.
- **No attachments, no emails.** People have to look.
- **Limits on sign-in tries are kept in memory**, so each instance counts for itself, and somebody can lock an account out for a minute.
- **HTTP only.** It needs a proxy with HTTPS in front before it leaves this machine.
- English only.

## Adapting it to your business

- **Your ERP:** `src/Portal/Erp/ErpClient.cs` asks and `ErpDocuments.cs` reads. Another source only has to fill the same two records, `ErpOrder` and `ErpDelivery`, with a change date.
- **Your rules** for "late" and "partly shipped" are in `src/Portal/Orders/DeliveryProgress.cs`, without database or clock, with a test for each.
- **Your sign-in:** `src/Portal/Auth/SignIn.cs`. The rest only needs to know which account it is.

## Project layout

```
src/Portal        ASP.NET Core: Auth, Data (EF Core, migrations, row level security), Erp (sync), Orders, Requests
src/ErpStandIn    the ERP's two OData V2 services, and the switches for the demo
web               Vue and TypeScript, browser tests in web/e2e
tests             .NET tests
tools             the SDK in a container, the ERP's part in the demo, measuring, breaking rules, screenshots
docs              the OData subset, the video and how it was made, images
```

## License

MIT, see [LICENSE](LICENSE). The typeface is Archivo, under the SIL Open Font License.
