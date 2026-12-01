import React, { useCallback, useEffect, useRef, useState } from 'react'
import { Button, Col, DatePicker, Input, Row, Segmented, Select, Table, Tag, Tooltip, Typography } from 'antd'
import { EditOutlined, FileTextOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { useStore } from '../../../store/Store'
import { get_discharge_registry } from '../../../host/requests/DischargeRequest'
import { calculateAge, genderLabel, rowNumber } from '../../../tools/formatters'
import DownloadReportButton from '../../../components/DownloadReportButton'
import EmptyState from '../../../components/shared/EmptyState'
import useDocumentTitle from '../../../tools/useDocumentTitle'

const { Text } = Typography
const PAGE_SIZE = 20

/** `2025-02-27` (DateOnly) → `27.02.2025` — vaqt mintaqasi siljitmasin. */
const fmtDay = (v) => {
    if (!v) return '—'
    const [y, m, d] = String(v).slice(0, 10).split('-')
    return `${d}.${m}.${y}`
}

/** Yotish davri kunlarda (yotqizilgan va chiqarilgan kun ham hisobga olinadi). */
const stayDays = (from, to) => {
    if (!from || !to) return null
    const ms = Date.parse(`${String(to).slice(0, 10)}T00:00:00Z`) - Date.parse(`${String(from).slice(0, 10)}T00:00:00Z`)
    return Number.isFinite(ms) ? Math.round(ms / 86400000) + 1 : null
}

/**
 * «Vipiskalar» — klinikadagi barcha vipiskalar bitta joyda.
 *
 * Ko'rinish backendda (`DischargeSummaryService.VisibleQuery`):
 * admin/direktor — klinikaning barcha vipiskalari; shifokor — o'zi
 * chiqarganlari va o'ziga tegishli bemorlarniki (boshqa shifokor chiqargan
 * bo'lsa ham). Tahrirlash — faqat chiqargan shifokorda (`isMine`).
 * Vipiska bemor kartasidan chiqariladi — bu sahifa faqat ko'rish uchun.
 */
export default function DischargeList() {
    const { t } = useTranslation()
    const navigate = useNavigate()
    const { user } = useStore()
    const isDoctor = user?.roleId === 4

    useDocumentTitle(t('dc_list_title', { defaultValue: 'Vipiskalar' }))

    const [rows, setRows] = useState([])
    const [doctors, setDoctors] = useState([])
    const [loading, setLoading] = useState(true)
    const [page, setPage] = useState(1)
    const [total, setTotal] = useState(0)
    const [searchInput, setSearchInput] = useState('')
    const [doctorId, setDoctorId] = useState(null)
    const [dateRange, setDateRange] = useState(null)
    const [mine, setMine] = useState(false)
    // Filtrlar so'rov paytidagi qiymat bilan ketsin (holat yangilanishini kutmasdan)
    const filters = useRef({ search: '', doctorId: null, dateRange: null, mine: false })

    const fetchData = useCallback(async (currentPage) => {
        setLoading(true)
        const f = filters.current
        try {
            const params = { page: currentPage, pageSize: PAGE_SIZE }
            if (f.search) params.search = f.search
            if (f.doctorId) params.doctorId = f.doctorId
            if (f.mine) params.mine = true
            if (f.dateRange?.[0]) params.dateFrom = f.dateRange[0].format('YYYY-MM-DD')
            if (f.dateRange?.[1]) params.dateTo = f.dateRange[1].format('YYYY-MM-DD')
            const res = await get_discharge_registry(params)
            setRows(res?.data?.items ?? [])
            setTotal(res?.data?.totalCount ?? 0)
            setDoctors(res?.data?.doctors ?? [])
        } catch {
            setRows([])
            setTotal(0)
        } finally {
            setLoading(false)
        }
    }, [])

    useEffect(() => { fetchData(page) }, [page, fetchData])

    const apply = (patch) => {
        filters.current = { ...filters.current, ...patch }
        if (page === 1) fetchData(1)
        else setPage(1)
    }

    const columns = [
        { title: '#', key: 'index', align: 'center', width: 56, render: rowNumber(page, PAGE_SIZE) },
        {
            title: t('dc_history_number_short', { defaultValue: 'ИБ №' }),
            dataIndex: 'historyNumber',
            key: 'historyNumber',
            width: 110,
            render: (v) => <Text strong>{v}</Text>,
        },
        {
            title: t('patcient', { defaultValue: 'Bemor' }),
            key: 'patient',
            width: 220,
            render: (_, row) => {
                const age = row.patientBirthDate ? calculateAge(row.patientBirthDate) : null
                const gender = genderLabel(row.patientGender, t)
                return (
                    <div>
                        <Text strong>{row.patientName || '—'}</Text>
                        {(age != null || gender) && (
                            <div>
                                <Text type="secondary" style={{ fontSize: 12 }}>
                                    {[age != null ? `${age} ${t('age', { defaultValue: 'yosh' })}` : null, gender]
                                        .filter(Boolean).join(' · ')}
                                </Text>
                            </div>
                        )}
                    </div>
                )
            },
        },
        {
            title: t('dc_stay', { defaultValue: 'Yotish davri' }),
            key: 'stay',
            width: 200,
            render: (_, row) => {
                const days = stayDays(row.admissionDate, row.dischargeDate)
                return (
                    <div>
                        <span style={{ whiteSpace: 'nowrap' }}>{fmtDay(row.admissionDate)} — {fmtDay(row.dischargeDate)}</span>
                        {days != null && (
                            <div>
                                <Text type="secondary" style={{ fontSize: 12 }}>
                                    {t('dc_days', { count: days, defaultValue: '{{count}} kun' })}
                                </Text>
                            </div>
                        )}
                    </div>
                )
            },
        },
        {
            title: t('dc_document_date', { defaultValue: 'Vipiska sanasi' }),
            dataIndex: 'documentDate',
            key: 'documentDate',
            align: 'center',
            width: 120,
            render: fmtDay,
        },
        {
            title: t('doctor', { defaultValue: 'Shifokor' }),
            key: 'doctor',
            width: 190,
            render: (_, row) => (
                <span>
                    {row.doctorName || '—'}
                    {row.isMine && (
                        <Tag color="green" style={{ marginInlineStart: 6 }}>
                            {t('dc_mine_tag', { defaultValue: 'siz' })}
                        </Tag>
                    )}
                </span>
            ),
        },
        {
            title: t('dc_main_diagnosis', { defaultValue: 'Asosiy diagnoz' }),
            dataIndex: 'diagnosisMain',
            key: 'diagnosisMain',
            // Aniq kenglik: busiz ustun qolgan joyni oladi va o'ngdagi qotgan
            // tugmalar ustuni ostida deyarli ko'rinmay qolardi
            width: 260,
            ellipsis: { showTitle: false },
            render: (v) => (v
                ? <Tooltip title={v} placement="topLeft"><span>{v}</span></Tooltip>
                : <Text type="secondary">—</Text>),
        },
        {
            title: t('dc_analyses_short', { defaultValue: 'Tahlillar' }),
            dataIndex: 'analysesCount',
            key: 'analysesCount',
            align: 'center',
            width: 90,
        },
        {
            title: '',
            key: 'actions',
            width: 180,
            fixed: 'right',
            render: (_, row) => (
                // Qator bosilsa bemor kartasi ochiladi — tugmalar buni to'xtatadi
                <div style={{ display: 'flex', gap: 6, justifyContent: 'flex-end' }} onClick={(e) => e.stopPropagation()}>
                    <DownloadReportButton type="discharge" id={row.id} />
                    {row.isMine && (
                        <Tooltip title={t('edit', { defaultValue: 'Tahrirlash' })}>
                            <Button
                                size="small"
                                icon={<EditOutlined />}
                                onClick={() => navigate(`/discharges/${row.id}/edit`)}
                                aria-label={t('edit', { defaultValue: 'Tahrirlash' })}
                            />
                        </Tooltip>
                    )}
                </div>
            ),
        },
    ]

    return (
        <div>
            <div className="main_card">
                <h1>
                    <span>
                        {t('dc_list_title', { defaultValue: 'Vipiskalar' })}
                        <span style={{ fontSize: 13, fontWeight: 400, color: '#94a3b8', marginLeft: 8 }}>
                            {total}
                        </span>
                    </span>
                    {isDoctor && (
                        <Segmented
                            value={mine ? 'mine' : 'all'}
                            onChange={(v) => { setMine(v === 'mine'); apply({ mine: v === 'mine' }) }}
                            options={[
                                { value: 'all', label: t('dc_scope_all', { defaultValue: 'Mening bemorlarim' }) },
                                { value: 'mine', label: t('dc_scope_mine', { defaultValue: 'Men chiqarganlar' }) },
                            ]}
                        />
                    )}
                </h1>
                <div className="main_card_content big_card_content">
                    <Row gutter={[12, 12]} style={{ marginBottom: 16 }} align="bottom">
                        <Col xs={24} md={10} xl={9}>
                            <div className="filter_item">
                                <label className="filter_label">{t('search', { defaultValue: 'Qidirish' })}</label>
                                <Input.Search
                                    allowClear
                                    value={searchInput}
                                    onChange={(e) => {
                                        setSearchInput(e.target.value)
                                        if (!e.target.value && filters.current.search) apply({ search: '' })
                                    }}
                                    placeholder={t('dc_search_ph', { defaultValue: 'Bemor ismi yoki ИБ raqami' })}
                                    onSearch={(v) => apply({ search: v.trim() })}
                                    enterButton={t('search', { defaultValue: 'Qidirish' })}
                                />
                            </div>
                        </Col>
                        <Col xs={24} sm={12} md={7} xl={6}>
                            <div className="filter_item">
                                <label className="filter_label">{t('doctor', { defaultValue: 'Shifokor' })}</label>
                                <Select
                                    allowClear
                                    showSearch
                                    optionFilterProp="label"
                                    style={{ width: '100%' }}
                                    placeholder={t('dc_all_doctors', { defaultValue: 'Barcha shifokorlar' })}
                                    value={doctorId}
                                    onChange={(v) => { setDoctorId(v ?? null); apply({ doctorId: v ?? null }) }}
                                    options={doctors.map((d) => ({ value: d.id, label: `${d.name || `#${d.id}`} (${d.count})` }))}
                                />
                            </div>
                        </Col>
                        <Col xs={24} sm={12} md={7} xl={6}>
                            <div className="filter_item">
                                <label className="filter_label">{t('dc_discharge_date', { defaultValue: 'Chiqarilgan sana' })}</label>
                                <DatePicker.RangePicker
                                    style={{ width: '100%' }}
                                    format="DD.MM.YYYY"
                                    allowEmpty={[true, true]}
                                    value={dateRange}
                                    onChange={(v) => { setDateRange(v); apply({ dateRange: v }) }}
                                    placeholder={[t('date_from', { defaultValue: 'dan' }), t('date_to', { defaultValue: 'gacha' })]}
                                />
                            </div>
                        </Col>
                    </Row>
                    <div className="doctors_table">
                        <Table
                            scroll={{ x: 1400 }}
                            rowKey="id"
                            loading={loading}
                            dataSource={rows}
                            columns={columns}
                            onRow={(row) => ({
                                onClick: () => navigate(`/patcients/${row.patientId}`),
                                style: { cursor: 'pointer' },
                            })}
                            locale={{
                                emptyText: (
                                    <EmptyState
                                        icon={<FileTextOutlined />}
                                        message={t('dc_registry_empty', {
                                            defaultValue: "Vipiska topilmadi. Vipiska bemor kartasidan chiqariladi.",
                                        })}
                                    />
                                ),
                            }}
                            pagination={{
                                current: page,
                                pageSize: PAGE_SIZE,
                                total,
                                showSizeChanger: false,
                                onChange: setPage,
                            }}
                        />
                    </div>
                </div>
            </div>
        </div>
    )
}
