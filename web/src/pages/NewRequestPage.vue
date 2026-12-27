<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { api, ApiError, newKey } from '../api'
import { categoryNames, quantity } from '../format'
import type { Category, OrderView } from '../types'

const route = useRoute()
const router = useRouter()

// Made when the form opens and kept until it is sent: pressing twice, or again after a lost answer, is still one report.
const key = newKey()
const orderNo = ref(typeof route.query.order === 'string' ? route.query.order : '')
const itemNo = ref('')
const category = ref<Category | ''>('')
const subject = ref('')
const description = ref('')
const items = ref<{ value: string; label: string }[]>([])
const busy = ref(false)
const problem = ref<ApiError | null>(null)
const already = ref<number | null>(null)

const wrong = computed(() => (field: string) => (problem.value?.field === field ? problem.value.message : null))

let asking = 0
async function loadItems() {
  const mine = ++asking
  itemNo.value = ''
  items.value = []
  const number = orderNo.value.trim()
  if (number.length < 6) return
  const view = await api<OrderView>('GET', `/api/orders/${encodeURIComponent(number)}`).catch(() => null)
  if (mine === asking && view) items.value = view.items.map((i) => ({ value: i.itemNo, label: `${i.itemNo}: ${i.description}, ${quantity(i.quantity, i.unit)}` }))
}
onMounted(loadItems)
watch(orderNo, loadItems)

async function send() {
  busy.value = true
  problem.value = null
  try {
    const created = await api<{ number: number; alreadyReported: boolean }>(
      'POST',
      '/api/requests',
      { orderNo: orderNo.value || null, itemNo: itemNo.value || null, category: category.value || null, subject: subject.value, description: description.value },
      { key },
    )
    if (created.alreadyReported) already.value = created.number
    else await router.push(`/requests/${created.number}`)
  } catch (e) {
    problem.value = e instanceof ApiError ? e : new ApiError(0, 'failed', 'Something went wrong. Try again.')
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <div class="page narrow">
    <p class="back"><router-link to="/requests">All requests</router-link></p>
    <h1>Report a problem</h1>
    <p v-if="already" class="notice" role="status">
      <strong>Your company has already reported exactly this.</strong>
      No second request was created. <router-link :to="`/requests/${already}`">Open request {{ already }}</router-link> to see where it stands or to add something.
    </p>
    <form v-else novalidate @submit.prevent="send">
      <div class="two">
        <div class="field">
          <label for="order">Order number</label>
          <input id="order" v-model="orderNo" type="text" inputmode="numeric" autocomplete="off" :aria-invalid="!!wrong('orderNo')" aria-describedby="order-hint" />
          <span v-if="wrong('orderNo')" class="wrong" role="alert">{{ wrong('orderNo') }}</span>
          <span v-else id="order-hint" class="hint">Leave empty if it is not about one order</span>
        </div>
        <div v-if="items.length" class="field">
          <label for="item">Item</label>
          <select id="item" v-model="itemNo" :aria-invalid="!!wrong('itemNo')">
            <option value="">The whole order</option>
            <option v-for="i in items" :key="i.value" :value="i.value">{{ i.label }}</option>
          </select>
          <span v-if="wrong('itemNo')" class="wrong" role="alert">{{ wrong('itemNo') }}</span>
        </div>
      </div>
      <div class="field">
        <label for="category">What kind of problem is it?</label>
        <select id="category" v-model="category" :aria-invalid="!!wrong('category')">
          <option value="" disabled>Choose one</option>
          <option v-for="(name, value) in categoryNames" :key="value" :value="value">{{ name }}</option>
        </select>
        <span v-if="wrong('category')" class="wrong" role="alert">{{ wrong('category') }}</span>
      </div>
      <div class="field">
        <label for="subject">In one line</label>
        <input id="subject" v-model="subject" type="text" maxlength="120" :aria-invalid="!!wrong('subject')" />
        <span v-if="wrong('subject')" class="wrong" role="alert">{{ wrong('subject') }}</span>
      </div>
      <div class="field">
        <label for="description">What happened?</label>
        <textarea id="description" v-model="description" maxlength="4000" rows="7" :aria-invalid="!!wrong('description')"></textarea>
        <span v-if="wrong('description')" class="wrong" role="alert">{{ wrong('description') }}</span>
      </div>
      <p v-if="problem && !problem.field" class="notice bad" role="alert">{{ problem.message }}</p>
      <p><button class="primary" :disabled="busy">Send to support</button></p>
    </form>
  </div>
</template>

<style scoped>
.narrow {
  max-width: 46rem;
}
form {
  display: grid;
  gap: 1.25rem;
}
.two {
  display: grid;
  grid-template-columns: 1fr 1.6fr;
  gap: 1.25rem;
}
@media (max-width: 47rem) {
  .two {
    grid-template-columns: 1fr;
  }
}
</style>
