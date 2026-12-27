<script setup lang="ts">
import { computed } from 'vue'
import { api } from '../api'
import DateRail from '../components/DateRail.vue'
import FreshnessNote from '../components/FreshnessNote.vue'
import RailScale from '../components/RailScale.vue'
import StatusMark from '../components/StatusMark.vue'
import { changeText, day, headline, lateness, moment, money, quantity, today, unitName } from '../format'
import { usePoll } from '../poll'
import { scaleFor } from '../rail'
import { session } from '../session'
import type { OrderView } from '../types'

const props = defineProps<{ orderNo: string }>()
const { data, error } = usePoll(() => api<OrderView>('GET', `/api/orders/${encodeURIComponent(props.orderNo)}`))
const scale = computed(() => scaleFor(data.value?.items ?? [], today()))
const support = computed(() => session.value?.role === 'support')
</script>

<template>
  <div class="page">
    <p class="back"><router-link v-if="support" to="/support">All requests</router-link><router-link v-else to="/orders">All orders</router-link></p>
    <p v-if="error" class="notice bad" role="alert">{{ error }}</p>
    <template v-if="data">
      <div class="head">
        <div>
          <h1>Order {{ data.order.orderNo }}</h1>
          <p class="muted">
            <template v-if="data.company">{{ data.company }}, purchase order {{ data.order.purchaseOrder }}</template>
            <template v-else>Your purchase order {{ data.order.purchaseOrder }}</template>
          </p>
        </div>
        <router-link v-if="!support" class="button primary" :to="{ path: '/requests/new', query: { order: data.order.orderNo } }">Report a problem</router-link>
      </div>
      <FreshnessNote :freshness="data.freshness" />
      <p v-if="data.updateUnreadable" class="notice" role="status">
        <strong>This order was changed in our order system, but the change has not come through here.</strong>
        What you see may be out of date. Support has been told; ask them if a date matters to you.
      </p>
      <dl class="facts">
        <div><dt>Delivery</dt><dd>{{ headline(data.order) }}<span v-if="lateness(data.order)" class="late">{{ lateness(data.order) }}</span></dd></div>
        <div><dt>Asked for</dt><dd>{{ day(data.order.requestedOn, true) }}</dd></div>
        <div><dt>Ordered</dt><dd>{{ day(data.order.orderedOn, true) }}</dd></div>
        <div><dt>Net total</dt><dd>{{ money(data.order.netTotal, data.order.currency) }}</dd></div>
      </dl>

      <section>
        <h2>Items</h2>
        <div class="sheet board">
          <div class="row top">
            <span>Item</span><span class="num">Quantity</span><RailScale :scale="scale" class="scale" /><span>Delivery</span><span class="num">Net amount</span>
          </div>
          <div v-for="i in data.items" :key="i.itemNo" class="row" :class="{ gone: i.stage === 'cancelled' }">
            <span><strong>{{ i.description }}</strong><small>Item {{ i.itemNo }}, {{ i.material }}</small></span>
            <span class="num">
              {{ quantity(i.quantity, i.unit) }}
              <small v-if="i.stage === 'partlyShipped' && i.shipped !== null">{{ quantity(i.shipped) }} shipped</small>
              <small v-if="i.stage === 'partlyConfirmed'">{{ quantity(i.confirmed) }} confirmed</small>
            </span>
            <DateRail :progress="i" :scale="scale" class="scale" />
            <span>{{ headline(i) }}<small v-if="lateness(i)" class="late">{{ lateness(i) }}</small></span>
            <span class="num">{{ money(i.netAmount, data.order.currency) }}</span>
          </div>
        </div>
      </section>

      <div class="columns">
        <section>
          <h2>Deliveries</h2>
          <ul v-if="data.deliveries.length" class="sheet list">
            <li v-for="d in data.deliveries" :key="d.deliveryNo">
              <strong>Delivery {{ d.deliveryNo }}</strong>
              <p v-if="d.receivedOn">Left us {{ day(d.goodsIssuedOn) }}, received {{ day(d.receivedOn) }}</p>
              <p v-else-if="d.goodsIssuedOn">Left us {{ day(d.goodsIssuedOn) }}, due {{ day(d.deliverOn) }}</p>
              <p v-else>Being packed, planned to leave {{ day(d.plannedGoodsIssueOn) }}</p>
              <p class="muted">
                <template v-for="(line, n) in d.items" :key="n">{{ n ? ', ' : '' }}item {{ line.orderItemNo }}: {{ quantity(line.quantity) }} {{ unitName(line.unit) }}</template>
              </p>
            </li>
          </ul>
          <p v-else class="muted">Nothing has been packed yet.</p>
        </section>
        <section>
          <h2>What changed</h2>
          <ol v-if="data.changes.length" class="sheet list">
            <li v-for="(c, n) in data.changes" :key="n">
              <p>{{ changeText(c) }}</p>
              <p class="muted">Noticed {{ moment(c.noticedAt) }}</p>
            </li>
          </ol>
          <p v-else class="muted">Nothing since this order appeared here. New dates and shipments will be listed.</p>
        </section>
        <section>
          <h2>Requests about this order</h2>
          <ul v-if="data.requests.length" class="sheet list">
            <li v-for="r in data.requests" :key="r.number">
              <router-link :to="support ? `/support/requests/${r.number}` : `/requests/${r.number}`">{{ r.subject }}</router-link>
              <p><StatusMark :status="r.status" :for-customer="!support" /></p>
            </li>
          </ul>
          <p v-else class="muted">None.</p>
        </section>
      </div>
    </template>
  </div>
</template>

<style scoped>
.facts {
  display: flex;
  flex-wrap: wrap;
  gap: 1rem 3rem;
}
dt {
  color: var(--steel);
  font-size: 0.9rem;
}
dd {
  font-weight: 560;
}
dd .late {
  display: block;
}
section {
  display: grid;
  gap: 0.75rem;
  align-content: start;
  min-width: 0;
}
.board {
  overflow: hidden;
}
.row {
  display: grid;
  grid-template-columns: minmax(11rem, 1.1fr) 6.5rem minmax(10rem, 1.4fr) 12.5rem 8.5rem;
  gap: 0 1.5rem;
  padding: 0.6rem 1.25rem;
  align-items: center;
  border-top: 1px solid var(--groove);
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
.row strong,
.list strong {
  font-weight: 560;
}
small {
  display: block;
  font-size: 0.875rem;
  color: var(--steel);
}
small.late {
  color: var(--late);
}
.gone strong,
.gone .num {
  text-decoration: line-through;
  color: var(--steel);
}
.columns {
  display: grid;
  grid-template-columns: repeat(3, 1fr);
  gap: 1.5rem 2rem;
}
.list {
  list-style: none;
}
.list li {
  padding: 0.75rem 1rem;
  border-top: 1px solid var(--groove);
}
.list li:first-child {
  border-top: 0;
}
@media (max-width: 60rem) {
  .row {
    grid-template-columns: 1fr auto;
    gap: 0.2rem 1rem;
  }
  .top,
  .scale {
    display: none;
  }
  .columns {
    grid-template-columns: 1fr;
  }
}
</style>
