<script setup lang="ts">
import { moment } from '../format'
import type { Freshness } from '../types'

defineProps<{ freshness: Freshness }>()
</script>

<template>
  <p v-if="!freshness.current" class="notice" role="status">
    <template v-if="freshness.asOf">
      <strong>Our order system is not answering. You see your orders as of {{ moment(freshness.asOf) }}.</strong>
      This page updates by itself once the system is back. You can report a problem as usual.
    </template>
    <template v-else>
      <strong>Your orders have not arrived here yet.</strong>
      They will appear by themselves once our order system answers. You can report a problem as usual.
    </template>
  </p>
</template>
