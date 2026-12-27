<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { api, ApiError, newKey } from '../api'
import StatusMark from '../components/StatusMark.vue'
import { categoryNames, moment, statusNames } from '../format'
import type { Colleague, Status, SupportEntry, SupportView } from '../types'

const props = defineProps<{ number: string }>()
const url = `/api/support/requests/${props.number}`

const request = ref<SupportView | null>(null)
const colleagues = ref<Colleague[]>([])
const error = ref<string | null>(null)
const status = ref<Status>('new')
const assigneeId = ref<number | null>(null)
const text = ref('')
const internal = ref(false)
const busy = ref(false)
const problem = ref<ApiError | null>(null)
const saved = ref(false)
let key = newKey()

/** Set while somebody else's change stands between the form and saving it. */
const newer = ref<SupportView | null>(null)
const missed = computed<SupportEntry[]>(() => newer.value?.entries.filter((e) => e.version > request.value!.version) ?? [])
const nameOf = (id: number | null) => colleagues.value.find((c) => c.id === id)?.name ?? 'Nobody'

function show(view: SupportView) {
  request.value = view
  status.value = view.status
  assigneeId.value = view.assigneeId
}

onMounted(async () => {
  try {
    const [view, people] = await Promise.all([api<SupportView>('GET', url), api<Colleague[]>('GET', '/api/support/colleagues')])
    colleagues.value = people
    show(view)
  } catch (e) {
    error.value = e instanceof ApiError ? e.message : 'Something went wrong. Reload the page.'
  }
})

async function save() {
  busy.value = true
  problem.value = null
  saved.value = false
  try {
    const next = await api<SupportView>(
      'POST',
      `${url}/updates`,
      { status: status.value, assigneeId: assigneeId.value, text: text.value || null, internal: internal.value },
      { key, version: request.value!.version },
    )
    show(next)
    text.value = ''
    internal.value = false
    key = newKey()
    saved.value = true
  } catch (e) {
    if (e instanceof ApiError && e.current) newer.value = e.current
    else problem.value = e instanceof ApiError ? e : new ApiError(0, 'failed', 'Something went wrong. Try again.')
  } finally {
    busy.value = false
  }
}

function takeTheirs() {
  show(newer.value!)
  newer.value = null
}

async function saveMineOnTop() {
  request.value = newer.value
  newer.value = null
  await save()
}

function describe(e: SupportEntry): string {
  const parts: string[] = []
  if (e.newStatus) parts.push(`set the status to “${statusNames[e.newStatus]}”`)
  if (e.newAssignee !== e.oldAssignee) parts.push(e.newAssignee === e.author ? 'took it' : e.newAssignee ? `gave it to ${e.newAssignee}` : 'left it to nobody')
  if (e.kind === 'note') parts.push('wrote a note')
  if (e.kind === 'message') parts.push(e.fromSupport ? 'wrote to the customer' : 'replied')
  return parts.join(', ')
}
</script>

<template>
  <div class="page">
    <p class="back"><router-link to="/support">All requests</router-link></p>
    <p v-if="error" class="notice bad" role="alert">{{ error }}</p>
    <template v-if="request">
      <div>
        <h1>{{ request.subject }}</h1>
        <p class="muted">
          Request {{ request.number }} from {{ request.company }}, {{ categoryNames[request.category] }}<template v-if="request.orderNo">, <router-link :to="`/orders/${request.orderNo}`">order {{ request.orderNo }}</router-link><template v-if="request.itemNo"> item {{ request.itemNo }}</template></template>
        </p>
      </div>
      <div class="desk">
        <ol class="talk">
          <li>
            <p class="by"><strong>{{ request.reportedBy }}</strong> <span class="muted">{{ moment(request.createdAt) }}</span></p>
            <p class="pre">{{ request.description }}</p>
          </li>
          <li v-for="e in request.entries" :key="e.version" :class="[e.kind, { support: e.fromSupport }]">
            <p class="by"><strong>{{ e.author }}</strong> <span class="muted">{{ describe(e) }}, {{ moment(e.at) }}</span></p>
            <p v-if="e.body" class="pre">{{ e.body }}</p>
          </li>
        </ol>

        <form class="sheet work" @submit.prevent="save">
          <div v-if="newer" class="clash" role="alert">
            <h2>This request changed while you had it open</h2>
            <ul>
              <li v-for="e in missed" :key="e.version">
                <strong>{{ e.author }}</strong> {{ describe(e) }}, {{ moment(e.at) }}
                <blockquote v-if="e.body" class="pre">{{ e.body }}</blockquote>
              </li>
            </ul>
            <table>
              <thead><tr><th></th><th>Now</th><th>Yours</th></tr></thead>
              <tbody>
                <tr :class="{ differs: newer.status !== status }"><th>Status</th><td>{{ statusNames[newer.status] }}</td><td>{{ statusNames[status] }}</td></tr>
                <tr :class="{ differs: newer.assigneeId !== assigneeId }"><th>Assigned to</th><td>{{ nameOf(newer.assigneeId) }}</td><td>{{ nameOf(assigneeId) }}</td></tr>
              </tbody>
            </table>
            <p>Nothing of yours was saved yet.<template v-if="text.trim()"> Your text, not sent:</template></p>
            <blockquote v-if="text.trim()" class="pre mine">{{ text }}</blockquote>
            <p class="choice">
              <button type="button" class="primary" @click="takeTheirs">Take the current state, keep my text</button>
              <button type="button" @click="saveMineOnTop">Save mine on top</button>
            </p>
          </div>
          <template v-else>
            <p><StatusMark :status="request.status" /></p>
            <div class="field">
              <label for="status">Status</label>
              <select id="status" v-model="status">
                <option v-for="(name, value) in statusNames" :key="value" :value="value" :disabled="value === 'new' && request.status !== 'new'">{{ name }}</option>
              </select>
              <span v-if="problem?.field === 'status'" class="wrong" role="alert">{{ problem.message }}</span>
            </div>
            <div class="field">
              <label for="assignee">Assigned to</label>
              <select id="assignee" v-model="assigneeId">
                <option :value="null">Nobody</option>
                <option v-for="c in colleagues" :key="c.id" :value="c.id">{{ c.name }}{{ c.me ? ' (you)' : '' }}</option>
              </select>
              <span v-if="problem?.field === 'assigneeId'" class="wrong" role="alert">{{ problem.message }}</span>
            </div>
            <div class="field" :class="{ private: internal }">
              <label for="text">{{ internal ? 'Note for support only' : 'Message to the customer' }}</label>
              <textarea id="text" v-model="text" maxlength="4000" rows="6" :aria-invalid="problem?.field === 'text'"></textarea>
              <span v-if="problem?.field === 'text'" class="wrong" role="alert">{{ problem.message }}</span>
            </div>
            <label class="check"><input v-model="internal" type="checkbox" /> Keep this text inside support</label>
            <p v-if="problem && !problem.field" class="late" role="alert">{{ problem.message }}</p>
            <button class="primary" :disabled="busy">{{ text.trim() && !internal ? 'Save and send to customer' : 'Save' }}</button>
            <p v-if="saved" class="muted" role="status">Saved.</p>
          </template>
        </form>
      </div>
    </template>
  </div>
</template>

<style scoped>
.desk {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 24rem;
  gap: 2rem;
  align-items: start;
}
.work {
  padding: 1.25rem;
  display: grid;
  gap: 1.1rem;
}
.private textarea {
  background: var(--wait-tint);
  border-color: var(--wait);
}
.check {
  font-weight: 400;
}
.clash {
  display: grid;
  gap: 0.9rem;
  border-left: 4px solid var(--late);
  margin: -1.25rem;
  padding: 1.25rem;
  background: var(--late-tint);
}
.clash ul {
  list-style: none;
  display: grid;
  gap: 0.6rem;
}
blockquote {
  margin: 0.25rem 0 0;
  padding-left: 0.75rem;
  border-left: 2px solid var(--late);
}
.clash th,
.clash td {
  padding: 0.3rem 0.5rem 0.3rem 0;
  border-color: #e6c5bc;
}
.mine {
  border-color: var(--ink);
}
.clash tr:last-child th {
  border-bottom: 0;
}
.clash tbody th {
  white-space: nowrap;
}
.differs td {
  font-weight: 620;
}
.choice {
  display: grid;
  gap: 0.5rem;
}
@media (max-width: 60rem) {
  .desk {
    grid-template-columns: minmax(0, 1fr);
  }
}
</style>
