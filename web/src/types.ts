// What the portal's API sends. Amounts and quantities are text on purpose: a JavaScript number would round them.
export type Decimal = `${number}`

export type Stage =
  | 'unconfirmed'
  | 'partlyConfirmed'
  | 'confirmed'
  | 'inPreparation'
  | 'partlyShipped'
  | 'shipped'
  | 'delivered'
  | 'cancelled'

export type Status = 'new' | 'inProgress' | 'waiting' | 'resolved'
export type Category = 'lateDelivery' | 'wrongQuantity' | 'damaged' | 'wrongItem' | 'paperwork' | 'other'

export interface Session {
  name: string
  role: 'customer' | 'support'
  company: string | null
}

export interface DemoAccount {
  email: string
  name: string
  belongs: string
  password: string
}

export interface Freshness {
  asOf: string | null
  current: boolean
}

export interface Progress {
  stage: Stage
  late: boolean
  requestedOn: string | null
  expectedOn: string | null
  shippedOn: string | null
}

export interface OrderRow extends Progress {
  orderNo: string
  purchaseOrder: string
  orderedOn: string | null
  currency: string
  netTotal: Decimal
  items: number
  openRequests: number
}

export interface OrderList {
  freshness: Freshness
  orders: OrderRow[]
  total: number
  page: number
  pageSize: number
}

export interface Item extends Progress {
  itemNo: string
  material: string
  description: string
  quantity: Decimal
  unit: string
  netAmount: Decimal
  shipped: Decimal | null
  confirmed: Decimal
}

export interface Delivery {
  deliveryNo: string
  plannedGoodsIssueOn: string | null
  deliverOn: string | null
  goodsIssuedOn: string | null
  receivedOn: string | null
  items: { orderItemNo: string; quantity: Decimal; unit: string }[]
}

export type ChangeKind =
  | 'confirmedDateMoved'
  | 'quantityChanged'
  | 'itemAdded'
  | 'itemCancelled'
  | 'itemRemoved'
  | 'deliveryPlanned'
  | 'deliveryShipped'
  | 'deliveryReceived'
  | 'deliveryWithdrawn'

export interface Change {
  noticedAt: string
  kind: ChangeKind
  subject: string
  oldValue: string | null
  newValue: string | null
}

export interface OrderView {
  freshness: Freshness
  updateUnreadable: boolean
  order: OrderRow
  company: string | null
  items: Item[]
  deliveries: Delivery[]
  changes: Change[]
  requests: { number: number; subject: string; status: Status }[]
}

export interface RequestRow {
  number: number
  subject: string
  category: Category
  orderNo: string | null
  status: Status
  reportedBy: string
  createdAt: string
  lastActivityAt: string
}

export interface Entry {
  at: string
  author: string
  fromSupport: boolean
  body: string | null
  newStatus: Status | null
}

export interface RequestView {
  number: number
  subject: string
  category: Category
  orderNo: string | null
  itemNo: string | null
  status: Status
  description: string
  reportedBy: string
  createdAt: string
  entries: Entry[]
}

export interface SupportRow {
  number: number
  company: string
  subject: string
  category: Category
  orderNo: string | null
  status: Status
  assignee: string | null
  createdAt: string
  updatedAt: string
}

export interface SupportEntry extends Entry {
  kind: 'message' | 'note' | 'change'
  oldStatus: Status | null
  oldAssignee: string | null
  newAssignee: string | null
  version: number
}

export interface SupportView extends Omit<RequestView, 'entries'> {
  version: number
  company: string
  assigneeId: number | null
  assignee: string | null
  entries: SupportEntry[]
}

export interface Colleague {
  id: number
  name: string
  me: boolean
}

export interface ErpStatus {
  freshness: Freshness
  lastAttemptAt: string | null
  lastFullPassAt: string | null
  lastError: string | null
  failingSince: string | null
  syncEverySeconds: number
  orders: number
  deliveries: number
  problems: { kind: 'order' | 'delivery'; documentNo: string; message: string; firstSeenAt: string; lastSeenAt: string }[]
}
