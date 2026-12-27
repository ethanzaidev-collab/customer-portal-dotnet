<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { api } from '../api'
import DateRail from '../components/DateRail.vue'
import FreshnessNote from '../components/FreshnessNote.vue'
import RailScale from '../components/RailScale.vue'
import { headline, lateness, moment, money, plural, today } from '../format'
import { usePoll } from '../poll'
import { scaleFor } from '../rail'
import type { OrderList } from '../types'

const filters = [
  { value: 'open', label: 'Open' },
  { value: 'shipped', label: 'Shipped' },
  { value: 'all', label: 'All' },
]
const show = ref('open')
const search = ref('')
const page = ref(1)

const { data, error, refresh } = usePoll(() =>
  api<OrderList>('GET', `/api/orders?show=${show.value}&page=${page.value}&search=${encodeURIComponent(search.value)}`),
)
const scale = computed(() => scaleFor(data.value?.orders ?? [], today()))
const pages = computed(() => (data.value ? Math.max(1, Math.ceil(data.value.total / data.value.pageSize)) : 1))

let typing = 0
watch(search, () => {
  window.clearTimeout(typing)
  typing = window.setTimeout(() => {
    page.value = 1
    void refresh()
  }, 250)
})

function choose(value: string) {
  show.value = value
  page.value = 1
  void refresh()
}
function turn(by: number) {
  page.value += by
  void refresh()
}
</script>

<template>
  <div class="page">
    <div class="head">
      <h1>Orders</h1>
      <p v-if="data?.freshness.current && data.freshness.asOf" class="muted">Order data from {{ moment(data.freshness.asOf) }}</p>
    </div>
    <p v-if="error" class="notice bad" role="alert">{{ error }}</p>
    <FreshnessNote v-if="data" :freshness="data.freshness" />
    <div class="head tools">
      <div class="tabs" role="group" aria-label="Which orders">
        <button v-for="f in filters" :key="f.value" type="button" :aria-pressed="show === f.value" @click="choose(f.value)">{{ f.label }}</button>
      </div>
      <div class="find">
        <label for="search" class="sr">Find an order</label>
        <input id="search" v-model="search" type="search" placeholder="Order or purchase order number" />
      </div>
    </div>

    <div v-if="data" class="sheet board">
      <div v-if="data.orders.length" class="row top">
        <span>Order</span>
        <RailScale :scale="scale" class="scale" />
        <span>Delivery</span>
        <span class="num">Net total</span>
      </div>
      <router-link v-for="o in data.orders" :key="o.orderNo" :to="`/orders/${o.orderNo}`" class="row">
        <span>
          <strong>{{ o.orderNo }}</strong>
          <small>{{ o.purchaseOrder }}</small>
        </span>
        <DateRail :progress="o" :scale="scale" class="scale" />
        <span>
          {{ headline(o) }}
          <small v-if="lateness(o)" class="late">{{ lateness(o) }}</small>
          <small v-if="o.openRequests">{{ plural(o.openRequests, 'open request') }}</small>
        </span>
        <span class="num">
          {{ money(o.netTotal, o.currency) }}
          <small>{{ plural(o.items, 'item') }}</small>
        </span>
      </router-link>
      <p v-if="!data.orders.length" class="empty">
        <strong>{{ search ? `No order matches “${search}”` : show === 'open' ? 'No open orders' : 'No orders here' }}</strong>
        {{ search ? 'Search by our order number or by your purchase order number.' : 'New orders appear here within a minute after we have entered them.' }}
      </p>
    </div>
    <div v-if="data?.orders.length" class="head">
      <p class="legend">
        <span><i class="k asked"></i>Date you asked for</span>
        <span><i class="k"></i>Confirmed</span>
        <span><i class="k half"></i>Being packed or partly shipped</span>
        <span><i class="k full"></i>Shipped</span>
        <span><i class="k dash"></i>No date yet</span>
      </p>
      <p v-if="pages > 1" class="pager">
        <button type="button" :disabled="page <= 1" @click="turn(-1)">Previous</button>
        <span>Page {{ data.page }} of {{ pages }}</span>
        <button type="button" :disabled="page >= pages" @click="turn(1)">Next</button>
      </p>
    </div>
  </div>
</template>

<style scoped>
.tools {
  align-items: center;
}
.find {
  width: min(20rem, 100%);
}
.board {
  overflow: hidden;
}
.row {
  display: grid;
  grid-template-columns: 8.5rem minmax(12rem, 1fr) 14.5rem 9rem;
  gap: 0 1.75rem;
  padding: 0.6rem 1.25rem;
  align-items: center;
  color: inherit;
  text-decoration: none;
  border-top: 1px solid var(--groove);
}
.row:hover {
  color: inherit;
}
.row:hover strong {
  text-decoration: underline;
}
a.row:hover {
  background: #f7f9fa;
}
.row:focus-visible {
  outline-offset: -3px;
}
.top {
  border-top: 0;
  color: var(--steel);
  font-size: 0.9rem;
  align-items: end;
  background: var(--face);
  position: relative;
  z-index: 1;
}
strong {
  font-weight: 600;
  color: var(--cap);
}
small {
  display: block;
  font-size: 0.875rem;
  color: var(--steel);
}
small.late {
  color: var(--late);
}
.legend {
  display: flex;
  flex-wrap: wrap;
  gap: 0.35rem 1.4rem;
  color: var(--steel);
  font-size: 0.9rem;
}
.legend span {
  display: inline-flex;
  align-items: center;
  gap: 0.45rem;
}
.k {
  width: 1.1rem;
  height: 0.7rem;
  border: 2px solid var(--cap);
  background: var(--face);
}
.k.asked {
  width: 2px;
  height: 0.95rem;
  border: 0;
  background: var(--ink);
}
.k.half {
  background: linear-gradient(90deg, var(--cap) 50%, var(--face) 50%);
}
.k.full {
  background: var(--cap);
}
.k.dash {
  border: 2px dashed var(--steel);
}
.pager {
  display: flex;
  gap: 0.9rem;
  align-items: center;
}
@media (max-width: 60rem) {
  .row {
    grid-template-columns: 1fr auto;
    gap: 0.15rem 1rem;
  }
  .top,
  .scale {
    display: none;
  }
  .row > :nth-child(3) {
    grid-column: 1 / -1;
    grid-row: 2;
  }
  .legend {
    display: none;
  }
}
</style>
