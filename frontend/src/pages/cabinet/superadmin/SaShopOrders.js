import React, { useCallback, useEffect, useRef, useState } from 'react'
import { Button, Input, Modal, Popconfirm, Segmented, Select, Table, Tooltip } from 'antd'
import { DeleteOutlined, EditOutlined, PhoneOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import { sa_shop_delete_order, sa_shop_orders, sa_shop_update_order } from '../../../host/requests/ShopRequest'
import useDocumentTitle from '../../../tools/useDocumentTitle'
import { fmtDateTime, fmtNum, fmtPhone } from './saCommon'
import './SuperAdmin.css'

import adapterGraphite from '../../../images/shop/adapter-graphite.webp'
import adapterWhite from '../../../images/shop/adapter-white.webp'
import ecgGraphite from '../../../images/shop/ecg-graphite.webp'
import ecgWhite from '../../../images/shop/ecg-white.webp'
import holterGraphite from '../../../images/shop/holter-graphite.webp'
import holterWhite from '../../../images/shop/holter-white.webp'
import smadGraphite from '../../../images/shop/smad-graphite.webp'
import smadWhite from '../../../images/shop/smad-white.webp'

const PAGE_SIZE = 20

const THUMBS = {
    adapter: { graphite: adapterGraphite, white: adapterWhite },
    ecg: { graphite: ecgGraphite, white: ecgWhite },
    holter: { graphite: holterGraphite, white: holterWhite },
    smad: { graphite: smadGraphite, white: smadWhite },
}

const STATUS_COLORS = {
    new: '#2563eb',
    contacted: '#d97706',
    completed: '#0f766e',
    cancelled: '#94a3b8',
}

const PRODUCT_LABELS = {
    adapter: 'NMED Adapter',
    ecg: 'EKG + Adapter',
    holter: 'Holter + Adapter',
    smad: 'SMAD + Adapter',
}

/**
 * SuperAdmin: online do'kon buyurtmalari (`/shop` sahifasidan). To'lov yo'q —
 * menejer mijozga qo'ng'iroq qilib holatini yuritadi: yangi → bog'lanildi →
 * bajarildi / bekor. Spam yozuv o'chiriladi.
 */
export default function SaShopOrders() {
    const { t } = useTranslation()
    useDocumentTitle(t('sa_shop', { defaultValue: "Do'kon buyurtmalari" }))

    const [rows, setRows] = useState([])
    const [total, setTotal] = useState(0)
    const [counts, setCounts] = useState({})
    const [loading, setLoading] = useState(false)
    const [page, setPage] = useState(1)
    const [status, setStatus] = useState('new')
    const [product, setProduct] = useState(null)
    const [search, setSearch] = useState('')
    const [query, setQuery] = useState('')
    const [noteEdit, setNoteEdit] = useState(null)
    const noteRef = useRef(null)

    const statusLabel = useCallback((s) => ({
        new: t('sa_shop_st_new', { defaultValue: 'Yangi' }),
        contacted: t('sa_shop_st_contacted', { defaultValue: "Bog'lanildi" }),
        completed: t('sa_shop_st_completed', { defaultValue: 'Bajarildi' }),
        cancelled: t('sa_shop_st_cancelled', { defaultValue: 'Bekor qilindi' }),
    }[s] ?? s), [t])

    const colorLabel = (c) => (c === 'white'
        ? t('sa_shop_color_white', { defaultValue: 'Oq' })
        : t('sa_shop_color_graphite', { defaultValue: 'Grafit' }))

    const load = useCallback(async () => {
        setLoading(true)
        try {
            const res = await sa_shop_orders({
                status: status === 'all' ? undefined : status,
                product: product ?? undefined,
                search: query || undefined,
                page,
                pageSize: PAGE_SIZE,
            })
            setRows(res.data.items ?? [])
            setTotal(res.data.total ?? 0)
            setCounts(res.data.counts ?? {})
        } catch {
            // xato toast'ini interceptor ko'rsatadi
        } finally {
            setLoading(false)
        }
    }, [status, product, query, page])

    useEffect(() => { load() }, [load])

    const update = async (id, data) => {
        try {
            const res = await sa_shop_update_order(id, data)
            setRows((prev) => prev.map((r) => (r.id === id ? res.data : r)))
            // Holat o'zgarsa yorliqlardagi sonlar ham yangilansin
            if (data.status) load()
            return true
        } catch {
            return false
        }
    }

    const remove = async (id) => {
        try {
            await sa_shop_delete_order(id)
            load()
        } catch {
            // interceptor xabar bergan
        }
    }

    const allCount = Object.values(counts).reduce((a, b) => a + (b || 0), 0)
    const segOptions = [
        ...['new', 'contacted', 'completed', 'cancelled'].map((s) => ({
            value: s,
            label: `${statusLabel(s)} · ${fmtNum(counts[s] ?? 0)}`,
        })),
        { value: 'all', label: `${t('sa_all', { defaultValue: 'Barchasi' })} · ${fmtNum(allCount)}` },
    ]

    const columns = [
        {
            title: '№', dataIndex: 'id', width: 80,
            render: (v) => <span className="sa-num" style={{ fontWeight: 600 }}>{v}</span>,
        },
        {
            title: t('sa_shop_date', { defaultValue: 'Sana' }), dataIndex: 'createdAt', width: 150,
            render: (v) => <span className="sa-num">{fmtDateTime(v)}</span>,
        },
        {
            title: t('sa_shop_product', { defaultValue: 'Mahsulot' }), dataIndex: 'productCode', width: 260,
            render: (code, r) => (
                <div className="sa-shop-product">
                    {THUMBS[code]?.[r.color] && <img src={THUMBS[code][r.color]} alt="" />}
                    <div>
                        <b>{PRODUCT_LABELS[code] ?? r.productName}</b>
                        <span>
                            <i className={`sa-shop-dot is-${r.color}`} /> {colorLabel(r.color)} · {r.quantity} {t('sa_shop_pcs', { defaultValue: 'dona' })}
                        </span>
                    </div>
                </div>
            ),
        },
        {
            title: t('sa_shop_total', { defaultValue: 'Summa' }), dataIndex: 'totalPrice', align: 'right', width: 140,
            render: (v) => <span className="sa-num">{fmtNum(Math.round(v))} {t('bil_sum', { defaultValue: "so'm" })}</span>,
        },
        {
            title: t('sa_shop_customer', { defaultValue: 'Mijoz' }), dataIndex: 'clinicName', width: 240,
            render: (v, r) => (
                <div className="sa-shop-customer">
                    <b>{v}</b>
                    <span>{r.fullName}</span>
                </div>
            ),
        },
        {
            title: t('sa_shop_phone', { defaultValue: 'Telefon' }), dataIndex: 'phone', width: 190,
            render: (v) => (
                <a href={`tel:+${v}`} className="sa-num sa-shop-phone"><PhoneOutlined /> {fmtPhone(v)}</a>
            ),
        },
        {
            title: t('sa_shop_status', { defaultValue: 'Holat' }), dataIndex: 'status', width: 170,
            render: (v, r) => (
                <Select
                    size="small"
                    value={v}
                    style={{ width: '100%' }}
                    onChange={(next) => update(r.id, { status: next })}
                    options={Object.keys(STATUS_COLORS).map((s) => ({
                        value: s,
                        label: <span><i className="sa-shop-status-dot" style={{ background: STATUS_COLORS[s] }} />{statusLabel(s)}</span>,
                    }))}
                />
            ),
        },
        {
            title: t('sa_shop_note', { defaultValue: 'Izoh' }), dataIndex: 'adminNote', width: 220,
            render: (v, r) => (
                <button type="button" className="sa-shop-note" onClick={() => setNoteEdit({ id: r.id, text: v ?? '' })}>
                    {v ? <span>{v}</span> : <span className="sa-muted">{t('sa_shop_add_note', { defaultValue: "Izoh qo'shish" })}</span>}
                    <EditOutlined />
                </button>
            ),
        },
        {
            key: 'actions', width: 56, align: 'center',
            render: (_, r) => (
                <Popconfirm
                    title={t('sa_shop_delete_q', { defaultValue: "Buyurtma o'chirilsinmi?" })}
                    description={t('sa_shop_delete_hint', { defaultValue: "Faqat spam yoki xato so'rovni o'chiring" })}
                    okButtonProps={{ danger: true }}
                    onConfirm={() => remove(r.id)}
                >
                    <Tooltip title={t('delete', { defaultValue: "O'chirish" })}>
                        <Button type="text" size="small" danger icon={<DeleteOutlined />} />
                    </Tooltip>
                </Popconfirm>
            ),
        },
    ]

    return (
        <div className="sa">
            <div className="main_card">
                <h1>
                    <span>
                        {t('sa_shop', { defaultValue: "Do'kon buyurtmalari" })}
                        <span className="sa-head-sub">{fmtNum(total)}</span>
                    </span>
                    <a href="/shop" target="_blank" rel="noreferrer">
                        <Button>{t('sa_shop_open_page', { defaultValue: "Do'kon sahifasi" })}</Button>
                    </a>
                </h1>
                <div className="main_card_content">
                    <div className="sa-shop-tabs">
                        <Segmented
                            value={status}
                            onChange={(v) => { setPage(1); setStatus(v) }}
                            options={segOptions}
                        />
                    </div>
                    <div className="sa-filters">
                        <div className="sa-filter">
                            <label>{t('search', { defaultValue: 'Qidiruv' })}</label>
                            <Input.Search
                                allowClear
                                placeholder={t('sa_shop_search_ph', { defaultValue: 'Klinika, ism, telefon yoki №' })}
                                value={search}
                                onChange={(e) => {
                                    setSearch(e.target.value)
                                    if (!e.target.value) { setPage(1); setQuery('') }
                                }}
                                onSearch={(v) => { setPage(1); setQuery(v.trim()) }}
                            />
                        </div>
                        <div className="sa-filter">
                            <label>{t('sa_shop_product', { defaultValue: 'Mahsulot' })}</label>
                            <Select
                                allowClear
                                placeholder={t('sa_all', { defaultValue: 'Barchasi' })}
                                value={product}
                                onChange={(v) => { setPage(1); setProduct(v ?? null) }}
                                options={Object.entries(PRODUCT_LABELS).map(([value, label]) => ({ value, label }))}
                            />
                        </div>
                    </div>

                    <Table
                        rowKey="id"
                        size="middle"
                        loading={loading}
                        columns={columns}
                        dataSource={rows}
                        scroll={{ x: 1500 }}
                        locale={{ emptyText: t('sa_shop_empty', { defaultValue: "Buyurtmalar yo'q" }) }}
                        pagination={{ current: page, pageSize: PAGE_SIZE, total, onChange: setPage, showSizeChanger: false }}
                    />
                </div>
            </div>

            <Modal
                open={noteEdit != null}
                title={noteEdit ? `${t('sa_shop_note', { defaultValue: 'Izoh' })} · №${noteEdit.id}` : ''}
                okText={t('save', { defaultValue: 'Saqlash' })}
                cancelText={t('cancel', { defaultValue: 'Bekor qilish' })}
                onCancel={() => setNoteEdit(null)}
                onOk={async () => {
                    if (await update(noteEdit.id, { adminNote: noteEdit.text })) setNoteEdit(null)
                }}
                destroyOnHidden
                // Modal fokusni o'ziga oladi — `autoFocus` ishlamaydi
                afterOpenChange={(open) => open && noteRef.current?.focus()}
            >
                <Input.TextArea
                    ref={noteRef}
                    rows={4}
                    maxLength={1000}
                    showCount
                    value={noteEdit?.text ?? ''}
                    onChange={(e) => setNoteEdit((prev) => ({ ...prev, text: e.target.value }))}
                    placeholder={t('sa_shop_note_ph', { defaultValue: "Qo'ng'iroq natijasi, yetkazish manzili…" })}
                />
            </Modal>
        </div>
    )
}
