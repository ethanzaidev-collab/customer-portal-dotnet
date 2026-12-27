<script setup lang="ts">
import { computed } from 'vue'
import { position, ticks, type Scale } from '../rail'

const props = defineProps<{ scale: Scale }>()
const marks = computed(() => ticks(props.scale))
</script>

<template>
  <div class="scale" aria-hidden="true">
    <template v-for="tick in marks" :key="tick.at">
      <i :class="{ long: tick.label !== null }" :style="{ left: `${position(tick.at, scale)}%` }"></i>
      <span v-if="tick.label" :style="{ left: `${position(tick.at, scale)}%` }">{{ tick.label }}</span>
    </template>
    <b :style="{ left: `${position(scale.today, scale)}%` }">Today</b>
  </div>
</template>

<style scoped>
.scale {
  position: relative;
  height: 2.1rem;
  font-size: 0.85rem;
  color: var(--steel);
  font-weight: 400;
}
i {
  position: absolute;
  bottom: 0;
  height: 0.35rem;
  width: 1px;
  background: var(--rail);
}
i.long {
  height: 0.65rem;
  background: var(--steel);
}
span,
b {
  position: absolute;
  top: 0;
  transform: translateX(-50%);
  white-space: nowrap;
}
b {
  background: var(--ink);
  color: #fff;
  font-weight: 560;
  padding: 0 0.4rem;
  line-height: 1.35;
}
</style>
