<script setup lang="ts">
import { ref } from 'vue'
import { api } from '../api'
import StatusMark from '../components/StatusMark.vue'
import { categoryNames, waited } from '../format'
import { usePoll } from '../poll'
import type { SupportRow } from '../types'

const views = [
  { query: '', label: 'All open' },
  { query: '?whose=nobody', label: 'Nobody has it' },
  { query: '?whose=mine', label: 'Mine' },
  { query: '?status=resolved', label: 'Resolved' },
]
const view = ref('')
const { data, error, refresh } = usePoll(() => api<SupportRow[]>('GET', `/api/support/requests${view.value}`))

function choose(query: string) {
  view.value = query
  void refresh()
}
</script>

<template>
  <div class="page">
    <h1>Requests</h1>
    <p v-if="error" class="notice bad" role="alert">{{ error }}</p>
    <div class="tabs" role="group" aria-label="Which requests">
      <button v-for="v in views" :key="v.query" type="button" :aria-pressed="view === v.query" @click="choose(v.query)">{{ v.label }}</button>
    </div>
    <div v-if="data" class="sheet">
      <table v-if="data.length" class="stack">
        <thead>
          <tr><th>Problem</th><th>Company</th><th>Order</th><th>Status</th><th>Assigned to</th><th class="num">Last change</th></tr>
        </thead>
        <tbody>
          <tr v-for="r in data" :key="r.number">
            <td><router-link :to="`/support/requests/${r.number}`">{{ r.subject }}</router-link><br /><span class="muted">{{ r.number }}, {{ categoryNames[r.category] }}</span></td>
            <td>{{ r.company }}</td>
            <td><router-link v-if="r.orderNo" :to="`/orders/${r.orderNo}`">{{ r.orderNo }}</router-link><span v-else class="muted">No order</span></td>
            <td><StatusMark :status="r.status" /></td>
            <td><template v-if="r.assignee">{{ r.assignee }}</template><span v-else class="late">Nobody</span></td>
            <td class="num">{{ waited(r.updatedAt) }} ago</td>
          </tr>
        </tbody>
      </table>
      <p v-else class="empty"><strong>Nothing here</strong>New requests appear by themselves.</p>
    </div>
  </div>
</template>
