import React, { useCallback, useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useNavigate } from 'react-router-dom';
import { Button, Skeleton, Tag, Tooltip } from 'antd';
import { ReloadOutlined } from '@ant-design/icons';
import { Bar } from 'react-chartjs-2';
import { FaHeartbeat, FaPlus, FaFlask, FaChartLine, FaUserInjured, FaUsers, FaExclamationTriangle, FaClipboardList, FaFileMedicalAlt, FaUpload } from 'react-icons/fa';
import { RiPulseLine } from 'react-icons/ri';
import { GiBrain } from 'react-icons/gi';
import { FileDoneOutlined } from '@ant-design/icons';
import dayjs from 'dayjs';
import { useStore } from '../../store/Store';
import { get_dashboard_overview, get_doctor_dashboard } from '../../host/requests/DashboardRequest';
import { dashboardTour } from '../../tools/tourSteps';
import { usePageTour } from '../../components/shared/TourProvider';
import useDocumentTitle from '../../tools/useDocumentTitle';
import { roleName } from '../../tools/roles';
import { langCode } from './statistics/statsCommon';
import './statistics/LabStatistics.css';
import { Ring } from './statistics/statsUi';
import './Dashboard.css';

// Tahlil turlari: rang, ro'yxat va yuklash sahifalari (yon menyu bilan bir xil nomlar)
const TYPES = [
    { key: 'ecg', icon: <FaHeartbeat />, color: '#00B39A', list: '/ecg-analyses', create: '/analyse-ecg', title: 'analyse_ecg', short: 'nav_ecg', unread: 'ecg_unread', newLabel: 'new_ecg_analyse' },
    { key: 'holter', icon: <RiPulseLine />, color: '#2563EB', list: '/holter-analyses', create: '/analyse-holter', title: 'analyse_holter', short: 'nav_holter', unread: 'holter_unread', newLabel: 'new_holter_analyse' },
    { key: 'smad', icon: <FaChartLine />, color: '#F59E0B', list: '/smad-analyses', create: '/analyse-smad', title: 'analyse_smad', short: 'nav_smad', unread: 'smad_unread', newLabel: 'new_smad_analyse' },
    { key: 'lab', icon: <FaFlask />, color: '#7C3AED', list: '/lab-analyses', create: '/analyse-lab', title: 'analyse_lab', short: 'nav_lab', unread: 'lab_unread', newLabel: 'new_lab_analyse' },
];
const TYPE_BY_KEY = Object.fromEntries(TYPES.map((x) => [x.key, x]));

const SEV = { normal: '#16a34a', moderate: '#f59e0b', severe: '#dc2626', unrated: '#cbd5e1' };
// Oy nomlari qo'lda: brauzerlarda `uz` lokali yo'q bo'lishi mumkin ("M01" chiqadi)
const MONTHS = {
    uz: ['yan', 'fev', 'mar', 'apr', 'may', 'iyn', 'iyl', 'avg', 'sen', 'okt', 'noy', 'dek'],
    ru: ['янв', 'фев', 'мар', 'апр', 'май', 'июн', 'июл', 'авг', 'сен', 'окт', 'ноя', 'дек'],
    en: ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'],
};

const fmt = (v) => Number(v || 0).toLocaleString('ru-RU');
/** "Bugun" soni: yangi tahlil bo'lsa "+N", bo'lmasa oddiy 0. */
const plus = (v) => (Number(v) > 0 ? `+${fmt(v)}` : '0');
const share = (part, total) => (total > 0 ? `${Math.round((part / total) * 100)}%` : '0%');
const fmtDate = (d) => (d ? dayjs(d).format('DD.MM.YYYY') : '—');

function Kpi({ icon, label, value, sub, tone, to, disabled }) {
    const navigate = useNavigate();
    const clickable = Boolean(to) && !disabled;
    return (
        <div
            className={`dash-kpi${tone ? ` dash-kpi--${tone}` : ''}${clickable ? ' dash-kpi--link' : ''}`}
            onClick={clickable ? () => navigate(to) : undefined}
            onKeyDown={clickable ? (e) => { if (e.key === 'Enter') navigate(to); } : undefined}
            role={clickable ? 'link' : undefined}
            tabIndex={clickable ? 0 : undefined}
        >
            <div className="dash-kpi-icon">{icon}</div>
            <div className="dash-kpi-body">
                <div className="dash-kpi-label">{label}</div>
                <div className="dash-kpi-value">{value}</div>
                {sub ? <div className="dash-kpi-sub">{sub}</div> : null}
            </div>
        </div>
    );
}

/** Tayyor natijalarning jiddiylik bo'yicha taqsimoti — bitta ingichka polosa. */
function SeverityBar({ row }) {
    const total = row.normal + row.moderate + row.severe + row.unrated;
    if (!total) return <div className="dash-sevbar dash-sevbar--empty" />;
    return (
        <div className="dash-sevbar">
            {['normal', 'moderate', 'severe', 'unrated'].map((k) => (row[k] > 0
                ? <span key={k} style={{ width: `${(row[k] / total) * 100}%`, background: SEV[k] }} />
                : null))}
        </div>
    );
}

/** Tahlillar ro'yxati (oxirgi yuklanganlar / xavfli natijalar / xulosa kutayotganlar). */
function AnalysisList({ items, empty, t, disabled, dateField = 'createdAt' }) {
    const navigate = useNavigate();
    if (!items?.length) return <div className="dash-empty">{empty}</div>;
    return (
        <ul className="dash-list">
            {items.map((it) => {
                const meta = TYPE_BY_KEY[it.type];
                const open = () => { if (meta && !disabled) navigate(`${meta.list}/view/${it.id}`); };
                const date = it[dateField] || it.createdAt;
                return (
                    <li key={`${it.type}-${it.id}`} className={disabled ? '' : 'dash-list-click'} onClick={open}>
                        <span className="dash-type" style={{ background: `${meta?.color || '#64748b'}1A`, color: meta?.color || '#64748b' }}>
                            {meta ? t(meta.short) : it.type}
                        </span>
                        <div className="dash-list-main">
                            <div className="dash-list-title">
                                {(it.patient || it.patientName || '').trim() || t('unknown_patient', { defaultValue: "Noma'lum bemor" })}
                            </div>
                            <div className="dash-list-sub">
                                {it.documentNumber ? `№ ${it.documentNumber} · ` : ''}{fmtDate(date)}
                            </div>
                        </div>
                        <StatusTag item={it} t={t} />
                    </li>
                );
            })}
        </ul>
    );
}

function StatusTag({ item, t }) {
    if (item.status === 0 || item.status === 1)
        return <Tag color="processing" className="dash-tag">{t('dash_status_pending', { defaultValue: 'AI tahlil qilmoqda' })}</Tag>;
    if (item.status === -1)
        return <Tag color="error" className="dash-tag">{t('dash_status_failed', { defaultValue: 'Xatolik' })}</Tag>;
    if (item.status === 3)
        return <Tag color="warning" className="dash-tag">{t('dash_status_mismatch', { defaultValue: 'Fayl mos emas' })}</Tag>;
    const map = {
        1: { color: 'green', label: t('normal', { defaultValue: 'Normal' }) },
        2: { color: 'gold', label: t('avarage', { defaultValue: "O'rta" }) },
        3: { color: 'red', label: t('danger', { defaultValue: 'Xavfli' }) },
    };
    const it = map[item.severity];
    return (
        <Tag color={it ? it.color : 'default'} className="dash-tag">
            {it ? it.label : t('severity_unknown', { defaultValue: 'Baholanmadi' })}
        </Tag>
    );
}

/**
 * Bosh sahifa — login qilgandan keyin ochiladigan birinchi sahifa.
 *
 * TO'LIQ statistika (faqat bugungi emas): jami, bugun va shu oy; tahlil
 * turlari, AI jiddiyligi, oylar bo'yicha dinamika, oxirgi va xavfli
 * natijalar. Qamrov roldan: admin/direktor — butun klinika, shifokor —
 * o'zi yuklagan va o'ziga biriktirilgan, hamshira — o'zi yuklagan tahlillar
 * (ro'yxat sahifalari bilan bir xil, sonlar mos keladi).
 */
export default function Dashboard() {
    usePageTour(dashboardTour);
    const { t } = useTranslation();
    useDocumentTitle(t('dashboard', { defaultValue: 'Bosh sahifa' }));
    const navigate = useNavigate();
    const store = useStore();
    const { user } = store;
    const lang = langCode(t);

    const clinicIsActive = user?.clinic?.isActive !== false;
    const isDoctor = user?.roleId === 4;

    const [data, setData] = useState(null);
    const [waiting, setWaiting] = useState([]); // shifokor: xulosa kutayotgan tahlillar
    const [loading, setLoading] = useState(true);
    const [failed, setFailed] = useState(false);

    const load = useCallback(async () => {
        setLoading(true);
        setFailed(false);
        try {
            const res = await get_dashboard_overview();
            setData(res.data);
        } catch {
            // Xabar interceptor'da; sahifada qayta urinish tugmasi ko'rsatiladi
            setFailed(true);
        } finally {
            setLoading(false);
        }
        if (isDoctor) {
            get_doctor_dashboard(8)
                .then((r) => setWaiting(r.data?.items || []))
                .catch(() => setWaiting([]));
        }
    }, [isDoctor]);

    useEffect(() => { load(); }, [load]);

    const scopeLabel = {
        clinic: t('dash_scope_clinic', { defaultValue: 'klinika statistikasi' }),
        doctor: t('dash_scope_doctor', { defaultValue: 'men yuklagan va menga biriktirilgan tahlillar' }),
        nurse: t('dash_scope_nurse', { defaultValue: 'men yuklagan tahlillar' }),
    }[data?.scope] || '';

    const head = (
        <h1>
            <span>
                {t('dashboard', { defaultValue: 'Bosh sahifa' })}
                {scopeLabel ? <span className="dash-head-sub">{scopeLabel}</span> : null}
            </span>
            <div className="dash-head-actions">
                <span className="dash-head-date">{dayjs().format('DD.MM.YYYY')}</span>
                <Tooltip title={t('dash_refresh', { defaultValue: 'Yangilash' })}>
                    <Button icon={<ReloadOutlined />} onClick={load} loading={loading} />
                </Tooltip>
            </div>
        </h1>
    );

    if (!data) {
        return (
            <div className="dash">
                <div className="main_card">
                    {head}
                    <div className="main_card_content">
                        {failed ? (
                            <div className="dash-empty dash-empty--big">
                                <p>{t('dash_load_failed', { defaultValue: "Statistikani yuklab bo'lmadi." })}</p>
                                <Button type="primary" onClick={load}>{t('dash_retry', { defaultValue: 'Qayta urinish' })}</Button>
                            </div>
                        ) : <Skeleton active paragraph={{ rows: 12 }} />}
                    </div>
                </div>
            </div>
        );
    }

    const total = data.total;
    const pathology = total.moderate + total.severe;
    const locked = !clinicIsActive;

    const monthLabel = (key) => {
        const [y, m] = key.split('-').map(Number);
        return `${(MONTHS[lang] || MONTHS.uz)[m - 1]} ${String(y).slice(2)}`;
    };

    const chartData = {
        labels: data.series.map((s) => monthLabel(s.month)),
        datasets: TYPES.map((m) => ({
            label: t(m.short),
            data: data.series.map((s) => s.counts[m.key] ?? 0),
            backgroundColor: m.color,
            borderRadius: 3,
            stack: 'a',
            maxBarThickness: 34,
        })),
    };
    const seriesTotal = data.series.reduce((s, x) => s + x.total, 0);

    const sevRows = [
        { key: 'n', label: t('normal', { defaultValue: 'Normal' }), value: total.normal, color: SEV.normal },
        { key: 'm', label: t('avarage', { defaultValue: "O'rta" }), value: total.moderate, color: SEV.moderate },
        { key: 's', label: t('danger', { defaultValue: 'Xavfli' }), value: total.severe, color: SEV.severe },
        { key: 'u', label: t('severity_unknown', { defaultValue: 'Baholanmadi' }), value: total.unrated, color: SEV.unrated },
    ];

    const maxStaff = Math.max(1, ...(data.staff?.top || []).map((x) => x.total));

    return (
        <div className="dash">
            <div className="main_card">
                {head}

                <div className="main_card_content dash-body">
                    {/* ── Asosiy ko'rsatkichlar ── */}
                    <div className="dash-kpis">
                        <Kpi icon={<FaFileMedicalAlt />}
                            label={t('dash_total_analyses', { defaultValue: 'Jami tahlillar' })}
                            value={fmt(total.total)}
                            sub={<>{t('dash_today', { defaultValue: 'bugun' })} <b>{plus(total.today)}</b> · {t('dash_this_month', { defaultValue: 'shu oy' })} <b>{fmt(total.month)}</b></>} />
                        <Kpi icon={<FaUserInjured />} tone="blue" to="/patcients" disabled={locked}
                            label={t('patcients', { defaultValue: 'Bemorlar' })}
                            value={fmt(data.patients)}
                            sub={t('dash_patients_sub', { defaultValue: 'tahlili bor bemorlar' })} />
                        <Kpi icon={<FaExclamationTriangle />} tone="danger"
                            label={t('dash_pathology', { defaultValue: 'Patologiya aniqlangan' })}
                            value={fmt(pathology)}
                            sub={<>{t('dash_of_ready', { defaultValue: 'tayyor natijalarning' })} <b>{share(pathology, total.ready)}</b> · {t('dash_severe', { defaultValue: 'xavfli' })} <b>{fmt(total.severe)}</b></>} />
                        {data.scope === 'clinic' && (
                            <Kpi icon={<FaUsers />} tone="violet" to="/doctor"
                                label={t('staffs', { defaultValue: 'Xodimlar' })}
                                value={fmt(data.staff?.total)}
                                sub={<>{t('dash_doctors', { defaultValue: 'shifokor' })} <b>{fmt(data.staff?.doctors)}</b> · {t('dash_nurses', { defaultValue: 'hamshira' })} <b>{fmt(data.staff?.nurses)}</b></>} />
                        )}
                        {data.scope === 'doctor' && (
                            <Kpi icon={<FaClipboardList />} tone="warn"
                                label={t('pending_conclusion', { defaultValue: 'Xulosa kutmoqda' })}
                                value={fmt(data.conclusions?.pending)}
                                sub={<>{t('dash_assigned', { defaultValue: 'biriktirilgan' })} <b>{fmt(data.conclusions?.assigned)}</b> · {t('dash_unviewed', { defaultValue: "ko'rilmagan" })} <b>{fmt(data.conclusions?.unviewed)}</b></>} />
                        )}
                        {data.scope === 'nurse' && (
                            <Kpi icon={<FaUpload />} tone="violet"
                                label={t('dash_uploaded_today', { defaultValue: 'Bugun yuklangan' })}
                                value={fmt(total.today)}
                                sub={<>{t('dash_this_month', { defaultValue: 'shu oy' })} <b>{fmt(total.month)}</b></>} />
                        )}
                    </div>

                    {/* ── Tahlil turlari ── */}
                    <div className="dash-types" data-tour="dash-stats">
                        {data.byType.map((row) => {
                            const m = TYPE_BY_KEY[row.type];
                            const unread = store[m.unread] || 0;
                            const bad = row.moderate + row.severe;
                            return (
                                <div
                                    key={row.type}
                                    className={`dash-typecard${locked ? ' dash-typecard--locked' : ''}`}
                                    onClick={locked ? undefined : () => navigate(m.list)}
                                    onKeyDown={locked ? undefined : (e) => { if (e.key === 'Enter') navigate(m.list); }}
                                    role={locked ? undefined : 'link'}
                                    tabIndex={locked ? undefined : 0}
                                    title={locked ? t('clinic_not_active_hint', { defaultValue: "Shifoxonangiz faollashtirilgandan so'ng ochiladi" }) : undefined}
                                >
                                    <div className="dash-typecard-head">
                                        <span className="dash-typecard-icon" style={{ background: `${m.color}1A`, color: m.color }}>{m.icon}</span>
                                        <span className="dash-typecard-title">{t(m.title)}</span>
                                        {unread > 0 && (
                                            <span className="dash-typecard-new" style={{ background: m.color }}>
                                                {unread} {t('new', { defaultValue: 'yangi' })}
                                            </span>
                                        )}
                                    </div>
                                    <div className="dash-typecard-value">{fmt(row.total)}</div>
                                    <div className="dash-typecard-sub">
                                        {t('dash_today', { defaultValue: 'bugun' })} <b>{plus(row.today)}</b> · {t('dash_this_month', { defaultValue: 'shu oy' })} <b>{fmt(row.month)}</b>
                                    </div>
                                    <SeverityBar row={row} />
                                    <div className="dash-typecard-foot">
                                        <span>{t('dash_pathology_short', { defaultValue: 'patologiya' })} <b>{fmt(bad)}</b> ({share(bad, row.ready)})</span>
                                        {row.pending > 0 && <span className="dash-warn">{t('dash_in_progress', { defaultValue: 'jarayonda' })} {fmt(row.pending)}</span>}
                                        {row.failed > 0 && <span className="dash-danger">{t('dash_errors', { defaultValue: 'xato' })} {fmt(row.failed)}</span>}
                                    </div>
                                </div>
                            );
                        })}
                    </div>

                    {/* ── Tez harakatlar ── */}
                    <div className="dash-actions">
                        {TYPES.map((m) => (
                            <button
                                key={m.key}
                                className="btn_form quick_action_btn"
                                onClick={() => navigate(m.create)}
                                disabled={locked}
                                title={locked ? t('clinic_not_active_hint', { defaultValue: "Shifoxonangiz faollashtirilgandan so'ng ochiladi" }) : undefined}
                            >
                                <span className="quick_action_icon">{m.icon}</span>
                                <FaPlus style={{ fontSize: 11 }} />
                                {t(m.newLabel)}
                            </button>
                        ))}
                    </div>

                    {/* ── Kompleks AI xulosalar va vipiskalar ── */}
                    <div className={`dash-grid${data.discharges ? ' dash-grid--halves' : ''}`}>
                        {data.combined && (
                            <section className="dash-panel">
                                <div className="dash-panel-head">
                                    <h3><span className="dash-panel-icon dash-panel-icon--violet"><GiBrain /></span>
                                        {t('combined_analyses', { defaultValue: 'Kompleks AI xulosalari' })}</h3>
                                    {!locked && <Link to="/combined-analyses">{t('dash_all', { defaultValue: 'Barchasi' })} →</Link>}
                                </div>
                                <div className="dash-mini">
                                    <div className="dash-mini-main">
                                        <div className="dash-mini-value">{fmt(data.combined.total)}</div>
                                        <div className="dash-typecard-sub">
                                            {t('dash_today', { defaultValue: 'bugun' })} <b>{plus(data.combined.today)}</b> · {t('dash_this_month', { defaultValue: 'shu oy' })} <b>{fmt(data.combined.month)}</b> · {fmt(data.combined.patients)} {t('dash_patients_short', { defaultValue: 'bemor' })}
                                        </div>
                                    </div>
                                    <div className="dash-mini-side">
                                        <SeverityBar row={data.combined} />
                                        <div className="dash-legend">
                                            <span><i style={{ background: SEV.normal }} />{t('normal', { defaultValue: 'Normal' })} <b>{fmt(data.combined.normal)}</b></span>
                                            <span><i style={{ background: SEV.moderate }} />{t('avarage', { defaultValue: "O'rta" })} <b>{fmt(data.combined.moderate)}</b></span>
                                            <span><i style={{ background: SEV.severe }} />{t('danger', { defaultValue: 'Xavfli' })} <b>{fmt(data.combined.severe)}</b></span>
                                        </div>
                                    </div>
                                </div>
                                <div className="dash-status">
                                    <span><i style={{ background: '#16a34a' }} />{t('dash_ready', { defaultValue: 'tayyor' })} <b>{fmt(data.combined.ready)}</b></span>
                                    <span><i style={{ background: '#3b82f6' }} />{t('dash_in_progress', { defaultValue: 'jarayonda' })} <b>{fmt(data.combined.pending)}</b></span>
                                    {data.combined.failed > 0 && (
                                        <span><i style={{ background: '#dc2626' }} />{t('dash_errors', { defaultValue: 'xato' })} <b>{fmt(data.combined.failed)}</b></span>
                                    )}
                                    {data.combined.auto > 0 && (
                                        <span><i style={{ background: '#7c3aed' }} />{t('dash_combined_auto', { defaultValue: 'avtomatik' })} <b>{fmt(data.combined.auto)}</b></span>
                                    )}
                                </div>
                            </section>
                        )}

                        {data.discharges && (
                            <section className="dash-panel">
                                <div className="dash-panel-head">
                                    <h3><span className="dash-panel-icon dash-panel-icon--blue"><FileDoneOutlined /></span>
                                        {t('dc_list_title', { defaultValue: 'Vipiskalar' })}</h3>
                                    {!locked && <Link to="/discharges">{t('dash_all', { defaultValue: 'Barchasi' })} →</Link>}
                                </div>
                                <div className="dash-mini">
                                    <div className="dash-mini-main">
                                        <div className="dash-mini-value">{fmt(data.discharges.total)}</div>
                                        <div className="dash-typecard-sub">
                                            {t('dash_this_month', { defaultValue: 'shu oy' })} <b>{fmt(data.discharges.month)}</b> · {fmt(data.discharges.patients)} {t('dash_patients_short', { defaultValue: 'bemor' })}
                                        </div>
                                    </div>
                                    <div className="dash-mini-facts">
                                        <div>
                                            <span>{t('dash_avg_stay', { defaultValue: "O'rtacha yotish" })}</span>
                                            <b>{data.discharges.avgStay != null
                                                ? t('dc_days', { count: Number(data.discharges.avgStay), defaultValue: '{{count}} kun' })
                                                : '—'}</b>
                                        </div>
                                        {data.scope === 'doctor' ? (
                                            <div>
                                                <span>{t('dc_scope_mine', { defaultValue: 'Men chiqarganlar' })}</span>
                                                <b>{fmt(data.discharges.mine)}</b>
                                            </div>
                                        ) : (
                                            <div>
                                                <span>{t('dash_discharge_doctors', { defaultValue: 'Chiqargan shifokorlar' })}</span>
                                                <b>{fmt(data.discharges.doctors)}</b>
                                            </div>
                                        )}
                                    </div>
                                </div>
                            </section>
                        )}
                    </div>

                    {/* ── Dinamika va AI jiddiyligi ── */}
                    <div className="dash-grid dash-grid--2">
                        <section className="dash-panel">
                            <div className="dash-panel-head">
                                <h3>{t('dash_monthly', { defaultValue: "Oylar bo'yicha tahlillar" })}</h3>
                                <span className="dash-muted">
                                    {t('dash_monthly_sub', { defaultValue: "oxirgi 12 oy, tahlil sanasi bo'yicha" })} · {fmt(seriesTotal)}
                                </span>
                            </div>
                            {seriesTotal === 0 ? (
                                <div className="dash-empty">{t('dash_no_data', { defaultValue: "Ma'lumot yo'q" })}</div>
                            ) : (
                                <div className="dash-chart">
                                    <Bar
                                        data={chartData}
                                        options={{
                                            responsive: true,
                                            maintainAspectRatio: false,
                                            interaction: { mode: 'index', intersect: false },
                                            plugins: {
                                                legend: { position: 'bottom', labels: { boxWidth: 10, boxHeight: 10, usePointStyle: true, padding: 12 } },
                                            },
                                            scales: {
                                                x: { stacked: true, grid: { display: false }, ticks: { maxRotation: 0, autoSkip: true } },
                                                y: { stacked: true, beginAtZero: true, ticks: { precision: 0 }, grid: { color: '#eef2f7' } },
                                            },
                                        }}
                                    />
                                </div>
                            )}
                        </section>

                        <section className="dash-panel">
                            <div className="dash-panel-head">
                                <h3>{t('dash_severity', { defaultValue: "AI xulosasi bo'yicha" })}</h3>
                                <span className="dash-muted">{t('dash_all_time', { defaultValue: 'butun davr' })}</span>
                            </div>
                            <Ring rows={sevRows} layout="stack" size={170}
                                totalLabel={t('dash_ready_results', { defaultValue: 'tayyor natija' })}
                                empty={t('dash_no_data', { defaultValue: "Ma'lumot yo'q" })} />
                            <div className="dash-status">
                                <span><i style={{ background: '#16a34a' }} />{t('dash_ready', { defaultValue: 'tayyor' })} <b>{fmt(total.ready)}</b></span>
                                <span><i style={{ background: '#3b82f6' }} />{t('dash_in_progress', { defaultValue: 'jarayonda' })} <b>{fmt(total.pending)}</b></span>
                                <span><i style={{ background: '#dc2626' }} />{t('dash_errors', { defaultValue: 'xato' })} <b>{fmt(total.failed)}</b></span>
                                {total.mismatch > 0 && (
                                    <span><i style={{ background: '#f59e0b' }} />{t('dash_mismatch', { defaultValue: 'fayl mos emas' })} <b>{fmt(total.mismatch)}</b></span>
                                )}
                            </div>
                        </section>
                    </div>

                    {/* ── Shifokor: xulosa yozilmagan tahlillar ── */}
                    {data.scope === 'doctor' && (
                        <div className="dash-grid">
                            <section className="dash-panel">
                                <div className="dash-panel-head">
                                    <h3>{t('pending_conclusion_list', { defaultValue: 'Xulosa yozilmagan tahlillar' })}</h3>
                                    <span className="dash-muted">{fmt(data.conclusions?.pending)}</span>
                                </div>
                                <AnalysisList items={waiting} t={t} disabled={locked}
                                    empty={t('no_pending_conclusion', { defaultValue: "Xulosa kutayotgan tahlil yo'q — barchasi yozilgan" })} />
                            </section>
                        </div>
                    )}

                    {/* ── Oxirgi va e'tibor talab qiladigan tahlillar ── */}
                    <div className="dash-grid dash-grid--halves">
                        <section className="dash-panel">
                            <div className="dash-panel-head">
                                <h3>{t('dash_attention', { defaultValue: 'Xavfli natijalar' })}</h3>
                                <span className="dash-muted">{t('dash_attention_sub', { defaultValue: 'eng yangilari' })}</span>
                            </div>
                            <AnalysisList items={data.attention} t={t} disabled={locked} dateField="analysisDate"
                                empty={t('dash_no_attention', { defaultValue: "Xavfli natija yo'q" })} />
                        </section>
                        <section className="dash-panel">
                            <div className="dash-panel-head">
                                <h3>{t('dash_recent', { defaultValue: 'Oxirgi yuklangan tahlillar' })}</h3>
                            </div>
                            <AnalysisList items={data.recent} t={t} disabled={locked}
                                empty={t('dash_no_data', { defaultValue: "Ma'lumot yo'q" })} />
                        </section>
                    </div>

                    {/* ── Admin/direktor: xodimlar faolligi ── */}
                    {data.scope === 'clinic' && (
                        <div className="dash-grid">
                            <section className="dash-panel">
                                <div className="dash-panel-head">
                                    <h3>{t('dash_staff_activity', { defaultValue: 'Xodimlar faolligi' })}</h3>
                                    <Link to="/doctor">{t('dash_all', { defaultValue: 'Barchasi' })} →</Link>
                                </div>
                                {!data.staff?.top?.length ? (
                                    <div className="dash-empty">{t('dash_no_data', { defaultValue: "Ma'lumot yo'q" })}</div>
                                ) : (
                                    <div className="dash-table-wrap">
                                        <table className="dash-table">
                                            <thead>
                                                <tr>
                                                    <th>{t('dash_staff_name', { defaultValue: 'Xodim' })}</th>
                                                    <th className="dash-num">{t('dash_staff_total', { defaultValue: 'Jami yuklagan' })}</th>
                                                    <th className="dash-bar-col" aria-hidden="true" />
                                                    <th className="dash-num">{t('dash_this_month_cap', { defaultValue: 'Shu oy' })}</th>
                                                    <th className="dash-num">{t('dash_today_cap', { defaultValue: 'Bugun' })}</th>
                                                    <th className="dash-num">{t('dash_staff_last', { defaultValue: 'Oxirgi yuklash' })}</th>
                                                </tr>
                                            </thead>
                                            <tbody>
                                                {data.staff.top.map((s) => (
                                                    <tr key={s.id}>
                                                        <td>
                                                            <div className="dash-list-title">{(s.name || '').trim() || `#${s.id}`}</div>
                                                            <div className="dash-list-sub">{s.roleId ? roleName(s.roleId, t) : '—'}</div>
                                                        </td>
                                                        <td className="dash-num"><b>{fmt(s.total)}</b></td>
                                                        <td className="dash-bar-col">
                                                            <span className="dash-bar"><span style={{ width: `${(s.total / maxStaff) * 100}%` }} /></span>
                                                        </td>
                                                        <td className="dash-num">{fmt(s.month)}</td>
                                                        <td className="dash-num">{fmt(s.today)}</td>
                                                        <td className="dash-num">{fmtDate(s.lastAt)}</td>
                                                    </tr>
                                                ))}
                                            </tbody>
                                        </table>
                                    </div>
                                )}
                            </section>
                        </div>
                    )}
                </div>
            </div>
        </div>
    );
}
