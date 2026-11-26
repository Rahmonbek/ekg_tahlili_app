import React, { useEffect, useState } from 'react'
import { Button, Modal } from 'antd'
import { CreditCardOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import { Link, useLocation, useNavigate } from 'react-router-dom'
import { useStore } from '../store/Store'
import { billing_state } from '../host/requests/BillingRequest'
import { BILLING_REQUIRED_EVENT, fmtNum } from '../pages/cabinet/billing/billingCommon'
import '../pages/cabinet/billing/Billing.css'

const isManager = (user) => user?.roleId === 2 || user?.roleId === 3

/**
 * AI tahlil yuborilganda server 402 qaytarsa (tarif yo'q, muddati tugagan
 * yoki limit va kredit tugagan) — `Api.js` hodisa tarqatadi, shu oyna
 * sababini tushuntiradi. Admin/direktor tariflar sahifasiga o'tadi;
 * shifokor/hamshira esa to'lay olmaydi — administratorga murojaat qiladi.
 */
export function BillingLimitModal() {
    const { t } = useTranslation()
    const { user } = useStore()
    const navigate = useNavigate()
    const [info, setInfo] = useState(null)

    useEffect(() => {
        const onRequired = (event) => setInfo(event.detail ?? {})
        window.addEventListener(BILLING_REQUIRED_EVENT, onRequired)
        return () => window.removeEventListener(BILLING_REQUIRED_EVENT, onRequired)
    }, [])

    const code = info?.code ?? 'BILLING_LIMIT'
    const state = info?.billing
    const manager = isManager(user)

    return (
        <Modal open={!!info} onCancel={() => setInfo(null)} footer={null} width={420} centered destroyOnHidden>
            <div className="bil-limit">
                <div className="bil-limit-icon"><CreditCardOutlined /></div>
                <h3>{t(`bil_limit_title_${code}`, { defaultValue: t('bil_limit_title_BILLING_LIMIT') })}</h3>
                <p>{t(`bil_block_${code}`, { defaultValue: info?.message })}</p>
                {state?.hasPlan && state.limit != null && (
                    <div className="bil-limit-meta">
                        {t('bil_limit_meta', { plan: state.planName, used: fmtNum(state.used), limit: fmtNum(state.limit) })}
                    </div>
                )}
                <div className="bil-limit-actions">
                    {manager ? (
                        <Button type="primary" size="large" onClick={() => { setInfo(null); navigate('/billing') }}>
                            {t('bil_go_billing')}
                        </Button>
                    ) : (
                        <p>{t('bil_ask_admin')}</p>
                    )}
                    <Button size="large" onClick={() => setInfo(null)}>{t('bil_close')}</Button>
                </div>
            </div>
        </Modal>
    )
}

/**
 * Sahifa tepasidagi chiziq: limit tugayotgani (admin/direktor) yoki AI
 * tahlil bloklangani (barcha rollar) haqida. To'lov majburiy bo'lmasa
 * yoki hammasi joyida bo'lsa — hech narsa chizilmaydi.
 */
export function BillingStrip() {
    const { t } = useTranslation()
    const { user } = useStore()
    const location = useLocation()
    const [state, setState] = useState(null)

    const roleId = user?.roleId
    useEffect(() => {
        if (![2, 3, 4, 5].includes(roleId)) return
        // Sahifa almashganda yangilanadi: tahlil yuborilgach qolgan limit o'zgaradi
        billing_state().then((res) => setState(res.data)).catch(() => setState(null))
    }, [roleId, location.pathname])

    if (!state?.enforced || state.level === 'ok') return null
    if (location.pathname.startsWith('/billing')) return null

    const manager = isManager(user)
    const blocked = state.level === 'blocked'
    if (!blocked && !manager) return null

    const text = blocked
        ? t(`bil_block_${state.blockReason}`)
        : state.limit != null && state.remaining != null && state.remaining * 5 <= state.limit
            ? t('bil_warn_limit', { remaining: fmtNum(state.remaining), limit: fmtNum(state.limit) })
            : t('bil_warn_days', { days: state.daysLeft })

    return (
        <div className={`bil-strip ${blocked ? 'is-blocked' : ''}`} role="status">
            <span>{text}</span>
            {manager ? <Link to="/billing">{t('bil_go_billing')}</Link> : <span>{t('bil_ask_admin')}</span>}
        </div>
    )
}
