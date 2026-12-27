import '@fontsource-variable/archivo/standard.css'
import './styles.css'
import { createApp } from 'vue'
import { createRouter, createWebHistory } from 'vue-router'
import App from './App.vue'
import { whenSignedOut } from './api'
import { loadSession, session } from './session'
import ErpPage from './pages/ErpPage.vue'
import NewRequestPage from './pages/NewRequestPage.vue'
import OrderPage from './pages/OrderPage.vue'
import OrdersPage from './pages/OrdersPage.vue'
import QueuePage from './pages/QueuePage.vue'
import RequestPage from './pages/RequestPage.vue'
import RequestsPage from './pages/RequestsPage.vue'
import SignInPage from './pages/SignInPage.vue'
import SupportRequestPage from './pages/SupportRequestPage.vue'

const router = createRouter({
  history: createWebHistory(),
  scrollBehavior: (_to, _from, saved) => saved ?? { top: 0 },
  routes: [
    { path: '/', redirect: () => home() },
    { path: '/sign-in', component: SignInPage },
    { path: '/orders', component: OrdersPage, meta: { for: 'customer' } },
    { path: '/orders/:orderNo', component: OrderPage, props: true, meta: { for: 'both' } },
    { path: '/requests', component: RequestsPage, meta: { for: 'customer' } },
    { path: '/requests/new', component: NewRequestPage, meta: { for: 'customer' } },
    { path: '/requests/:number(\\d+)', component: RequestPage, props: true, meta: { for: 'customer' } },
    { path: '/support', component: QueuePage, meta: { for: 'support' } },
    { path: '/support/requests/:number(\\d+)', component: SupportRequestPage, props: true, meta: { for: 'support' } },
    { path: '/support/erp', component: ErpPage, meta: { for: 'support' } },
    { path: '/:rest(.*)', redirect: () => home() },
  ],
})

function home() {
  return session.value?.role === 'support' ? '/support' : '/orders'
}

// Only saves a detour. Who may see what is decided by the server, with every request.
router.beforeEach((to) => {
  const wanted = to.meta.for
  if (wanted === undefined) return to.path === '/sign-in' && session.value ? home() : true
  if (!session.value) return { path: '/sign-in', query: to.fullPath === '/orders' ? {} : { to: to.fullPath } }
  return wanted === 'both' || wanted === session.value.role ? true : home()
})

whenSignedOut(() => {
  session.value = null
  void router.push({ path: '/sign-in', query: { to: router.currentRoute.value.fullPath } })
})

await loadSession().catch(() => {})
createApp(App).use(router).mount('#app')
