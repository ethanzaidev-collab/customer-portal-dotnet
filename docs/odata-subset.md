# The part of SAP's OData services that is used

The portal reads two OData V2 services that SAP publishes for S/4HANA:

| Service | Entities used | What for |
|---|---|---|
| `API_SALES_ORDER_SRV` | `A_SalesOrder`, `to_Item`, `to_Item/to_ScheduleLine` | orders, items, confirmed dates |
| `API_OUTBOUND_DELIVERY_SRV;v=0002` | `A_OutbDeliveryHeader`, `to_DeliveryDocumentItem` | what is packed, shipped and received |

It only sends `GET`. The stand-in in `src/ErpStandIn` answers with the same names and formats and refuses everything it does not know.

## Where the names come from

Entity, property and navigation names, the Edm types and the maximum lengths were checked against the type definitions that SAP publishes on npm: `@sap/cloud-sdk-vdm-sales-order-service` 2.1.0 and `@sap/cloud-sdk-vdm-outbound-delivery-service` 2.1.0. They are generated from the service metadata. The reference pages on help.sap.com and api.sap.com were **not** read for this project, and **no real SAP system** was asked. The precision of the numbers (16 digits with 3 decimals for amounts, 15 with 3 for quantities) is an assumption, as is what a system answers in the cases below.

## Assumptions to check on a real system

| Assumption | What the portal does with it | If it is wrong |
|---|---|---|
| `LastChangeDateTime` of an order changes with every change a customer would care about | asks only for orders changed since the last run, minus five minutes | the change shows with the next full pass, within an hour |
| A delivery has a change **date** but no change time | asks for everything since the day before, and lets the later question win within a day | nothing; a time would only save work |
| Creating or posting a delivery does **not** change the order | works out the stage of an order from its deliveries | nothing |
| A deleted document just stops appearing | compares all numbers once an hour | nothing |
| An account without authorisation may get an empty list instead of an error | never removes more than half of the known documents | nothing |
| The server may send fewer entities than `$top` asks for | reads on until a page is empty | nothing |
| Decimals arrive as text, dates as `/Date(...)/` in UTC | reads both; anything else sets the document aside with a reason | support sees it under "ERP connection" |
| The ERP's `Date` header is its clock | the next run starts from there | without the header, each run repeats more than it needs to |
