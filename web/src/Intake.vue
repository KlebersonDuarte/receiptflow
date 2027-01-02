<script setup lang="ts">
import { computed, onMounted, onUnmounted, reactive, ref, watch } from 'vue'
import Upload from './Upload.vue'
import type { Session } from './session'

const props = defineProps<{ session: Session, upload: boolean }>()
const emit = defineEmits<{ history: [], expired: [] }>()
const states = { queued: 'Queued', processing: 'Processing', retryScheduled: 'Retry scheduled',
  failed: 'Failed', needsReview: 'File validated', investigationRequired: 'Investigation required', confirmed: 'Confirmed' }
const reasons: Record<string, string> = {
  corrupt: 'Incomplete or damaged file.', encrypted: 'Password-protected PDF.',
  unsafe: 'Embedded actions or links detected.', tooManyPages: 'More than two pages.',
  pixelLimit: 'Page exceeds 25 million pixels.', unsupported: 'Unsupported document format.',
  memoryLimit: 'Document exceeded the memory limit.', parserTimeout: 'Validation exceeded 30 seconds.',
  temporary: 'Validation service unavailable.', validated: 'File checks passed. Extraction is not available yet.',
}
type Tracking = { receiptId: string, state: keyof typeof states, acceptedAt: string, sourceExpiresAt: string }
type Detail = { tracking: Tracking, job: { code?: string, attempts: number }, deleteImpact: { stopsWork: boolean } }
type History = { items: { tracking: Tracking }[], count: number, nextCursor?: string }
const limit = 10
const initial = { from: '', to: '', state: '', merchant: '', category: '', includeUndated: true }
const filters = reactive({ ...initial })
const history = ref<History>()
const pages = ref<string[]>([])
const updated = ref('')
const stale = ref(false)
const note = ref('')
const dialog = ref<HTMLDialogElement>()
const detail = ref<Detail>()
const removing = ref(false)
let version = ''
let sequence = 0
let timer: number
let disposed = false
let pending = false
const applied = ref({ ...initial })
const filtered = computed(() => Object.keys(initial).some(key =>
  applied.value[key as keyof typeof initial] !== initial[key as keyof typeof initial]))

function accepted(id: string, reused: boolean) {
  note.value = (reused ? 'Already received · ' : 'Upload accepted · ') + id
  Object.assign(filters, initial)
  applied.value = { ...initial }
  pages.value = []
  emit('history')
}

async function refresh(force = false) {
  if (disposed || props.upload || document.hidden || (pending && !force)) return
  const current = ++sequence
  pending = true
  try {
    const body = Object.fromEntries(Object.entries(applied.value).filter(([, value]) => value !== ''))
    const result = await props.session.receipts('/search', {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ ...body, limit, cursor: pages.value.at(-1) }),
    })
    if (current !== sequence) return
    if (result.status === 401) return emit('expired')
    if (result.status === 409) {
      pages.value = []
      note.value = 'History changed. Refreshing the first page.'
      return
    }
    if (!result.ok) throw new Error()
    const data: History = await result.json()
    if (current !== sequence) return
    history.value = data
    stale.value = false
    updated.value = new Date().toLocaleTimeString()
  } catch {
    if (current === sequence) stale.value = true
  } finally {
    if (current === sequence) pending = false
  }
}

function search(reset = false) {
  if (reset) Object.assign(filters, initial)
  if (filters.from && filters.to && filters.from > filters.to) {
    note.value = 'Choose an end date on or after the start date.'
    return
  }
  applied.value = { ...filters }
  note.value = ''
  pages.value = []
  void refresh(true)
}

function changePage(next: boolean) {
  if (next && history.value?.nextCursor) pages.value.push(history.value.nextCursor)
  else pages.value.pop()
  void refresh(true)
}

async function open(id: string) {
  try {
    const result = await props.session.receipts('/' + id)
    if (disposed) return
    if (result.status === 401) return emit('expired')
    if (!result.ok) throw new Error()
    detail.value = await result.json()
    version = result.headers.get('ETag') || ''
    removing.value = false
    dialog.value?.showModal()
  } catch { note.value = 'Could not open this receipt. Refresh the list and try again.' }
}

async function remove() {
  if (!detail.value || !version) return
  try {
    const result = await props.session.receipts('/' + detail.value.tracking.receiptId,
      { method: 'DELETE', headers: { 'If-Match': version } })
    if (disposed) return
    if (result.status === 401) return emit('expired')
    if (result.status === 412) note.value = 'This receipt changed. Check the details again before deleting.'
    else if (result.ok) note.value = 'Receipt deleted.'
    else throw new Error()
  } catch { note.value = 'Deletion not verified. Check the list before trying again.' }
  dialog.value?.close()
  pages.value = []
  void refresh(true)
}

function resume() { void refresh() }
function offline() { stale.value = true }
watch(() => props.upload, value => { if (!value) void refresh(true) })
onMounted(() => {
  resume()
  timer = window.setInterval(resume, 2000)
  document.addEventListener('visibilitychange', resume)
  window.addEventListener('online', resume)
  window.addEventListener('offline', offline)
})
onUnmounted(() => {
  disposed = true
  sequence++
  window.clearInterval(timer)
  document.removeEventListener('visibilitychange', resume)
  window.removeEventListener('online', resume)
  window.removeEventListener('offline', offline)
})
</script>

<template>
  <Upload v-if="upload" :session="session" @accepted="accepted" @expired="emit('expired')" @cancel="emit('history')" />
  <section v-else class="history">
    <p>Track uploads and review your purchases.</p>
    <div role="status">
      <p v-if="note" class="notice">{{ note }}</p>
      <p v-if="stale" class="warning">Disconnected. Showing the last known status.</p>
    </div>
    <form class="card filters" @submit.prevent="search()">
      <label>Merchant<input type="search" maxlength="240" v-model.trim="filters.merchant" placeholder="Search merchants"></label>
      <label>Category<input maxlength="80" v-model.trim="filters.category" placeholder="All categories"></label>
      <label>Status<select v-model="filters.state"><option value="">All statuses</option>
        <option v-for="(label, state) in states" :value="state" :key="state">{{ label }}</option></select></label>
      <label>From<input type="date" v-model="filters.from" max="9999-12-31"></label>
      <label>To<input type="date" v-model="filters.to" max="9999-12-31"></label>
      <label class="flex gap-2 items-center"><input type="checkbox" v-model="filters.includeUndated">Include undated</label>
      <div class="flex gap-4"><button class="outlined">Apply</button><button type="button" @click="search(true)">Reset</button></div>
    </form>
    <div class="flex flex-wrap items-center justify-between gap-2 text-sm">
      <p>{{ updated ? 'Last updated ' + updated : 'Waiting for history' }}</p>
      <button @click="refresh(true)">Refresh</button>
    </div>
    <div class="card" v-if="history">
      <div v-if="!history.count" class="text-center py-8">
        <h2>{{ filtered ? 'No matching receipts' : 'No receipts yet' }}</h2>
        <p>Use Add receipt to upload a synthetic purchase.</p>
      </div>
      <template v-else>
        <div class="line headings" aria-hidden="true"><span>Receipt</span><span>Purchase date</span><span>Status</span><span>Amount</span><span></span></div>
        <div class="line" v-for="{ tracking: row } in history.items" :key="row.receiptId">
          <div><strong>New upload</strong><p class="text-sm">{{ new Date(row.acceptedAt).toLocaleString() }}</p>
            <p class="reference">{{ row.receiptId }}</p></div>
          <p>Not yet known</p><span class="state" :class="row.state">{{ states[row.state] }}</span>
          <span aria-label="Amount unknown">—</span>
          <button @click="open(row.receiptId)">View details</button>
        </div>
        <div class="flex flex-wrap items-center justify-between gap-3 pt-5">
          <p>{{ history.count }} total · Page {{ pages.length + 1 }} of {{ Math.ceil(history.count / limit) }}</p>
          <div class="flex gap-5"><button :disabled="!pages.length" @click="changePage(false)">Previous</button>
            <button :disabled="!history.nextCursor" @click="changePage(true)">Next</button></div>
        </div>
      </template>
    </div>
    <dialog ref="dialog" class="card" aria-labelledby="details-title">
      <template v-if="detail">
        <h2 id="details-title">{{ removing ? 'Delete receipt?' : states[detail.tracking.state] }}</h2>
        <p class="reference">{{ detail.tracking.receiptId }}</p>
        <template v-if="removing">
          <p>Access ends immediately. No confirmed spending will be removed.</p>
          <p v-if="detail.deleteImpact.stopsWork">Pending work will stop.</p>
        </template>
        <template v-else>
          <p>{{ detail.job.code ? reasons[detail.job.code] : 'You can leave this page and track validation in Receipts.' }}</p>
          <p>Expires {{ new Date(detail.tracking.sourceExpiresAt).toLocaleString() }}</p>
          <p v-if="detail.tracking.state === 'failed'">Choose Add receipt to submit a replacement.</p>
        </template>
        <div class="flex justify-between flex-wrap gap-3 pt-5">
          <button @click="dialog?.close()">{{ removing ? 'Cancel' : 'Close' }}</button>
          <button class="danger" v-if="removing" @click="remove()">Delete permanently</button>
          <button class="danger" v-else @click="removing = true">Delete receipt</button>
        </div>
      </template>
    </dialog>
  </section>
</template>

<style>
.card { padding: clamp(16px, 2vw, 32px); border: 1px solid var(--line); border-radius: 16px; background: white;
  min-width: 0; overflow-wrap: anywhere }
.card h2 { font-size: 1.35rem; margin-bottom: 10px }
.card .primary { margin: 0 }
.card button:disabled { cursor: default }
.outlined { border: 1px solid #77968b; color: var(--pine); padding: 0 18px }
.history > p { margin-top: 8px }
.notice,.warning:not(:empty) { margin: 18px 0; padding: 14px; border-radius: 10px; overflow-wrap: anywhere }
.notice,.needsReview { background: #e2f3eb; color: var(--pine) }
.warning:not(:empty),.state.failed { color: #942c23; background: #fff1e9 }
.filters { display: flex; flex-wrap: wrap; align-items: end; gap: 14px; margin-top: 22px }
.filters label { font-size: .85rem; font-weight: 600; flex: 1 1 150px; min-width: 0 }
.filters input:not([type=checkbox]),.filters select { display: block; padding: 9px; width: 100%; margin-top: 6px;
  border: 1px solid #859a92; min-height: 46px; border-radius: 8px; font-weight: 400; font-size: 1rem }
.filters input[type=checkbox] { accent-color: var(--pine); width: 18px; height: 18px }
.filters label.flex { min-height: 46px }
.line { display: grid; grid-template-columns: minmax(140px,2fr) 1fr 1fr .6fr 110px; align-items: center; gap: 16px;
  padding: 18px 0; border-bottom: 1px solid var(--line); font-size: .92rem }
.headings { text-transform: uppercase; letter-spacing: .07em; font-weight: 600; font-size: .75rem; color: #516660 }
.reference { font: .8rem monospace; margin: 8px 0; overflow-wrap: anywhere }
.state { background: #eef2fc; color: #344c86; font-weight: 600; font-size: .82rem; padding: 6px 12px;
  border-radius: 20px; justify-self: start }
.state.needsReview { background: #e2f3eb; color: var(--pine) }
dialog.card { margin: auto; width: min(440px, 92vw); color: #142d29 }
dialog::backdrop { background: #142d2977 }
dialog p { margin: 12px 0 }
.danger { color: #942c23 }
@media(max-width: 1080px) {
  .line { grid-template-columns: minmax(0,1fr) auto; gap: 8px }
  .line > div { grid-column: span 2 }
  .line button { justify-self: end }
  .headings { display: none }
}
</style>
