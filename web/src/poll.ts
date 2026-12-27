import { onMounted, onUnmounted, ref, type Ref } from 'vue'
import { ApiError } from './api'

/** Loads something now and again every few seconds while the page is in view. */
export function usePoll<T>(load: () => Promise<T>, seconds = 10): { data: Ref<T | null>; error: Ref<string | null>; refresh: () => Promise<void> } {
  const data = ref<T | null>(null) as Ref<T | null>
  const error = ref<string | null>(null)
  let turn = 0

  async function refresh() {
    const mine = ++turn
    try {
      const next = await load()
      // A slow answer to an earlier question must not replace the answer to a later one.
      if (mine === turn) {
        data.value = next
        error.value = null
      }
    } catch (e) {
      if (mine === turn) error.value = e instanceof ApiError ? e.message : 'Something went wrong. Reload the page.'
    }
  }

  const tick = () => {
    if (!document.hidden) void refresh()
  }
  let timer = 0
  onMounted(() => {
    void refresh()
    timer = window.setInterval(tick, seconds * 1000)
    document.addEventListener('visibilitychange', tick)
  })
  onUnmounted(() => {
    turn++
    window.clearInterval(timer)
    document.removeEventListener('visibilitychange', tick)
  })
  return { data, error, refresh }
}
