<script setup lang="ts">
import { ref } from 'vue'
import type { Session } from './session'
import Icon from './Icon.vue'

const props = defineProps<{ session: Session }>()
const emit = defineEmits<{ cancel: [], accepted: [id: string, reused: boolean], expired: [] }>()
const file = ref<File>()
const picker = ref<HTMLInputElement>()
const message = ref('')
const busy = ref(false)
const dragging = ref(false)

function choose(files?: FileList | null) {
  if (busy.value) return
  dragging.value = false
  message.value = ''
  file.value = undefined
  const next = files?.[0]
  if (next) {
    if (files?.length !== 1) message.value = 'Choose just one receipt.'
    else if (!['image/jpeg', 'image/png', 'application/pdf'].includes(next.type)) message.value = 'Choose a JPEG, PNG or PDF.'
    else if (!next.size || next.size > 4000000) message.value = 'Choose a file between 1 and 4,000,000 bytes.'
    else file.value = next
  }
  if (picker.value) picker.value.value = ''
}

async function submit() {
  if (busy.value || !file.value) return
  busy.value = true
  message.value = ''
  try {
    const response = await props.session.receipts('', { method: 'POST', body: file.value })
    if (response.status === 401) return emit('expired')
    if ([400, 413, 415, 422].includes(response.status)) {
      message.value = 'This file does not match the accepted formats or size. Replace it and try again.'
      return
    }
    if (!response.ok) throw new Error()
    emit('accepted', (await response.json()).receiptId, response.status === 200)
  } catch {
    message.value = 'Upload not verified. Check Receipts or retry the same file safely.'
  } finally {
    busy.value = false
  }
}
</script>

<template>
  <div class="upload-grid">
    <section class="card">
      <h2>Choose a file</h2>
      <p>Use a synthetic receipt for one Brazilian purchase in BRL.</p>
      <div class="drop" :class="{ dragging }" @dragover.prevent="dragging = true"
        @dragleave="dragging = false" @drop.prevent="choose($event.dataTransfer?.files)">
        <Icon name="receipts" />
        <input hidden type="file" accept="image/jpeg,image/png,application/pdf" ref="picker" @change="choose(picker?.files)">
        <strong>{{ file?.name || 'Drop a receipt here' }}</strong>
        <p v-if="file">{{ file.type }} · {{ file.size.toLocaleString('en-US') }} bytes</p>
        <p v-else>JPEG, PNG or PDF · Up to 4 MB and 2 pages</p>
        <div class="flex flex-wrap justify-center gap-4">
          <button class="outlined" :disabled="busy" @click="picker?.click()">{{ file ? 'Replace' : 'Choose file' }}</button>
          <button v-if="file" :disabled="busy" @click="choose()">Clear</button>
        </div>
      </div>
      <div class="flex gap-3"><Icon name="shield" class="shrink-0" /><div><strong>Synthetic data only</strong>
        <p>Keep personal details and real financial records out of this demo.</p></div></div>
      <p role="alert" class="warning">{{ message }}</p>
      <div class="flex justify-end flex-wrap gap-5">
        <button :disabled="busy" @click="emit('cancel')">Cancel</button>
        <button class="primary" :disabled="!file || busy" @click="submit">{{ busy ? 'Uploading…' : 'Upload receipt' }}</button>
      </div>
    </section>
    <section class="card">
      <h2>What happens next</h2>
      <ol>
        <li><strong>Check the file</strong><p>Track validation in Receipts, even if you leave this page.</p></li>
        <li><strong>Review the details</strong><p>Extraction and review are coming in a later release.</p></li>
        <li><strong>Confirm the purchase</strong><p>Only confirmed purchases will count toward spending.</p></li>
      </ol>
      <strong>How long files stay</strong>
      <p>Original files and unconfirmed receipts expire after 24 hours.</p>
    </section>
  </div>
</template>

<style scoped>
.upload-grid { display: grid; grid-template-columns: 1.8fr 1fr; gap: 24px; margin-top: 26px }
.drop { display: grid; justify-items: center; text-align: center; gap: 12px; border-radius: 14px;
  background: #f5faf7; border: 2px dashed #80a99a; margin: 26px 0; padding: 44px 12px; overflow-wrap: anywhere }
.dragging { background: #d8f3e5 }
.drop svg { width: 38px; height: 38px; color: var(--pine) }
ol { counter-reset: steps; margin-bottom: 20px; border-bottom: 1px solid var(--line) }
li { position: relative; padding-left: 46px; margin: 22px 0; counter-increment: steps }
li::before { content: counter(steps); position: absolute; left: 0; background: #e2f3eb; color: var(--pine);
  width: 32px; line-height: 32px; border-radius: 50%; text-align: center; font-weight: bold }
@media(max-width: 1050px) { .upload-grid { grid-template-columns: 100% } }
</style>
