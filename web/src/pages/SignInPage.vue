<script setup lang="ts">
import { onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { api, ApiError } from '../api'
import { signIn } from '../session'
import type { DemoAccount } from '../types'

const route = useRoute()
const router = useRouter()
const email = ref('')
const password = ref('')
const wrong = ref<string | null>(null)
const busy = ref(false)
const accounts = ref<DemoAccount[]>([])

onMounted(async () => {
  accounts.value = await api<DemoAccount[]>('GET', '/api/demo-accounts').catch(() => [])
})

async function enter() {
  busy.value = true
  wrong.value = null
  try {
    await signIn(email.value, password.value)
    const to = typeof route.query.to === 'string' && /^\/(?!\/)/.test(route.query.to) ? route.query.to : '/'
    await router.replace(to)
  } catch (e) {
    wrong.value = e instanceof ApiError ? e.message : 'Something went wrong. Try again.'
  } finally {
    busy.value = false
  }
}

function use(account: DemoAccount) {
  email.value = account.email
  password.value = account.password
  void enter()
}
</script>

<template>
  <div class="door">
    <section class="form">
      <h1>Torvane Linear customer portal</h1>
      <p>Your orders, when they will arrive, and a direct line to customer support.</p>
      <form @submit.prevent="enter">
        <div class="field">
          <label for="email">Email</label>
          <input id="email" v-model="email" type="email" autocomplete="username" required />
        </div>
        <div class="field">
          <label for="password">Password</label>
          <input id="password" v-model="password" type="password" autocomplete="current-password" required />
        </div>
        <p v-if="wrong" class="late" role="alert">{{ wrong }}</p>
        <button class="primary" :disabled="busy">Sign in</button>
      </form>
    </section>
    <section v-if="accounts.length" class="demo">
      <h2>This is a demo. Come in as</h2>
      <ul>
        <li v-for="a in accounts" :key="a.email">
          <button type="button" :disabled="busy" @click="use(a)">
            <strong>{{ a.name }}</strong>
            <span>{{ a.belongs }}</span>
          </button>
        </li>
      </ul>
      <p class="muted">People, companies and orders are invented.</p>
    </section>
    <svg class="picture" viewBox="0 0 1200 60" preserveAspectRatio="xMidYMax slice" aria-hidden="true">
      <rect x="0" y="40" width="1200" height="8" />
      <rect x="250" y="12" width="96" height="28" />
      <rect x="720" y="12" width="96" height="28" />
    </svg>
  </div>
</template>

<style scoped>
.door {
  max-width: 62rem;
  margin: 0 auto;
  padding: 12vh 1.5rem 3rem;
  display: grid;
  grid-template-columns: 1fr 1fr;
  gap: 2.5rem 5rem;
  align-items: start;
}
.form,
form {
  display: grid;
  gap: 1.1rem;
}
h1 {
  font-size: 2.1rem;
}
form {
  margin-top: 0.75rem;
  justify-items: start;
}
.field {
  width: 100%;
}
.demo {
  display: grid;
  gap: 0.8rem;
}
ul {
  list-style: none;
}
li button {
  width: 100%;
  text-align: left;
  display: flex;
  justify-content: space-between;
  gap: 1rem;
  border: 0;
  border-bottom: 1px solid var(--groove);
  border-radius: 0;
  background: none;
  padding: 0.6rem 0;
  font-weight: 400;
}
li button:hover {
  border-bottom-color: var(--ink);
}
li strong {
  color: var(--cap);
  font-weight: 560;
  white-space: nowrap;
}
li span {
  color: var(--steel);
  text-align: right;
}
.picture {
  grid-column: 1 / -1;
  width: 100%;
  height: 60px;
  fill: var(--rail);
}
@media (max-width: 47rem) {
  .door {
    grid-template-columns: 1fr;
    padding: 2rem 1rem;
  }
  h1 {
    font-size: 1.6rem;
  }
}
</style>
