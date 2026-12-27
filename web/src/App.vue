<script setup lang="ts">
import { useRouter } from 'vue-router'
import { session, signOut } from './session'

const router = useRouter()

async function leave() {
  await signOut().catch(() => {})
  session.value = null
  await router.push('/sign-in')
}
</script>

<template>
  <header v-if="session" class="bar">
    <div class="inner">
      <router-link to="/" class="mark">
        <svg viewBox="0 0 44 20" width="44" height="20" aria-hidden="true">
          <rect x="0" y="14" width="44" height="3" />
          <rect x="13" y="3" width="16" height="11" />
        </svg>
        Torvane Linear
      </router-link>
      <nav aria-label="Main">
        <template v-if="session.role === 'customer'">
          <router-link to="/orders" :class="{ here: $route.path.startsWith('/orders') }">Orders</router-link>
          <router-link to="/requests" :class="{ here: $route.path.startsWith('/requests') }">Requests</router-link>
        </template>
        <template v-else>
          <router-link to="/support" :class="{ here: $route.path !== '/support/erp' }">Requests</router-link>
          <router-link to="/support/erp" :class="{ here: $route.path === '/support/erp' }">ERP connection</router-link>
        </template>
      </nav>
      <p class="who">
        {{ session.name }}<span>{{ session.company ?? 'Customer support' }}</span>
      </p>
      <button type="button" class="leave" @click="leave">Sign out</button>
    </div>
  </header>
  <main>
    <router-view />
  </main>
</template>

<style scoped>
.bar {
  background: var(--ink);
  color: #fff;
}
.inner {
  max-width: 75rem;
  margin: 0 auto;
  padding: 0 1.5rem;
  display: flex;
  align-items: center;
  gap: 1.75rem;
  min-height: 3.75rem;
}
.mark {
  color: #fff;
  text-decoration: none;
  font-weight: 640;
  font-stretch: 118%;
  display: flex;
  gap: 0.7rem;
  align-items: center;
  white-space: nowrap;
}
.mark svg {
  fill: #fff;
}
nav {
  display: flex;
  align-self: stretch;
  flex: 1;
}
nav a {
  color: #fff;
  text-decoration: none;
  display: flex;
  align-items: center;
  padding: 0 0.9rem;
  border-bottom: 3px solid transparent;
  border-top: 3px solid transparent;
}
nav a:hover {
  color: #fff;
  border-bottom-color: var(--steel);
}
nav a.here {
  border-bottom-color: #fff;
}
.who {
  text-align: right;
  line-height: 1.25;
}
.who span {
  display: block;
  color: #c3cfd5;
  font-size: 0.875rem;
}
.leave {
  background: none;
  border-color: #7e919b;
  color: #fff;
  white-space: nowrap;
}
.leave:hover {
  border-color: #fff;
  color: #fff;
}
.bar :focus-visible {
  outline-color: #fff;
}
@media (max-width: 47rem) {
  .inner {
    flex-wrap: wrap;
    gap: 0 0.75rem;
    padding: 0.5rem 1rem 0;
  }
  nav {
    order: 5;
    margin-left: -0.9rem;
  }
  nav a {
    padding-block: 0.5rem;
  }
  .who {
    order: 6;
    font-size: 0.875rem;
  }
  .who span {
    font-size: inherit;
  }
  .leave {
    padding: 0.3rem 0.6rem;
    margin-left: auto;
  }
}
</style>
