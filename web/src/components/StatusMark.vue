<script setup lang="ts">
import { statusForCustomer, statusNames } from '../format'
import type { Status } from '../types'

defineProps<{ status: Status; forCustomer?: boolean }>()
</script>

<template>
  <span class="status" :class="status">{{ (forCustomer ? statusForCustomer : statusNames)[status] }}</span>
</template>
