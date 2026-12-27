<script setup lang="ts">
import { api } from '../api'
import StatusMark from '../components/StatusMark.vue'
import { categoryNames, moment } from '../format'
import { usePoll } from '../poll'
import type { RequestRow } from '../types'

const { data, error } = usePoll(() => api<RequestRow[]>('GET', '/api/requests'))
</script>

<template>
  <div class="page">
    <div class="head">
      <h1>Requests</h1>
      <router-link class="button primary" to="/requests/new">Report a problem</router-link>
    </div>
    <p v-if="error" class="notice bad" role="alert">{{ error }}</p>
    <div v-if="data" class="sheet">
      <table v-if="data.length" class="stack">
        <thead>
          <tr><th>Problem</th><th>Order</th><th>Status</th><th>Reported by</th><th>Last activity</th></tr>
        </thead>
        <tbody>
          <tr v-for="r in data" :key="r.number">
            <td><router-link :to="`/requests/${r.number}`">{{ r.subject }}</router-link><br /><span class="muted">{{ r.number }}, {{ categoryNames[r.category] }}</span></td>
            <td>{{ r.orderNo ?? 'No order' }}</td>
            <td><StatusMark :status="r.status" for-customer /></td>
            <td>{{ r.reportedBy }}</td>
            <td>{{ moment(r.lastActivityAt) }}</td>
          </tr>
        </tbody>
      </table>
      <p v-else class="empty"><strong>Nobody at your company has reported a problem yet</strong>If something is wrong with an order, report it here. You can follow the answers on this page.</p>
    </div>
  </div>
</template>
