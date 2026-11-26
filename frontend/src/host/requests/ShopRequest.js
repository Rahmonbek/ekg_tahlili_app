import axios from "axios"
import { api, getTokenAccess, httpDeleteRequest, httpGetRequest, httpPatchRequest } from "../Host"

// Online do'kon — `api/shop/*` (ochiq) va `api/superadmin/shop/*`.
// Ochiq so'rovlar `axiosInstance` EMAS: uning interceptori 401 da login
// sahifasiga yo'naltiradi va xatoda umumiy toast chiqaradi — do'kon
// sahifasi tokensiz ham ochiladi va xatoni formaning o'zida ko'rsatadi.

const authHeader = () => {
    const token = getTokenAccess()
    // Tizimga kirgan foydalanuvchi buyurtma bersa — so'rov unga bog'lanadi
    return token ? { Authorization: `Bearer ${token}` } : {}
}

export const shop_products = () => axios.get(`${api}/shop/products`, { timeout: 8000 })

export const shop_create_order = (data) =>
    axios.post(`${api}/shop/orders`, data, { timeout: 15000, headers: authHeader() })

// ── SuperAdmin ─────────────────────────────────────────────────────────────
export const sa_shop_orders = (params) => httpGetRequest("/superadmin/shop/orders", params)
export const sa_shop_update_order = (id, data) => httpPatchRequest(`/superadmin/shop/orders/${id}`, data)
export const sa_shop_delete_order = (id) => httpDeleteRequest(`/superadmin/shop/orders/${id}`)
