<script setup lang="ts">
const paths = {
  overview: 'M3 3h7v10H3z M14 3h7v6h-7z M3 17h7v4H3z M14 13h7v8h-7z',
  receipts: 'M5 3l3 2 4-2 4 2 3-2v18l-3-2-4 2-4-2-3 2z M9 9h6M9 13h4',
  reports: 'M4 20h16 M6 16V9m6 7V4m6 12v-5',
  rules: 'M3 6h9m4 0h5M3 12h3m4 0h11M3 18h10m4 0h4 M12 4h4v4h-4z M6 10h4v4H6z M13 16h4v4h-4z',
  next: 'M4 12h16m-7-7 7 7-7 7',
  shield: 'M12 2l8 3v6q0 7-8 11-8-4-8-11V5zM8 11l3 3 5-5',
  exit: 'M10 4H4v16h6 M9 12h12m-5-5 5 5-5 5',
}
defineProps<{ name: keyof typeof paths }>()
</script>

<template>
  <svg width="20" height="20" viewBox="0 0 24 24" aria-hidden="true" fill="none"
       stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round">
    <path :d="paths[name]" />
  </svg>
</template>
