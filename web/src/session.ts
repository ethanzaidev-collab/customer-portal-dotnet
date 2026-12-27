import { ref } from 'vue'
import { api } from './api'
import type { Session } from './types'

export const session = ref<Session | null>(null)

export async function loadSession() {
  session.value = await api<Session | null>('GET', '/api/session')
}

export async function signIn(email: string, password: string) {
  session.value = await api<Session>('POST', '/api/session', { email, password })
}

export async function signOut() {
  await api('DELETE', '/api/session')
  session.value = null
}
