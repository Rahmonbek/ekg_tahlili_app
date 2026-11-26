// Tarif va to'lov sahifalari uchun umumiy yordamchilar (klinika `/billing`,
// SuperAdmin `/sa/billing`, limit oynasi).

/** 1200000 → "1 200 000" (bo'sh joy — uzilmaydigan). */
export const fmtNum = (n) => (n == null ? '—' : Math.round(Number(n)).toLocaleString('ru-RU'))

/** Pul: "1 200 000 so'm". */
export const fmtSum = (n, t) => `${fmtNum(n)} ${t('bil_sum')}`

export const fmtDate = (d) => (d ? new Date(d).toLocaleDateString('ru-RU') : '—')

export const fmtDateTime = (d) => (d ? new Date(d).toLocaleString('ru-RU', {
    day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit',
}) : '—')

/** Tahlil turi → mavjud menyu tarjima kaliti. */
export const TYPE_LABEL_KEYS = {
    ecg: 'nav_ecg',
    holter: 'nav_holter',
    smad: 'nav_smad',
    lab: 'nav_lab',
    combined: 'nav_combined',
    parasitology: 'sa_type_parasitology',
}

export const TYPE_COLORS = {
    ecg: '#E5484D',
    holter: '#8B5CF6',
    smad: '#3B82F6',
    lab: '#14A38B',
    combined: '#F5A524',
    parasitology: '#64748B',
}

/** Sarf ulushi (0..100); cheksiz tarifda null. */
export const usagePercent = (state) => {
    if (!state?.hasPlan || state.limit == null || state.limit <= 0) return null
    return Math.min(100, Math.round((state.used / state.limit) * 100))
}

/** Balansni to'ldirish uchun tayyor summalar (so'm). */
export const TOPUP_PRESETS = [50000, 100000, 250000, 500000]

/** 402 javobi kelganda `Api.js` shu hodisani tarqatadi (`BillingLimitModal` tinglaydi). */
export const BILLING_REQUIRED_EVENT = 'nmed:billing-required'
