<script setup lang="ts">
import { ref } from 'vue'
import { api, ApiError, newKey } from '../api'
import StatusMark from '../components/StatusMark.vue'
import { categoryNames, moment, statusForCustomer } from '../format'
import { usePoll } from '../poll'
import type { RequestView } from '../types'

const props = defineProps<{ number: string }>()
const { data, error, refresh } = usePoll(() => api<RequestView>('GET', `/api/requests/${props.number}`))

let key = newKey()
const text = ref('')
const busy = ref(false)
const problem = ref<string | null>(null)

async function reply() {
  busy.value = true
  problem.value = null
  try {
    await api('POST', `/api/requests/${props.number}/replies`, { body: text.value }, { key })
    text.value = ''
    key = newKey()
    await refresh()
  } catch (e) {
    problem.value = e instanceof ApiError ? e.message : 'Something went wrong. Try again.'
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <div class="page narrow">
    <p class="back"><router-link to="/requests">All requests</router-link></p>
    <p v-if="error" class="notice bad" role="alert">{{ error }}</p>
    <template v-if="data">
      <div>
        <h1>{{ data.subject }}</h1>
        <p class="muted">
          Request {{ data.number }}, {{ categoryNames[data.category] }}<template v-if="data.orderNo">, <router-link :to="`/orders/${data.orderNo}`">order {{ data.orderNo }}</router-link><template v-if="data.itemNo"> item {{ data.itemNo }}</template></template>
        </p>
      </div>
      <p><StatusMark :status="data.status" for-customer /></p>
      <ol class="talk">
        <li>
          <p class="by"><strong>{{ data.reportedBy }}</strong> <span class="muted">{{ moment(data.createdAt) }}</span></p>
          <p class="pre">{{ data.description }}</p>
        </li>
        <li v-for="(e, n) in data.entries" :key="n" :class="{ support: e.fromSupport }">
          <p class="by">
            <strong>{{ e.author }}<template v-if="e.fromSupport">, Torvane support</template></strong> <span class="muted">{{ moment(e.at) }}</span>
          </p>
          <p v-if="e.body" class="pre">{{ e.body }}</p>
          <p v-if="e.newStatus" class="muted">Status: {{ statusForCustomer[e.newStatus] }}</p>
        </li>
      </ol>
      <form @submit.prevent="reply">
        <div class="field">
          <label for="reply">{{ data.status === 'resolved' ? 'Not solved? Write back and we will open it again' : 'Your reply' }}</label>
          <textarea id="reply" v-model="text" maxlength="4000" rows="4" required></textarea>
        </div>
        <p v-if="problem" class="late" role="alert">{{ problem }}</p>
        <button class="primary" :disabled="busy || !text.trim()">Send reply</button>
      </form>
    </template>
  </div>
</template>

<style scoped>
.narrow {
  max-width: 50rem;
}
form {
  display: grid;
  gap: 0.9rem;
  justify-items: start;
}
.field {
  width: 100%;
}
</style>
