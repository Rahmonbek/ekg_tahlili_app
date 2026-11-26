import React, { useCallback, useEffect, useRef, useState } from 'react'
import { Alert, Button, InputNumber, Modal, Skeleton, Table, Tag } from 'antd'
import { CheckOutlined, CreditCardOutlined, ThunderboltOutlined, WalletOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import { useSearchParams } from 'react-router-dom'
import {
    billing_order, billing_order_plan, billing_order_topup, billing_overview, billing_quote,
    billing_transactions,
} from '../../../host/requests/BillingRequest'
import useDocumentTitle from '../../../tools/useDocumentTitle'
import { showSuccess } from '../../../tools/notify'
import {
    TOPUP_PRESETS, TYPE_COLORS, TYPE_LABEL_KEYS, fmtDate, fmtDateTime, fmtNum, fmtSum, usagePercent,
} from './billingCommon'
import './Billing.css'

const HISTORY_PAGE = 8
// CLICK `Complete` brauzer qaytganidan bir necha soniya keyin kelishi mumkin
const ORDER_POLL_MS = 3000
const ORDER_POLL_TRIES = 40

/**
 * Klinika admini/direktori uchun «Tarif va to'lovlar»: joriy tarif va sarf,
 * kredit balansi (CLICK orqali to'ldirish), tariflar, to'lovlar tarixi.
 * Qoidalar — backend `BillingService` (CLAUDE.md «Tariflar va to'lov»).
 */
export default function Billing() {
    const { t } = useTranslation()
    useDocumentTitle(t('nav_billing'))
    const [, setParams] = useSearchParams()

    const [data, setData] = useState(null)
    const [failed, setFailed] = useState(false)
    const [history, setHistory] = useState({ items: [], total: 0, page: 1, loading: false })
    const [topUp, setTopUp] = useState(TOPUP_PRESETS[1])
    const [paying, setPaying] = useState(false)
    const [purchase, setPurchase] = useState(null)   // { plan, quote }
    const [orderWatch, setOrderWatch] = useState(null) // { id, status: pending|paid|timeout }
    const pollRef = useRef(null)

    const loadHistory = useCallback(async (page = 1) => {
        setHistory((h) => ({ ...h, loading: true }))
        try {
            const res = await billing_transactions(page, HISTORY_PAGE)
            setHistory({ items: res.data?.items ?? [], total: res.data?.total ?? 0, page, loading: false })
        } catch {
            setHistory((h) => ({ ...h, loading: false }))
        }
    }, [])

    const load = useCallback(async () => {
        try {
            const res = await billing_overview()
            setData(res.data)
            setFailed(false)
        } catch {
            setFailed(true)
        }
        loadHistory(1)
    }, [loadHistory])

    useEffect(() => { load() }, [load])

    // ── CLICK dan qaytish: `?order=ID` — to'lov tasdiqlanishini kutamiz ──────
    // ID birinchi renderda BIR MARTA o'qiladi: effekt URL dan parametrni olib
    // tashlaydi va (StrictMode da) qayta ishga tushganda uni topa olmasdi.
    const [returnOrderId] = useState(() => Number(new URLSearchParams(window.location.search).get('order')) || null)

    useEffect(() => {
        if (!returnOrderId) return undefined

        // Sahifa yangilansa qayta so'ralmasin
        const rest = new URLSearchParams(window.location.search)
        rest.delete('order')
        setParams(rest, { replace: true })

        let tries = 0
        let stopped = false
        setOrderWatch({ id: returnOrderId, status: 'pending' })

        const check = async () => {
            if (stopped) return
            tries += 1
            try {
                const res = await billing_order(returnOrderId)
                if (stopped) return
                if (res.data?.status === 'paid') {
                    setOrderWatch({ id: returnOrderId, status: 'paid' })
                    load()
                    return
                }
            } catch (err) {
                // Buyurtma yo'q yoki boshqa klinikaniki — kutishning ma'nosi yo'q
                // (aks holda xato xabari har 3 soniyada takrorlanardi)
                const status = err?.response?.status
                if (status && status >= 400 && status < 500) {
                    if (!stopped) setOrderWatch(null)
                    return
                }
            }

            if (stopped) return
            if (tries >= ORDER_POLL_TRIES) {
                setOrderWatch({ id: returnOrderId, status: 'timeout' })
                return
            }
            pollRef.current = window.setTimeout(check, ORDER_POLL_MS)
        }
        check()

        return () => {
            stopped = true
            window.clearTimeout(pollRef.current)
        }
    }, [returnOrderId]) // eslint-disable-line react-hooks/exhaustive-deps

    const goToClick = (payUrl) => { window.location.href = payUrl }

    const payTopUp = async () => {
        if (!topUp) return
        setPaying(true)
        try {
            const res = await billing_order_topup(topUp)
            goToClick(res.data.payUrl)
        } catch {
            setPaying(false)
        }
    }

    const openPurchase = async (plan) => {
        try {
            const res = await billing_quote(plan.id)
            setPurchase({ plan, quote: res.data })
        } catch { /* interceptor */ }
    }

    const confirmPurchase = async (fromBalance) => {
        if (!purchase) return
        setPaying(true)
        try {
            const res = await billing_order_plan(purchase.plan.id, fromBalance)
            if (res.data?.activated) {
                showSuccess(t('bil_plan_activated', { plan: purchase.plan.name }))
                setPurchase(null)
                setPaying(false)
                load()
                return
            }
            goToClick(res.data.payUrl)
        } catch {
            setPaying(false)
        }
    }

    if (failed && !data) {
        return (
            <div className="bil">
                <div className="main_card">
                    <h1>{t('nav_billing')}</h1>
                    <div className="main_card_content">
                        <Alert type="error" showIcon message={t('bil_load_failed')}
                            action={<Button size="small" onClick={load}>{t('bil_retry')}</Button>} />
                    </div>
                </div>
            </div>
        )
    }

    const state = data?.state
    const percent = usagePercent(state)
    const barLevel = percent == null ? 'ok' : percent >= 100 ? 'full' : percent >= 80 ? 'warn' : 'ok'
    const clickAvailable = data?.clickAvailable

    const historyColumns = [
        { title: t('bil_col_date'), dataIndex: 'createdAt', width: 150, render: fmtDateTime },
        {
            title: t('bil_col_operation'), dataIndex: 'type',
            render: (type, row) => (
                <span>
                    {t(`bil_tx_${type}`, { defaultValue: type })}
                    {row.note ? <span className="bil-muted"> · {row.note}</span> : null}
                </span>
            ),
        },
        {
            title: t('bil_col_amount'), dataIndex: 'amount', align: 'right', width: 150,
            render: (v) => (
                <b className={v >= 0 ? 'bil-plus' : 'bil-minus'}>
                    {v >= 0 ? '+' : '−'}{fmtNum(Math.abs(v))}
                </b>
            ),
        },
        { title: t('bil_col_balance'), dataIndex: 'balanceAfter', align: 'right', width: 150, render: fmtNum },
    ]

    return (
        <div className="bil">
            <div className="main_card">
                <h1>{t('nav_billing')}</h1>
                <div className="main_card_content bil-body">
                    {!data && <Skeleton active paragraph={{ rows: 10 }} />}

                    {data && (
                        <>
                            {orderWatch && (
                                <Alert
                                    className="bil-alert" showIcon closable={orderWatch.status !== 'pending'}
                                    onClose={() => setOrderWatch(null)}
                                    type={orderWatch.status === 'paid' ? 'success' : orderWatch.status === 'timeout' ? 'warning' : 'info'}
                                    message={t(`bil_order_${orderWatch.status}`, { id: orderWatch.id })}
                                />
                            )}

                            {!state.enforced && (
                                <Alert className="bil-alert" type="info" showIcon
                                    message={t(state.exempt ? 'bil_exempt_note' : 'bil_not_enforced_note')} />
                            )}
                            {state.enforced && state.blockReason && (
                                <Alert className="bil-alert" type="error" showIcon
                                    message={t(`bil_block_${state.blockReason}`)} />
                            )}
                            {!clickAvailable && (
                                <Alert className="bil-alert" type="warning" showIcon message={t('bil_click_unavailable')} />
                            )}

                            {/* ── Joriy tarif + kredit balansi ── */}
                            <div className="bil-top">
                                <section className="bil-card bil-current">
                                    <div className="bil-card-head">
                                        <span className="bil-eyebrow">{t('bil_current_plan')}</span>
                                        {state.hasPlan
                                            ? <Tag color={state.isTrial ? 'gold' : 'success'}>{t(state.isTrial ? 'bil_trial' : 'bil_active')}</Tag>
                                            : <Tag>{t('bil_no_plan_tag')}</Tag>}
                                    </div>

                                    {state.hasPlan ? (
                                        <>
                                            <h2 className="bil-plan-name">{state.planName}</h2>
                                            <div className="bil-usage">
                                                <strong>{fmtNum(state.used)}</strong>
                                                <span>
                                                    / {state.limit == null ? t('bil_unlimited') : fmtNum(state.limit)} {t('bil_analyses')}
                                                </span>
                                            </div>
                                            {percent != null && (
                                                <div className={`bil-bar bil-bar--${barLevel}`}
                                                    role="progressbar" aria-valuenow={percent} aria-valuemin={0} aria-valuemax={100}>
                                                    <span style={{ width: `${percent}%` }} />
                                                </div>
                                            )}
                                            <dl className="bil-facts">
                                                <div>
                                                    <dt>{t('bil_remaining')}</dt>
                                                    <dd>{state.remaining == null ? t('bil_unlimited') : fmtNum(state.remaining)}</dd>
                                                </div>
                                                <div>
                                                    <dt>{t('bil_period_end')}</dt>
                                                    <dd>{fmtDate(state.periodEnd)} <span className="bil-muted">· {t('bil_days_left', { days: state.daysLeft })}</span></dd>
                                                </div>
                                                <div>
                                                    <dt>{t('bil_overage_used')}</dt>
                                                    <dd>{fmtNum(state.overageCount)}</dd>
                                                </div>
                                            </dl>
                                        </>
                                    ) : (
                                        <p className="bil-empty">{t('bil_no_plan_text')}</p>
                                    )}

                                    {data.usageByType?.length > 0 && (
                                        <div className="bil-types">
                                            {data.usageByType.map((u) => (
                                                <span className="bil-type" key={u.type}>
                                                    <i style={{ background: TYPE_COLORS[u.type] ?? '#94a3b8' }} />
                                                    {t(TYPE_LABEL_KEYS[u.type] ?? u.type, { defaultValue: u.type })}
                                                    <b>{fmtNum(u.count)}</b>
                                                </span>
                                            ))}
                                        </div>
                                    )}
                                </section>

                                <section className="bil-card bil-balance">
                                    <div className="bil-card-head">
                                        <span className="bil-eyebrow"><WalletOutlined /> {t('bil_balance')}</span>
                                    </div>
                                    <div className="bil-balance-value">
                                        {fmtNum(state.balance)} <small>{t('bil_sum')}</small>
                                    </div>
                                    <p className="bil-balance-hint">
                                        {state.hasPlan && state.overagePrice > 0
                                            ? t('bil_balance_hint', {
                                                n: fmtNum(state.creditAnalyses),
                                                price: fmtNum(state.overagePrice),
                                            })
                                            : t('bil_balance_hint_no_plan')}
                                    </p>

                                    <div className="bil-presets">
                                        {TOPUP_PRESETS.map((v) => (
                                            <button type="button" key={v}
                                                className={`bil-preset ${topUp === v ? 'is-active' : ''}`}
                                                onClick={() => setTopUp(v)}>
                                                {fmtNum(v)}
                                            </button>
                                        ))}
                                    </div>
                                    <div className="bil-topup-row">
                                        <InputNumber
                                            value={topUp} onChange={setTopUp}
                                            min={data.minTopUp} max={data.maxTopUp} step={10000}
                                            controls={false} addonAfter={t('bil_sum')}
                                            formatter={(v) => (v ? Number(v).toLocaleString('ru-RU') : '')}
                                            parser={(v) => Number(String(v ?? '').replace(/\D/g, '')) || null}
                                            aria-label={t('bil_topup_amount')}
                                        />
                                        <Button type="primary" icon={<CreditCardOutlined />} loading={paying && !purchase}
                                            disabled={!clickAvailable || !topUp || topUp < data.minTopUp}
                                            onClick={payTopUp}>
                                            {t('bil_topup_btn')}
                                        </Button>
                                    </div>
                                    <p className="bil-fineprint">{t('bil_balance_rule')}</p>
                                </section>
                            </div>

                            {/* ── Tariflar ── */}
                            <h3 className="bil-section-title">{t('bil_plans_title')}</h3>
                            <p className="bil-section-sub">{t('bil_plans_sub')}</p>
                            <div className="bil-plans">
                                {data.plans.map((plan) => {
                                    const isCurrent = state.hasPlan && state.planId === plan.id
                                    return (
                                        <article key={plan.id}
                                            className={`bil-plan ${plan.isPopular ? 'is-popular' : ''} ${isCurrent ? 'is-current' : ''}`}>
                                            {plan.isPopular && <span className="bil-plan-badge">{t('bil_popular')}</span>}
                                            <h4>{plan.name}</h4>
                                            <div className="bil-plan-limit">
                                                {plan.analysisLimit == null
                                                    ? <strong>{t('bil_unlimited_cap')}</strong>
                                                    : <><strong>{fmtNum(plan.analysisLimit)}</strong> {t('bil_analyses_per_month')}</>}
                                            </div>
                                            <div className="bil-plan-price">
                                                {fmtNum(plan.price)} <small>{t('bil_sum_per_month')}</small>
                                            </div>
                                            <ul>
                                                <li><CheckOutlined /> {t('bil_feat_modules')}</li>
                                                <li><CheckOutlined /> {t('bil_feat_staff')}</li>
                                                {plan.analysisLimit != null && (
                                                    <li><CheckOutlined /> {t('bil_feat_overage', { price: fmtNum(plan.overagePrice) })}</li>
                                                )}
                                            </ul>
                                            <Button block type={plan.isPopular && !isCurrent ? 'primary' : 'default'}
                                                icon={isCurrent ? <ThunderboltOutlined /> : null}
                                                onClick={() => openPurchase(plan)}>
                                                {isCurrent ? t('bil_renew') : t('bil_choose')}
                                            </Button>
                                        </article>
                                    )
                                })}
                            </div>

                            {/* ── Tarix ── */}
                            <div className="bil-history">
                                <section className="bil-card">
                                    <div className="bil-card-head"><span className="bil-eyebrow">{t('bil_history_payments')}</span></div>
                                    <Table
                                        size="small" rowKey="id" columns={historyColumns} dataSource={history.items}
                                        loading={history.loading} scroll={{ x: 480 }}
                                        locale={{ emptyText: t('bil_history_empty') }}
                                        pagination={{
                                            current: history.page, pageSize: HISTORY_PAGE, total: history.total,
                                            showSizeChanger: false, hideOnSinglePage: true, onChange: loadHistory,
                                        }}
                                    />
                                </section>
                                <section className="bil-card">
                                    <div className="bil-card-head"><span className="bil-eyebrow">{t('bil_history_plans')}</span></div>
                                    <Table
                                        size="small" rowKey="id" dataSource={data.subscriptions} pagination={false}
                                        scroll={{ x: 480 }} locale={{ emptyText: t('bil_history_empty') }}
                                        columns={[
                                            { title: t('bil_col_plan'), dataIndex: 'planName' },
                                            {
                                                title: t('bil_col_period'), dataIndex: 'periodStart',
                                                render: (v, r) => `${fmtDate(v)} – ${fmtDate(r.periodEnd)}`,
                                            },
                                            {
                                                title: t('bil_col_used'), dataIndex: 'usedCount', align: 'right',
                                                render: (v, r) => `${fmtNum(v)} / ${r.analysisLimit == null ? '∞' : fmtNum(r.analysisLimit)}`,
                                            },
                                            {
                                                title: t('bil_col_status'), dataIndex: 'status', width: 120,
                                                render: (v) => (
                                                    <Tag color={v === 'active' ? 'success' : 'default'}>
                                                        {t(`bil_sub_${v}`, { defaultValue: v })}
                                                    </Tag>
                                                ),
                                            },
                                        ]}
                                    />
                                </section>
                            </div>
                        </>
                    )}
                </div>
            </div>

            {/* ── Tarifni yoqish oynasi ── */}
            <Modal
                open={!!purchase} onCancel={() => { if (!paying) setPurchase(null) }} footer={null} width={460}
                title={purchase ? t('bil_buy_title', { plan: purchase.plan.name }) : ''} destroyOnHidden
            >
                {purchase && (
                    <div className="bil-buy">
                        <dl className="bil-buy-lines">
                            <div><dt>{t('bil_buy_price')}</dt><dd>{fmtSum(purchase.quote.price, t)}</dd></div>
                            {purchase.quote.discount > 0 && (
                                <div className="is-discount">
                                    <dt>{t('bil_buy_discount', { plan: purchase.quote.currentPlanName })}</dt>
                                    <dd>−{fmtSum(purchase.quote.discount, t)}</dd>
                                </div>
                            )}
                            <div className="is-total"><dt>{t('bil_buy_due')}</dt><dd>{fmtSum(purchase.quote.due, t)}</dd></div>
                        </dl>

                        <p className="bil-buy-note">{t('bil_buy_period_note')}</p>
                        {purchase.quote.replacesActive && (
                            <Alert type={purchase.quote.forfeitsRemainder ? 'warning' : 'info'} showIcon
                                message={t(purchase.quote.forfeitsRemainder ? 'bil_buy_forfeit' : 'bil_buy_replace',
                                    { plan: purchase.quote.currentPlanName })} />
                        )}

                        <div className="bil-buy-actions">
                            <Button type="primary" size="large" block icon={<CreditCardOutlined />}
                                loading={paying} disabled={!clickAvailable} onClick={() => confirmPurchase(false)}>
                                {t('bil_pay_click')}
                            </Button>
                            {purchase.quote.canPayFromBalance && (
                                <Button size="large" block icon={<WalletOutlined />} disabled={paying}
                                    onClick={() => confirmPurchase(true)}>
                                    {t('bil_pay_balance', { balance: fmtNum(purchase.quote.balance) })}
                                </Button>
                            )}
                        </div>
                    </div>
                )}
            </Modal>
        </div>
    )
}
