<script setup lang="ts">
import { computed } from 'vue'
import { day, dayNumber, isMoving } from '../format'
import { position, type Scale } from '../rail'
import type { Progress } from '../types'

const props = defineProps<{ progress: Progress; scale: Scale }>()

/** Where the carriage stands: on the day the goods left, else on the promised day, else on the day that was asked for. */
const stop = computed(() => {
  const p = props.progress
  return isMoving(p.stage) ? (p.expectedOn ?? p.requestedOn) : (p.shippedOn ?? p.expectedOn ?? p.requestedOn)
})
const promised = computed(() => props.progress.expectedOn !== null || !isMoving(props.progress.stage))
const at = computed(() => (stop.value ? position(stop.value, props.scale) : null))
const asked = computed(() => (props.progress.requestedOn ? position(props.progress.requestedOn, props.scale) : null))
const beyond = computed(() => stop.value !== null && dayNumber(stop.value) < props.scale.from)
const slip = computed(() => {
  const p = props.progress
  if (!p.late || at.value === null || asked.value === null) return null
  const end = Math.max(at.value, position(props.scale.today, props.scale) * Number(dayNumber(stop.value!) < props.scale.today))
  return end > asked.value ? { left: `${asked.value}%`, width: `${end - asked.value}%` } : null
})
const words = computed(() => {
  const p = props.progress
  return `Asked for ${day(p.requestedOn)}, ${promised.value ? 'planned or sent' : 'no date confirmed, shown at'} ${day(stop.value)}`
})
</script>

<template>
  <div class="track" :class="[progress.stage, { late: progress.late }]" role="img" :aria-label="words" :title="words">
    <div class="rail"></div>
    <div class="now" :style="{ left: `${position(scale.today, scale)}%` }"></div>
    <div v-if="slip" class="slip" :style="slip"></div>
    <div v-if="asked !== null" class="asked" :style="{ left: `${asked}%` }"></div>
    <div v-if="at !== null && progress.stage !== 'cancelled'" class="carriage" :class="{ open: !promised, beyond }" :style="{ left: `${at}%` }"></div>
  </div>
</template>

<style scoped>
.track {
  position: relative;
  height: 2.5rem;
}
.rail {
  position: absolute;
  inset: auto 0 0.55rem 0;
  height: 3px;
  background: var(--rail);
}
.now {
  position: absolute;
  inset-block: -50rem;
  width: 0;
  border-left: 1px solid var(--ink);
}
.asked {
  position: absolute;
  bottom: 0.2rem;
  height: 0.95rem;
  width: 2px;
  margin-left: -1px;
  background: var(--ink);
}
.slip {
  position: absolute;
  bottom: 0.55rem;
  height: 3px;
  background: var(--late);
}
.carriage {
  position: absolute;
  bottom: calc(0.55rem + 3px);
  width: 1.35rem;
  height: 0.8rem;
  margin-left: -0.675rem;
  background: var(--face);
  border: 2px solid var(--cap);
}
.late .carriage {
  border-color: var(--late);
}
.carriage.open {
  border-style: dashed;
  border-color: var(--steel);
}
.late .carriage.open {
  border-color: var(--late);
}
.inPreparation .carriage,
.partlyShipped .carriage {
  background: linear-gradient(90deg, var(--cap) 50%, var(--face) 50%);
}
.late.inPreparation .carriage,
.late.partlyShipped .carriage {
  background: linear-gradient(90deg, var(--late) 50%, var(--face) 50%);
}
.shipped .carriage,
.delivered .carriage {
  background: var(--cap);
}
.carriage.beyond {
  opacity: 0.45;
}
</style>
