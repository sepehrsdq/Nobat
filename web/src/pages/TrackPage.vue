<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute } from 'vue-router'
import BrandMark from '../components/BrandMark.vue'
import SlotField from '../components/SlotField.vue'
import { ApiError, apiFetch } from '../lib/api'
import { formatMinutes, formatToman, toPersianDigits } from '../lib/format'

interface TrackedAppointment {
  code: string
  clinicName: string
  clinicSlug: string
  patientName: string
  serviceName: string
  staffName: string
  startUtc: string
  endUtc: string
  durationMinutes: number
  priceRial: number
  status: string
  cancellationReason: string | null
}

const route = useRoute()
const slug = String(route.params.slug ?? '')

const code = ref('')
const phone = ref('')
const loading = ref(false)
const error = ref('')
const appointment = ref<TrackedAppointment | null>(null)

const isActive = computed(() => appointment.value?.status === 'Booked')
const isCancelled = computed(() => appointment.value?.status === 'Cancelled')

function timeLabel(instant: string): string {
  const formatted = new Intl.DateTimeFormat('fa-IR', {
    hour: '2-digit',
    minute: '2-digit',
    timeZone: 'Asia/Tehran',
  }).format(new Date(instant))

  return toPersianDigits(formatted)
}

function dayLabel(instant: string): string {
  const date = new Date(instant)
  const parts = new Intl.DateTimeFormat('fa-IR', {
    weekday: 'long',
    day: 'numeric',
    month: 'long',
    year: 'numeric',
    timeZone: 'Asia/Tehran',
  }).formatToParts(date)

  const pick = (type: Intl.DateTimeFormatPartTypes) =>
    parts.find((part) => part.type === type)?.value ?? ''

  return `${pick('weekday')} ${pick('day')} ${pick('month')} ${pick('year')}`
}

function statusLabel(status: string): string {
  switch (status) {
    case 'Booked':
      return 'رزرو شده'
    case 'Cancelled':
      return 'لغو شده'
    case 'Completed':
      return 'انجام شده'
    case 'NoShow':
      return 'غیبت'
    default:
      return status
  }
}

function normalizePhone(input: string): string {
  return input.replace(/[۰-۹]/g, (digit) => String('۰۱۲۳۴۵۶۷۸۹'.indexOf(digit)))
    .replace(/[^\d]/g, '')
}

async function lookup() {
  error.value = ''
  appointment.value = null

  if (code.value.trim().length === 0 || phone.value.trim().length === 0) {
    error.value = 'کد پیگیری و شمارهٔ موبایل را وارد کنید.'
    return
  }

  loading.value = true

  try {
    appointment.value = await apiFetch<TrackedAppointment>(`/api/public/${slug}/track`, {
      method: 'POST',
      body: JSON.stringify({
        code: code.value.trim().toLowerCase(),
        phone: normalizePhone(phone.value),
      }),
    })
  } catch (problem) {
    error.value = problem instanceof ApiError ? problem.message : 'جست‌وجو ناموفق بود.'
  } finally {
    loading.value = false
  }
}

function startOver() {
  appointment.value = null
  code.value = ''
  phone.value = ''
  error.value = ''
}

onMounted(() => {
  // /b/{slug}/t/{code} lands here from the ticket's "پیگیری نوبت" link.
  const prefill = typeof route.query.code === 'string' ? route.query.code : ''
  if (prefill) {
    code.value = prefill
  }
})
</script>

<template>
  <div class="track">
    <header class="track__bar">
      <div class="track__inner">
        <span class="track__brand">
          <BrandMark :size="24" />
          <span>نوبت</span>
        </span>
        <span v-if="appointment" class="track__clinic">{{ appointment.clinicName }}</span>
        <span class="track__tag">پیگیری نوبت</span>
      </div>
    </header>

    <main class="track__main">
      <template v-if="appointment">
        <article class="ticket">
          <div class="ticket__body">
            <span
              class="ticket__mark"
              :class="isActive ? 'ticket__mark--ok' : 'ticket__mark--off'"
              aria-hidden="true"
            >
              {{ isCancelled ? '×' : '✓' }}
            </span>

            <p class="eyebrow">{{ statusLabel(appointment.status) }}</p>
            <h1 class="ticket__name">{{ appointment.patientName }}</h1>

            <p class="ticket__when" :class="{ 'ticket__when--striked': isCancelled }">
              {{ dayLabel(appointment.startUtc) }} · ساعت {{ timeLabel(appointment.startUtc) }}
            </p>

            <p v-if="appointment.cancellationReason" class="ticket__reason">
              دلیل لغو: {{ appointment.cancellationReason }}
            </p>

            <dl class="ticket__rows">
              <div><dt>مطب</dt><dd>{{ appointment.clinicName }}</dd></div>
              <div><dt>خدمت</dt><dd>{{ appointment.serviceName }}</dd></div>
              <div><dt>پزشک</dt><dd>{{ appointment.staffName }}</dd></div>
              <div><dt>مدت</dt><dd>{{ formatMinutes(appointment.durationMinutes) }}</dd></div>
              <div><dt>هزینه</dt><dd>{{ formatToman(appointment.priceRial) }}</dd></div>
            </dl>
          </div>

          <div class="ticket__stub">
            <p class="ticket__code-label">کد پیگیری</p>
            <p class="ticket__code" dir="ltr">{{ appointment.code }}</p>
            <p class="ticket__hint">
              {{ isCancelled
                ? 'این نوبت لغو شده است. برای نوبت تازه دوباره وقت بگیرید.'
                : 'روز و ساعت مراجعه، همین است. تغییر آن با مطب هماهنگ می‌شود.' }}
            </p>
            <a
              class="btn btn--ghost btn--block"
              :href="`/b/${appointment.clinicSlug}`"
            >
              {{ isCancelled ? 'گرفتن نوبت تازه' : 'نوبت دیگر' }}
            </a>
            <button class="btn btn--quiet btn--block" type="button" @click="startOver">
              جست‌وجوی کد دیگر
            </button>
          </div>
        </article>
      </template>

      <template v-else>
        <section class="hero">
          <div class="hero__text">
            <p class="eyebrow eyebrow--inverse">نوبتت کجاست؟</p>
            <h1 class="display hero__title">پیگیری نوبت</h1>
            <p class="hero__copy">
              کد پیگیری که بعد از رزرو دیدید و شمارهٔ موبایلی که رزرو با آن ثبت شده را وارد کنید —
              جزئیات نوبت همین‌جا باز می‌شود.
            </p>
          </div>
          <div class="hero__art" aria-hidden="true">
            <SlotField :rows="3" :cols="8" tone="dark" />
          </div>
        </section>

        <form class="card lookup" novalidate @submit.prevent="lookup">
          <div class="field">
            <label class="field__label" for="track-code">کد پیگیری</label>
            <input
              id="track-code"
              v-model="code"
              class="field__control field__control--code"
              dir="ltr"
              maxlength="8"
              minlength="8"
              required
              autocomplete="off"
              spellcheck="false"
              placeholder="a1b2c3d4"
            />
            <p class="field__hint">همان هشت نویسه‌ای که بعد از رزرو دیدید (مثل <code dir="ltr">01a1fa02</code>).</p>
          </div>

          <div class="field">
            <label class="field__label" for="track-phone">شمارهٔ موبایل</label>
            <input
              id="track-phone"
              v-model="phone"
              class="field__control"
              dir="ltr"
              inputmode="tel"
              maxlength="11"
              required
              autocomplete="tel"
              placeholder="09121234567"
            />
            <p class="field__hint">همان شماره‌ای که هنگام رزرو دادید.</p>
          </div>

          <p v-if="error" class="form-error" role="alert">{{ error }}</p>

          <button class="btn btn--primary btn--block" type="submit" :disabled="loading">
            {{ loading ? 'در حال جست‌وجو…' : 'نمایش نوبت' }}
          </button>
        </form>

        <p class="track__note muted">
          کد بدون شماره کافی نیست؛ نوبت دیگران با این فرم پیدا نمی‌شود.
        </p>
      </template>
    </main>

    <footer class="track__footer">
      <BrandMark :size="18" />
      <span>نوبت — نوبت‌دهی آنلاین مطب</span>
    </footer>
  </div>
</template>

<style scoped>
.track {
  --track-width: 720px;
  min-height: 100vh;
  min-height: 100dvh;
  display: flex;
  flex-direction: column;
}

.track__bar {
  border-block-end: 1px solid var(--line);
  background: rgba(243, 239, 230, 0.8);
  backdrop-filter: blur(8px);
}

.track__inner {
  width: 100%;
  max-width: var(--track-width);
  margin-inline: auto;
  min-height: 58px;
  padding-inline: var(--space-4);
  display: flex;
  align-items: center;
  gap: var(--space-3);
}

.track__brand {
  display: inline-flex;
  align-items: center;
  gap: var(--space-2);
  font-weight: 700;
  color: var(--ink);
}

.track__clinic {
  font-size: 0.85rem;
  color: var(--ink-soft);
  border-inline-start: 1px solid var(--line-strong);
  padding-inline-start: var(--space-3);
}

.track__tag {
  margin-inline-start: auto;
  font-size: 0.72rem;
  letter-spacing: 0.12em;
  color: var(--brand);
}

.track__main {
  width: 100%;
  max-width: var(--track-width);
  margin-inline: auto;
  padding: var(--space-4);
  display: grid;
  gap: var(--space-4);
  flex: 1;
  align-content: start;
}

/* ---------- hero ---------- */

.hero {
  position: relative;
  overflow: hidden;
  display: grid;
  grid-template-columns: minmax(0, 1.3fr) minmax(0, 0.7fr);
  gap: var(--space-5);
  align-items: end;
  padding: clamp(var(--space-5), 4vw, var(--space-6));
  border-radius: var(--radius-card-lg);
  background:
    radial-gradient(620px 300px at 85% -20%, rgba(217, 138, 95, 0.18), transparent 60%),
    radial-gradient(520px 380px at 0% 120%, rgba(10, 91, 81, 0.55), transparent 70%),
    var(--brand-deep);
  color: var(--on-dark);
}

.hero__text {
  display: grid;
  gap: var(--space-3);
}

.hero__title {
  font-size: clamp(1.9rem, 4vw, 2.7rem);
  line-height: 1.14;
}

.hero__copy {
  max-width: 44ch;
  font-size: 0.9rem;
  line-height: 1.95;
  color: var(--on-dark-soft);
}

.hero__art {
  opacity: 0.85;
}

/* ---------- lookup form ---------- */

.lookup {
  display: grid;
  gap: var(--space-4);
  border-block-start: 3px solid var(--brand);
}

.field__control--code {
  max-width: 240px;
  letter-spacing: 0.2em;
  text-align: center;
  font-variant-numeric: tabular-nums;
  font-weight: 700;
}

.field__hint code {
  font-family: inherit;
  background: var(--paper-2);
  border: 1px solid var(--line);
  border-radius: 4px;
  padding: 1px 5px;
}

.track__note {
  text-align: center;
  font-size: 0.78rem;
}

/* ---------- result ticket ---------- */

.ticket {
  display: grid;
  grid-template-columns: minmax(0, 1fr) 230px;
  overflow: hidden;
  border: 1px solid var(--line);
  border-radius: var(--radius-card-lg);
  background: var(--surface);
  box-shadow: var(--shadow-lift);
  animation: rise-in 380ms var(--ease-out-soft) both;
}

.ticket__body {
  display: grid;
  gap: var(--space-2);
  padding: clamp(var(--space-5), 4vw, var(--space-6));
}

.ticket__mark {
  justify-self: start;
  display: grid;
  place-items: center;
  width: 54px;
  height: 54px;
  margin-block-end: var(--space-2);
  border: 2px solid var(--brand);
  border-radius: 50%;
  color: var(--brand);
  font-size: 1.4rem;
  transform: rotate(-8deg);
}

.ticket__mark--off {
  border-color: var(--line-strong);
  color: var(--ink-faint);
}

.ticket__name {
  font-size: 1.4rem;
  font-weight: 700;
  line-height: 1.3;
}

.ticket__when {
  font-size: 0.95rem;
  color: var(--ink-soft);
}

.ticket__when--striked {
  text-decoration: line-through;
  text-decoration-color: rgba(163, 39, 29, 0.55);
}

.ticket__reason {
  font-size: 0.82rem;
  color: var(--danger);
  padding: var(--space-2) var(--space-3);
  border-radius: var(--radius-input);
  background: var(--danger-soft);
}

.ticket__rows {
  display: grid;
  margin: var(--space-3) 0 0;
}

.ticket__rows div {
  display: flex;
  align-items: baseline;
  justify-content: space-between;
  gap: var(--space-3);
  padding-block: 7px;
  border-block-end: 1px solid var(--line);
  font-size: 0.88rem;
}

.ticket__rows dt {
  color: var(--ink-soft);
}

.ticket__rows dd {
  margin: 0;
  font-weight: 500;
}

.ticket__stub {
  display: grid;
  align-content: center;
  gap: var(--space-2);
  padding: var(--space-5);
  background: var(--surface-2);
  border-inline-start: 1px dashed var(--line-strong);
  text-align: center;
}

.ticket__code-label {
  font-size: 0.72rem;
  letter-spacing: 0.1em;
  color: var(--ink-soft);
}

.ticket__code {
  font-size: 1.3rem;
  font-weight: 700;
  letter-spacing: 0.14em;
  font-variant-numeric: tabular-nums;
  color: var(--brand-deep);
}

.ticket__hint {
  font-size: 0.74rem;
  line-height: 1.8;
  color: var(--ink-soft);
}

.ticket__stub .btn {
  margin-block-start: var(--space-1);
}

/* ---------- footer ---------- */

.track__footer {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: var(--space-2);
  padding: var(--space-5) var(--space-4);
  font-size: 0.76rem;
  color: var(--ink-faint);
}

@media (max-width: 700px) {
  .hero {
    grid-template-columns: 1fr;
  }

  .hero__art {
    display: none;
  }

  .ticket {
    grid-template-columns: 1fr;
  }

  .ticket__stub {
    border-inline-start: 0;
    border-block-start: 1px dashed var(--line-strong);
  }
}
</style>
