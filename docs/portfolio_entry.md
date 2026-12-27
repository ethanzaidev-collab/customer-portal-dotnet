# Portfolio entry

Kept within the limits of a typical portfolio form: a title of up to 70 characters, a role of up to 100, a description of up to 600, and up to five skills. The figures come from the runs recorded in the README. Keep them in step with it.

## Title

Customer Portal in C#/.NET: Orders, Delivery Dates, Support Requests

(68 characters)

Shorter: Customer Portal in C#/.NET and Vue (34 characters)

## Your role

Full-Stack .NET Developer (personal demo project, built end to end)

(67 characters)

## Description

A portal where business customers see their own orders and delivery dates and report problems, and support works on them. Orders come from an ERP over OData. When the ERP is slow or down, pages still open and say how old the data is. Another company's data is locked out twice, in the queries and in PostgreSQL. A repeated send gives one request, and nobody overwrites a colleague's change unseen. 152 automated tests; 69 rules broken on purpose, all noticed. Personal demo on synthetic data, the ERP is a stand-in, no real SAP system was used.

(544 characters, plain text)

Shorter:

C#/.NET portal: customers see orders and delivery dates from an ERP over OData and report problems. Works while the ERP is down. Two locks between companies, 152 tests. Personal demo, synthetic data, stand-in ERP.

(213 characters)

## Skills to tag

C#, ASP.NET Core, PostgreSQL, Vue.js, TypeScript

Also true: Entity Framework Core, OData, Docker. Pick the closest names the form offers.

## Content, in this order

1. Cover image: `docs/images/orders-erp-down.png` (every order as a carriage on a rail, while the ERP is down)
2. `docs/images/conflict.png` (two colleagues, one request)
3. `docs/images/order.png` (an order and what changed)
4. Video: `docs/demo.mp4` (1 min 54 s, no sound, captions on screen)
5. Link: https://github.com/ethanzaidev-collab/customer-portal-dotnet

All are 2880x1800, taken from the running system with `tools/screenshots.sh`. The companies and people in them are invented.
