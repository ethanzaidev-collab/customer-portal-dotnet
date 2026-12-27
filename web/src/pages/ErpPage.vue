<script setup lang="ts">
import { api } from '../api'
import { moment, plural, waited } from '../format'
import { usePoll } from '../poll'
import type { ErpStatus } from '../types'

const { data, error } = usePoll(() => api<ErpStatus>('GET', '/api/support/erp'), 5)
</script>

<template>
  <div class="page">
    <h1>ERP connection</h1>
    <p v-if="error" class="notice bad" role="alert">{{ error }}</p>
    <template v-if="data">
      <p v-if="data.lastError" class="notice bad" role="status">
        <strong>The ERP cannot be read since {{ data.failingSince ? moment(data.failingSince) : 'the last try' }}.</strong>
        {{ data.lastError }}. The portal tries again every {{ data.syncEverySeconds }} seconds. Customers
        {{ data.freshness.current ? 'have not noticed yet.' : 'see their last copy with its date, and a notice.' }}
      </p>
      <p v-else-if="data.freshness.asOf" class="fine">Working. Read completely {{ waited(data.freshness.asOf) === '0 min' ? 'less than a minute ago' : `${waited(data.freshness.asOf)} ago` }}.</p>
      <p v-else class="notice">The first reading has not finished yet.</p>
      <dl>
        <div><dt>Customers see data from</dt><dd>{{ data.freshness.asOf ? moment(data.freshness.asOf) : 'never' }}</dd></div>
        <div><dt>Last try</dt><dd>{{ data.lastAttemptAt ? moment(data.lastAttemptAt) : 'never' }}</dd></div>
        <div><dt>Last full comparison</dt><dd>{{ data.lastFullPassAt ? moment(data.lastFullPassAt) : 'never' }}</dd></div>
        <div><dt>Copied</dt><dd>{{ plural(data.orders, 'order') }}, {{ plural(data.deliveries, 'delivery', 'deliveries') }}</dd></div>
      </dl>
      <section>
        <h2>Documents that could not be read</h2>
        <div class="sheet">
          <table v-if="data.problems.length" class="stack">
            <thead><tr><th>Document</th><th>What is wrong</th><th>First seen</th><th>Last tried</th></tr></thead>
            <tbody>
              <tr v-for="p in data.problems" :key="p.kind + p.documentNo">
                <td>{{ p.kind === 'order' ? 'Order' : 'Delivery' }} {{ p.documentNo }}</td><td>{{ p.message }}</td><td>{{ moment(p.firstSeenAt) }}</td><td>{{ moment(p.lastSeenAt) }}</td>
              </tr>
            </tbody>
          </table>
          <p v-else class="empty"><strong>None</strong>A document that makes no sense is set aside here, with the reason. The others are not held up by it.</p>
        </div>
      </section>
    </template>
  </div>
</template>

<style scoped>
dl {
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
section {
  display: grid;
  gap: 0.75rem;
}
.fine {
  border-left: 4px solid var(--cap);
  padding: 0.75rem 1rem;
  background: var(--face);
}
</style>
