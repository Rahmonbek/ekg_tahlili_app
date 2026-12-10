import axios from "axios"
import { api } from "../Host"

// Landingdagi loginsiz EKG demo — `api/demo/ecg/analyze` (backend `EcgDemoController`).
// `axiosInstance` EMAS: uning interceptori tokensiz so'rovda login sahifasiga
// yo'naltirishi va xatoda umumiy toast chiqarishi mumkin.

/** Server javob berishi uchun kutish: AI rasm tahlili 1–3 daqiqa davom etadi. */
const DEMO_TIMEOUT_MS = 300000

/**
 * @param {File} file              EKG rasmi (JPG/PNG)
 * @param {'uz'|'ru'|'en'} lang    AI javob tili
 * @param {string} [recaptchaToken]
 * @param {AbortSignal} [signal]
 */
export const ecg_demo_analyze = (file, lang, recaptchaToken, signal) => {
    const form = new FormData()
    form.append("file", file)
    form.append("lang", lang)
    if (recaptchaToken) form.append("recaptcha_token", recaptchaToken)
    return axios.post(`${api}/demo/ecg/analyze`, form, { timeout: DEMO_TIMEOUT_MS, signal })
}
