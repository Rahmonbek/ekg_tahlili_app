import axios from "axios"
import { api, httpGetRequest, httpPatchRequest, httpPostRequest, httpPutRequest } from "../Host"
import { BILLING_REQUIRED_EVENT } from "../../pages/cabinet/billing/billingCommon"

// Tariflar va to'lov — `api/billing/*` (backend `BillingController`).
// Mantiq: CLAUDE.md «Tariflar va to'lov».

/**
 * Tariflar ro'yxati — ochiq endpoint. Landing sahifada ham chaqiriladi,
 * shuning uchun `axiosInstance` EMAS (uning interceptori tokensiz so'rovni
 * login sahifasiga yo'naltirishi va xatoda toast chiqarishi mumkin).
 */
export const billing_plans_public = () => axios.get(`${api}/billing/plans`, { timeout: 8000 })

// ── Klinika (admin/direktor) ───────────────────────────────────────────────
export const billing_state = () => httpGetRequest("/billing/state")

/**
 * Tahlil yuborishdan OLDIN tekshiruv. Yuklash formalari yuborilgan zahoti
 * tozalanadi (tahlil fonda ketadi), shuning uchun server 402 qaytarsa
 * foydalanuvchi kiritgan hamma narsasini yo'qotardi. Ruxsat bo'lmasa shu
 * yerda limit oynasi ochiladi va `false` qaytadi — forma joyida qoladi.
 *
 * Holatni olib bo'lmasa (tarmoq) `true`: yakuniy qarorni baribir server beradi.
 */
export const ensureCanAnalyze = async () => {
    try {
        const res = await billing_state()
        const state = res.data
        if (state?.enforced && !state.canAnalyze) {
            window.dispatchEvent(new CustomEvent(BILLING_REQUIRED_EVENT, {
                detail: { code: state.blockReason, billing: state },
            }))
            return false
        }
    } catch {
        // interceptor xabar bergan; yuborishga to'sqinlik qilinmaydi
    }
    return true
}
export const billing_overview = () => httpGetRequest("/billing/overview")
export const billing_quote = (planId) => httpGetRequest("/billing/quote", { planId })
export const billing_order_plan = (planId, fromBalance = false) =>
    httpPostRequest("/billing/orders/plan", { planId, fromBalance })
export const billing_order_topup = (amount) => httpPostRequest("/billing/orders/topup", { amount })
export const billing_order = (id) => httpGetRequest(`/billing/orders/${id}`)
export const billing_transactions = (page = 1, pageSize = 10) =>
    httpGetRequest("/billing/transactions", { page, pageSize })

// ── SuperAdmin ─────────────────────────────────────────────────────────────
export const sa_billing_clinics = (search) => httpGetRequest("/superadmin/billing/clinics", { search })
export const sa_billing_clinic = (clinicId) => httpGetRequest(`/superadmin/billing/clinics/${clinicId}`)
export const sa_billing_grant_plan = (clinicId, data) =>
    httpPostRequest(`/superadmin/billing/clinics/${clinicId}/grant-plan`, data)
export const sa_billing_cancel_plan = (clinicId) =>
    httpPostRequest(`/superadmin/billing/clinics/${clinicId}/cancel-plan`)
export const sa_billing_adjust_balance = (clinicId, data) =>
    httpPostRequest(`/superadmin/billing/clinics/${clinicId}/adjust-balance`, data)
export const sa_billing_set_exempt = (clinicId, isExempt) =>
    httpPatchRequest(`/superadmin/billing/clinics/${clinicId}/exempt?isExempt=${isExempt}`)
export const sa_billing_plans = () => httpGetRequest("/superadmin/billing/plans")
export const sa_billing_update_plan = (id, data) => httpPutRequest(`/superadmin/billing/plans/${id}`, data)
