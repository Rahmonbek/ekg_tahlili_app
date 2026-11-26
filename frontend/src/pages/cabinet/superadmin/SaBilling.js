import React, { useCallback, useEffect, useState } from 'react'
import {
    Alert, Button, Checkbox, Drawer, Form, Input, InputNumber, Modal, Popconfirm, Segmented, Select, Skeleton,
    Switch, Table, Tag, Tooltip,
} from 'antd'
import { EditOutlined, HistoryOutlined, PlusCircleOutlined, StopOutlined, WalletOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import {
    sa_billing_adjust_balance, sa_billing_cancel_plan, sa_billing_clinic, sa_billing_clinics,
    sa_billing_grant_plan, sa_billing_plans, sa_billing_set_exempt, sa_billing_update_plan,
} from '../../../host/requests/BillingRequest'
import useDocumentTitle from '../../../tools/useDocumentTitle'
import { showSuccess } from '../../../tools/notify'
import { fmtDate, fmtDateTime, fmtNum } from '../billing/billingCommon'
import './SuperAdmin.css'

/**
 * SuperAdmin: tariflar va klinikalarning to'lov holati.
 *  - «Klinikalar»: tarif, sarf, balans; tarifni qo'lda yoqish (bank
 *    o'tkazmasi), balansni tuzatish, to'lovdan ozod qilish, tarix.
 *  - «Tariflar»: narx, limit, qo'shimcha tahlil narxi, sotuvda/yo'q.
 * To'lov majburiyligi (`Billing:Enforced`) server sozlamasi — bu yerda faqat ko'rinadi.
 */
export default function SaBilling() {
    const { t } = useTranslation()
    useDocumentTitle(t('sa_billing'))
    const [tab, setTab] = useState('clinics')
    const [plansData, setPlansData] = useState(null)

    const loadPlans = useCallback(async () => {
        try {
            const res = await sa_billing_plans()
            setPlansData(res.data)
        } catch { /* interceptor */ }
    }, [])

    useEffect(() => { loadPlans() }, [loadPlans])

    const settings = plansData?.settings
    return (
        <div className="sa">
            <div className="main_card">
                <h1>
                    <span>{t('sa_billing')}</span>
                    <Segmented value={tab} onChange={setTab} options={[
                        { value: 'clinics', label: t('sa_clinics') },
                        { value: 'plans', label: t('bil_plans_title') },
                    ]} />
                </h1>
                <div className="main_card_content" style={{ background: 'var(--sa-bg)' }}>
                    {settings && !settings.enforced && (
                        <Alert type="info" showIcon style={{ marginBottom: 12 }} message={t('sa_bil_not_enforced')} />
                    )}
                    {settings && !settings.clickConfigured && (
                        <Alert type="warning" showIcon style={{ marginBottom: 12 }} message={t('sa_bil_click_missing')} />
                    )}
                    {settings?.clickConfigured && !settings.clickSecured && (
                        <Alert type="error" showIcon style={{ marginBottom: 12 }} message={t('sa_bil_click_unsecured')} />
                    )}

                    {tab === 'clinics'
                        ? <ClinicsTab t={t} plans={plansData?.plans ?? []} />
                        : <PlansTab t={t} plans={plansData?.plans} reload={loadPlans} />}
                </div>
            </div>
        </div>
    )
}

// ── Klinikalar ──────────────────────────────────────────────────────────────

function ClinicsTab({ t, plans }) {
    const [data, setData] = useState(null)
    const [loading, setLoading] = useState(false)
    const [search, setSearch] = useState('')
    const [grant, setGrant] = useState(null)     // klinika qatori
    const [adjust, setAdjust] = useState(null)
    const [history, setHistory] = useState(null) // { row, data }
    const [saving, setSaving] = useState(false)
    const [grantForm] = Form.useForm()
    const [adjustForm] = Form.useForm()

    const load = useCallback(async (q = search) => {
        setLoading(true)
        try {
            const res = await sa_billing_clinics(q.trim() || undefined)
            setData(res.data)
        } catch { /* interceptor */ } finally {
            setLoading(false)
        }
    }, [search])

    useEffect(() => { load('') }, []) // eslint-disable-line react-hooks/exhaustive-deps

    const submitGrant = async () => {
        const v = await grantForm.validateFields()
        setSaving(true)
        try {
            await sa_billing_grant_plan(grant.clinicId, {
                planId: v.planId,
                days: v.days || null,
                customLimit: !!v.customLimit,
                limit: v.customLimit ? (v.limit || null) : null,
                paid: !!v.paid,
                note: v.note || null,
            })
            showSuccess(t('sa_bil_granted'))
            setGrant(null)
            load()
        } catch { /* interceptor */ } finally {
            setSaving(false)
        }
    }

    const submitAdjust = async () => {
        const v = await adjustForm.validateFields()
        setSaving(true)
        try {
            await sa_billing_adjust_balance(adjust.clinicId, {
                amount: v.direction === 'minus' ? -v.amount : v.amount,
                note: v.note,
            })
            showSuccess(t('sa_bil_adjusted'))
            setAdjust(null)
            load()
        } catch { /* interceptor */ } finally {
            setSaving(false)
        }
    }

    const toggleExempt = async (row, value) => {
        try {
            await sa_billing_set_exempt(row.clinicId, value)
            setData((d) => ({
                ...d, items: d.items.map((r) => (r.clinicId === row.clinicId ? { ...r, isExempt: value } : r)),
            }))
        } catch { /* interceptor */ }
    }

    const cancelPlan = async (row) => {
        try {
            await sa_billing_cancel_plan(row.clinicId)
            load()
        } catch { /* interceptor */ }
    }

    const openHistory = async (row) => {
        setHistory({ row, data: null })
        try {
            const res = await sa_billing_clinic(row.clinicId)
            setHistory({ row, data: res.data })
        } catch {
            setHistory(null)
        }
    }

    const columns = [
        {
            title: t('sa_bil_col_clinic'), dataIndex: 'clinicName', fixed: 'left', width: 240,
            render: (v, r) => (
                <span>
                    <b style={{ color: 'var(--sa-ink)' }}>{v || '—'}</b>
                    {!r.clinicActive && <Tag style={{ marginInlineStart: 8 }}>{t('sa_bil_inactive')}</Tag>}
                </span>
            ),
        },
        {
            title: t('bil_col_plan'), dataIndex: 'planName', width: 170,
            render: (v, r) => (v
                ? <span>{v} {r.source === 'trial' && <Tag color="gold">{t('bil_trial')}</Tag>}
                    {r.source === 'manual' && <Tag>{t('sa_bil_manual')}</Tag>}</span>
                : <span className="sa-muted">{t('bil_no_plan_tag')}</span>),
        },
        {
            title: t('bil_col_used'), dataIndex: 'used', width: 190,
            render: (v, r) => {
                if (!r.planName) return <span className="sa-muted">—</span>
                const pct = r.limit ? Math.min(100, Math.round((v / r.limit) * 100)) : 0
                return (
                    <div>
                        <div className="sa-num">{fmtNum(v)} / {r.limit == null ? '∞' : fmtNum(r.limit)}
                            {r.overageCount > 0 && <span className="sa-muted"> · +{fmtNum(r.overageCount)}</span>}
                        </div>
                        {r.limit != null && (
                            <div className="sa-type-bar" style={{ marginTop: 4 }}>
                                <span style={{ width: `${pct}%`, background: pct >= 100 ? '#dc2626' : pct >= 80 ? '#f59e0b' : '#00B39A' }} />
                            </div>
                        )}
                    </div>
                )
            },
        },
        { title: t('bil_period_end'), dataIndex: 'periodEnd', width: 120, render: fmtDate },
        {
            title: t('bil_balance'), dataIndex: 'balance', width: 130, align: 'right',
            render: (v) => <span className="sa-num">{fmtNum(v)}</span>,
        },
        {
            title: <Tooltip title={t('sa_bil_exempt_hint')}>{t('sa_bil_exempt')}</Tooltip>,
            dataIndex: 'isExempt', width: 90, align: 'center',
            render: (v, r) => <Switch size="small" checked={v} onChange={(val) => toggleExempt(r, val)} />,
        },
        {
            title: '', key: 'actions', width: 170, align: 'right',
            render: (_, r) => (
                <span style={{ display: 'inline-flex', gap: 4 }}>
                    <Tooltip title={t('sa_bil_grant')}>
                        <Button type="text" icon={<PlusCircleOutlined />} aria-label={t('sa_bil_grant')}
                            onClick={() => setGrant(r)} />
                    </Tooltip>
                    <Tooltip title={t('sa_bil_adjust')}>
                        <Button type="text" icon={<WalletOutlined />} aria-label={t('sa_bil_adjust')}
                            onClick={() => setAdjust(r)} />
                    </Tooltip>
                    <Tooltip title={t('sa_bil_history')}>
                        <Button type="text" icon={<HistoryOutlined />} aria-label={t('sa_bil_history')}
                            onClick={() => openHistory(r)} />
                    </Tooltip>
                    {r.planName && (
                        <Popconfirm title={t('sa_bil_cancel_confirm')} onConfirm={() => cancelPlan(r)}
                            okText={t('sa_bil_cancel_plan')} okButtonProps={{ danger: true }}>
                            <Tooltip title={t('sa_bil_cancel_plan')}>
                                <Button type="text" danger icon={<StopOutlined />} aria-label={t('sa_bil_cancel_plan')} />
                            </Tooltip>
                        </Popconfirm>
                    )}
                </span>
            ),
        },
    ]

    return (
        <>
            {data === null && <Skeleton active paragraph={{ rows: 8 }} />}
            {data && (
                <>
                    <div className="sa-kpis sa-kpis--4">
                        {[
                            [t('sa_bil_kpi_active'), fmtNum(data.activeSubscriptions)],
                            [t('sa_bil_kpi_revenue'), fmtNum(data.revenue30)],
                            [t('sa_bil_kpi_balances'), fmtNum(data.totalBalance)],
                            [t('sa_bil_kpi_mode'), t(data.enforced ? 'sa_bil_mode_on' : 'sa_bil_mode_off')],
                        ].map(([label, value]) => (
                            <div className="sa-kpi" key={label}><div className="sa-kpi-body">
                                <div className="sa-kpi-label">{label}</div>
                                <div className="sa-kpi-value">{value}</div>
                            </div></div>
                        ))}
                    </div>

                    <section className="sa-panel">
                        <div className="sa-panel-head">
                            <Input.Search allowClear style={{ maxWidth: 320 }} placeholder={t('sa_bil_search')}
                                value={search} onChange={(e) => setSearch(e.target.value)} onSearch={(v) => load(v)} />
                        </div>
                        <Table size="middle" rowKey="clinicId" columns={columns} dataSource={data.items}
                            loading={loading} scroll={{ x: 1110 }}
                            pagination={{ pageSize: 20, hideOnSinglePage: true, showSizeChanger: false }} />
                    </section>
                </>
            )}

            {/* Tarifni qo'lda yoqish */}
            <Modal open={!!grant} title={`${t('sa_bil_grant')} — ${grant?.clinicName ?? ''}`} destroyOnHidden
                onCancel={() => setGrant(null)} onOk={submitGrant} confirmLoading={saving} okText={t('sa_bil_grant_ok')}>
                <Form form={grantForm} layout="vertical" preserve={false} initialValues={{ paid: true }}>
                    <Form.Item name="planId" label={t('bil_col_plan')} rules={[{ required: true, message: t('sa_bil_required') }]}>
                        <Select options={plans.map((p) => ({
                            value: p.id,
                            label: `${p.name} — ${p.analysisLimit == null ? '∞' : fmtNum(p.analysisLimit)} · ${fmtNum(p.price)}`,
                        }))} />
                    </Form.Item>
                    <Form.Item name="days" label={t('sa_bil_days')} extra={t('sa_bil_days_hint')}>
                        <InputNumber min={1} max={3660} style={{ width: '100%' }} />
                    </Form.Item>
                    <Form.Item name="customLimit" valuePropName="checked" style={{ marginBottom: 8 }}>
                        <Checkbox>{t('sa_bil_custom_limit')}</Checkbox>
                    </Form.Item>
                    <Form.Item noStyle shouldUpdate={(a, b) => a.customLimit !== b.customLimit}>
                        {({ getFieldValue }) => getFieldValue('customLimit') && (
                            <Form.Item name="limit" extra={t('sa_bil_limit_hint')}>
                                <InputNumber min={1} style={{ width: '100%' }} placeholder="∞" />
                            </Form.Item>
                        )}
                    </Form.Item>
                    <Form.Item name="paid" valuePropName="checked" extra={t('sa_bil_paid_hint')}>
                        <Checkbox>{t('sa_bil_paid')}</Checkbox>
                    </Form.Item>
                    <Form.Item name="note" label={t('sa_bil_note')}>
                        <Input maxLength={300} placeholder={t('sa_bil_note_ph')} />
                    </Form.Item>
                </Form>
                {grant?.planName && <Alert type="warning" showIcon message={t('sa_bil_grant_replace', { plan: grant.planName })} />}
            </Modal>

            {/* Balansni tuzatish */}
            <Modal open={!!adjust} title={`${t('sa_bil_adjust')} — ${adjust?.clinicName ?? ''}`} destroyOnHidden
                onCancel={() => setAdjust(null)} onOk={submitAdjust} confirmLoading={saving} okText={t('sa_bil_adjust_ok')}>
                <p className="sa-muted">{t('bil_balance')}: <b>{fmtNum(adjust?.balance)}</b></p>
                <Form form={adjustForm} layout="vertical" preserve={false} initialValues={{ direction: 'plus' }}>
                    <Form.Item name="direction">
                        <Segmented block options={[
                            { value: 'plus', label: t('sa_bil_plus') },
                            { value: 'minus', label: t('sa_bil_minus') },
                        ]} />
                    </Form.Item>
                    <Form.Item name="amount" label={t('bil_col_amount')} rules={[{ required: true, message: t('sa_bil_required') }]}>
                        <InputNumber min={1} step={10000} style={{ width: '100%' }}
                            formatter={(v) => (v ? Number(v).toLocaleString('ru-RU') : '')}
                            parser={(v) => Number(String(v ?? '').replace(/\D/g, '')) || null} />
                    </Form.Item>
                    <Form.Item name="note" label={t('sa_bil_note')} rules={[{ required: true, whitespace: true, message: t('sa_bil_required') }]}>
                        <Input maxLength={300} placeholder={t('sa_bil_note_ph')} />
                    </Form.Item>
                </Form>
            </Modal>

            {/* Klinika tarixi */}
            <Drawer open={!!history} onClose={() => setHistory(null)} width={720} rootClassName="sa"
                title={history?.row?.clinicName ?? ''}>
                {history && !history.data && <Skeleton active paragraph={{ rows: 8 }} />}
                {history?.data && (
                    <>
                        <h3 style={{ margin: '0 0 8px', fontSize: 15 }}>{t('bil_history_plans')}</h3>
                        <Table size="small" rowKey="id" pagination={false} dataSource={history.data.subscriptions}
                            scroll={{ x: 600 }} style={{ marginBottom: 24 }}
                            columns={[
                                { title: t('bil_col_plan'), dataIndex: 'planName' },
                                { title: t('bil_col_period'), dataIndex: 'periodStart', render: (v, r) => `${fmtDate(v)} – ${fmtDate(r.periodEnd)}` },
                                { title: t('bil_col_used'), dataIndex: 'usedCount', align: 'right', render: (v, r) => `${fmtNum(v)} / ${r.analysisLimit == null ? '∞' : fmtNum(r.analysisLimit)}` },
                                { title: t('sa_bil_source'), dataIndex: 'source' },
                                { title: t('bil_col_status'), dataIndex: 'status', render: (v) => <Tag color={v === 'active' ? 'success' : 'default'}>{t(`bil_sub_${v}`, { defaultValue: v })}</Tag> },
                            ]} />
                        <h3 style={{ margin: '0 0 8px', fontSize: 15 }}>{t('bil_history_payments')}</h3>
                        <Table size="small" rowKey="id" pagination={false} dataSource={history.data.transactions?.items}
                            scroll={{ x: 600 }}
                            columns={[
                                { title: t('bil_col_date'), dataIndex: 'createdAt', render: fmtDateTime, width: 150 },
                                { title: t('bil_col_operation'), dataIndex: 'type', render: (v, r) => `${t(`bil_tx_${v}`, { defaultValue: v })}${r.note ? ` · ${r.note}` : ''}` },
                                { title: t('bil_col_amount'), dataIndex: 'amount', align: 'right', render: (v) => `${v >= 0 ? '+' : '−'}${fmtNum(Math.abs(v))}` },
                                { title: t('bil_col_balance'), dataIndex: 'balanceAfter', align: 'right', render: fmtNum },
                            ]} />
                    </>
                )}
            </Drawer>
        </>
    )
}

// ── Tariflar ────────────────────────────────────────────────────────────────

function PlansTab({ t, plans, reload }) {
    const [edit, setEdit] = useState(null)
    const [saving, setSaving] = useState(false)
    const [form] = Form.useForm()


    const submit = async () => {
        const v = await form.validateFields()
        setSaving(true)
        try {
            await sa_billing_update_plan(edit.id, {
                name: v.name,
                price: v.price,
                analysisLimit: v.unlimited ? null : v.analysisLimit,
                overagePrice: v.overagePrice,
                isPopular: !!v.isPopular,
                isActive: !!v.isActive,
            })
            showSuccess(t('sa_bil_plan_saved'))
            setEdit(null)
            reload()
        } catch { /* interceptor */ } finally {
            setSaving(false)
        }
    }

    if (!plans) return <Skeleton active paragraph={{ rows: 6 }} />

    return (
        <section className="sa-panel">
            <Alert type="info" showIcon style={{ marginBottom: 12 }} message={t('sa_bil_plans_note')} />
            <Table size="middle" rowKey="id" dataSource={plans} pagination={false} scroll={{ x: 760 }}
                columns={[
                    {
                        title: t('bil_col_plan'), dataIndex: 'name',
                        render: (v, r) => <span><b style={{ color: 'var(--sa-ink)' }}>{v}</b> {r.isPopular && <Tag color="cyan">{t('bil_popular')}</Tag>}</span>,
                    },
                    { title: t('sa_bil_col_limit'), dataIndex: 'analysisLimit', align: 'right', render: (v) => (v == null ? '∞' : fmtNum(v)) },
                    { title: t('sa_bil_col_price'), dataIndex: 'price', align: 'right', render: fmtNum },
                    {
                        title: t('sa_bil_col_unit'), key: 'unit', align: 'right',
                        render: (_, r) => (r.analysisLimit ? fmtNum(r.price / r.analysisLimit) : '—'),
                    },
                    { title: t('sa_bil_col_overage'), dataIndex: 'overagePrice', align: 'right', render: fmtNum },
                    {
                        title: t('bil_col_status'), dataIndex: 'isActive', width: 130,
                        render: (v) => <Tag color={v ? 'success' : 'default'}>{t(v ? 'sa_bil_on_sale' : 'sa_bil_off_sale')}</Tag>,
                    },
                    {
                        title: '', key: 'a', width: 60, align: 'right',
                        render: (_, r) => <Button type="text" icon={<EditOutlined />} aria-label={t('sa_bil_edit_plan')} onClick={() => setEdit(r)} />,
                    },
                ]} />

            <Modal open={!!edit} title={`${t('sa_bil_edit_plan')} — ${edit?.name ?? ''}`} destroyOnHidden
                onCancel={() => setEdit(null)} onOk={submit} confirmLoading={saving} okText={t('sa_bil_save')}>
                <Form form={form} layout="vertical" preserve={false}
                    initialValues={edit ? { ...edit, unlimited: edit.analysisLimit == null } : undefined}>
                    <Form.Item name="name" label={t('sa_bil_plan_name')} rules={[{ required: true, whitespace: true, message: t('sa_bil_required') }]}>
                        <Input maxLength={64} />
                    </Form.Item>
                    <Form.Item name="price" label={t('sa_bil_col_price')} rules={[{ required: true, message: t('sa_bil_required') }]}>
                        <InputNumber min={0} step={100000} style={{ width: '100%' }} />
                    </Form.Item>
                    <Form.Item name="unlimited" valuePropName="checked" style={{ marginBottom: 8 }}>
                        <Checkbox>{t('bil_unlimited_cap')}</Checkbox>
                    </Form.Item>
                    <Form.Item noStyle shouldUpdate={(a, b) => a.unlimited !== b.unlimited}>
                        {({ getFieldValue }) => !getFieldValue('unlimited') && (
                            <Form.Item name="analysisLimit" label={t('sa_bil_col_limit')} rules={[{ required: true, message: t('sa_bil_required') }]}>
                                <InputNumber min={1} step={500} style={{ width: '100%' }} />
                            </Form.Item>
                        )}
                    </Form.Item>
                    <Form.Item name="overagePrice" label={t('sa_bil_col_overage')} extra={t('sa_bil_overage_hint')}
                        rules={[{ required: true, message: t('sa_bil_required') }]}>
                        <InputNumber min={0} step={100} style={{ width: '100%' }} />
                    </Form.Item>
                    <Form.Item name="isPopular" valuePropName="checked" style={{ marginBottom: 8 }}>
                        <Checkbox>{t('sa_bil_mark_popular')}</Checkbox>
                    </Form.Item>
                    <Form.Item name="isActive" valuePropName="checked">
                        <Checkbox>{t('sa_bil_on_sale')}</Checkbox>
                    </Form.Item>
                </Form>
            </Modal>
        </section>
    )
}
