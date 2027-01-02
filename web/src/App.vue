<script setup lang="ts">
import { nextTick, onMounted, onUnmounted, ref } from 'vue'
import Icon from './Icon.vue'
import Brand from './Brand.vue'
import ReceiptArt from './ReceiptArt.vue'
import { SessionEnded, startSession, type Owner } from './session'
import Intake from './Intake.vue'

const sections = [
  { name: 'Overview', icon: 'overview', title: 'No confirmed spending', detail: 'Confirmed purchases will appear here, grouped by date and category.' },
  { name: 'Receipts', icon: 'receipts', title: '', detail: '' },
  { name: 'Reports', icon: 'reports', title: 'No purchases to report', detail: 'Monthly totals and CSV exports will be available after purchase confirmation is added.' },
  { name: 'Category rules', icon: 'rules', title: 'No category rules yet', detail: 'Merchant and phrase rules will suggest categories for new receipts.' },
] as const
const owner = ref<Owner>()
const selected = ref(0)
const notice = ref('')
const busy = ref(false)
const heading = ref<HTMLElement>()
let active: Awaited<ReturnType<typeof startSession>> | undefined
let timeout: number | undefined
let generation = 0

function navigate(index: number) {
  selected.value = index
  nextTick(() => heading.value?.focus())
}

function clearSession(message = '') {
  generation++
  const previous = active
  active = undefined
  window.clearTimeout(timeout)
  owner.value = undefined
  selected.value = 0
  busy.value = false
  notice.value = message
  void previous?.close().catch(() => {})
  nextTick(() => heading.value?.focus())
}

async function signIn(alias: Owner) {
  const request = ++generation
  busy.value = true
  notice.value = ''
  try {
    const session = await startSession(alias)
    if (request !== generation) return void session.close().catch(() => {})
    active = session
    owner.value = alias
    timeout = window.setTimeout(expire, Math.max(0, session.expiresAt - Date.now()))
    navigate(0)
  } catch {
    if (request === generation) notice.value = 'Could not open this workspace. Check the local services and try again.'
  } finally {
    if (request === generation) busy.value = false
  }
}

function expire() { clearSession('Session ended. Choose a profile to sign in again.') }
function leave() { clearSession() }
function refresh() {
  const session = active
  if (!session || document.hidden) return
  if (Date.now() >= session.expiresAt) return expire()
  void session.verify().catch(error => { if (session === active && error instanceof SessionEnded) expire() })
}
onMounted(() => {
  window.addEventListener('pagehide', leave)
  document.addEventListener('visibilitychange', refresh)
})
onUnmounted(() => {
  window.removeEventListener('pagehide', leave)
  document.removeEventListener('visibilitychange', refresh)
  leave()
})
</script>

<template>
  <main v-if="!owner" class="welcome">
    <section class="intro">
      <Brand />
      <div class="chooser">
        <p class="eyebrow">Local demo</p>
        <h1 tabindex="-1" ref="heading">Choose a workspace</h1>
        <p>Explore separate accounts with synthetic data.</p>
        <button v-for="alias in (['A', 'B'] as const)" :key="alias"
          class="profile flex items-center gap-4" :disabled="busy" @click="signIn(alias)">
          <span aria-hidden="true">{{ alias }}</span> Owner {{ alias }} <Icon name="next" class="ml-auto" />
        </button>
        <p aria-live="polite">{{ notice }}</p>
      </div>
      <p class="flex items-center gap-2 text-sm"><Icon name="shield" /> Local access only · No real receipts</p>
    </section>
    <section class="sample">
      <ReceiptArt />
      <h2>Every total has a source.</h2>
      <p>Follow a purchase from the printed line to the monthly report.</p>
    </section>
  </main>
  <div v-else class="shell">
    <a class="skip" href="#content">Skip to content</a>
    <aside>
      <Brand />
      <button class="add" @click="navigate(4)"><span aria-hidden="true">＋</span> Add receipt</button>
      <nav aria-label="Workspace">
        <button v-for="(item,index) in sections" :key="item.name"
          :aria-current="selected === index ? 'page' : undefined" @click="navigate(index)">
          <Icon :name="item.icon" /> {{ item.name }}
        </button>
      </nav>
      <div class="account">
        <strong>Owner {{ owner }}</strong>
        <p class="text-sm">Synthetic data</p>
        <button @click="leave"><Icon name="exit" /> Sign out</button>
      </div>
    </aside>
    <main id="content">
      <h1 ref="heading" tabindex="-1">{{ selected === 4 ? 'Add a receipt' : sections[selected].name }}</h1>
      <Intake v-if="active && (selected === 1 || selected === 4)" :session="active"
        :upload="selected === 4" @history="navigate(1)" @expired="expire" />
      <div v-else class="empty">
        <ReceiptArt />
        <h2>{{ sections[selected].title }}</h2>
        <p>{{ sections[selected].detail }}</p>
        <button v-if="selected === 0" class="primary" @click="navigate(1)">View receipts <Icon name="next" /></button>
      </div>
    </main>
  </div>
</template>
