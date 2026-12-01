import React, { useEffect } from 'react'
import SideBar from '../../components/SideBar'
import { TourProvider } from '../../components/shared/TourProvider'
import Header from '../../components/Header'
import { useTranslation } from 'react-i18next'
import { Route, Routes, Navigate, useParams } from 'react-router-dom'
import ClinicInfo from './pages/ClinicInfo'
import EcgAnalyzer from './ecg_analyse/EcgAnalyzer'
import EcgAnalysesList from './ecg_analyse/EcgAnalysesList'
import { useStore } from '../../store/Store'
import { get_complaints_data } from '../../host/requests/ComplaintsRequest'
import AdminModal from '../../components/AdminModal'
import Doctors from './pages/doctors/Doctors'
import CreateUpdateDoctor from './pages/doctors/create/CreateUpdateDoctor'
import Diagnoses from './diagnoses/Diagnoses'
import LabAnalyzer from './lab_analyse/LabAnalyzer'
import { get_lab_values_data } from '../../host/requests/LabValueTypesRequest'
import Patcients from './pages/patcients/Patcients'
import PatcientCard from './pages/patcients/PatcientCard'
import PatcientPassportSearch from './pages/patcients/PatcientPassportSearch'
import CombinedAnalyseView from './combined_analyse/CombinedAnalyseView'
import CombinedAnalysesList from './combined_analyse/CombinedAnalysesList'
import CombinedAnalyzer from './combined_analyse/CombinedAnalyzer'
import DischargeEditor from './discharge/DischargeEditor'
import DischargeList from './discharge/DischargeList'
import Profile from './pages/Profile'
import AuditLogs from './pages/AuditLogs'
import SystemStatus from './pages/SystemStatus'
import Help from './pages/Help'
import NotFound from './pages/NotFound'
import HolterAnalyzer from './holter_analyse/HolterAnalyzer'
import SmadAnalyzer from './smad_analyse/SmadAnalyzer'
import ParasitologyAnalyzer from './parasitology/ParasitologyAnalyzer'
import ParasitologyAnalysesList from './parasitology/ParasitologyAnalysesList'
import ParasitologyAnalyseView from './parasitology/ParasitologyAnalyseView'
import SmadAnalysesList from './smad_analyse/SmadAnalysesList'
import HolterAnalysesList from './holter_analyse/HolterAnalysesList'
import LabAnalysesList from './lab_analyse/LabAnalysesList'
import DiagnosesList from './diagnoses/DiagnosesList'
import EcgAnalyseView from './ecg_analyse/EcgAnalyseView'
import HolterAnalyseView from './holter_analyse/HolterAnalyseView'
import SmadAnalyseView from './smad_analyse/SmadAnalyseView'
import LabAnalyseView from './lab_analyse/LabAnalyseView'
import DiagnoseView from './diagnoses/DiagnoseView'
import Dashboard from './Dashboard'
import LabStatistics from './statistics/LabStatistics'
import ClinicActivationGate from '../../components/ClinicActivationGate'
import VideoConference from './video_conference/VideoConference'
import ConsultantsPage from './consultation/ConsultantsPage'
import AddConsultantPage from './consultation/AddConsultantPage'
import ConsultantHistoryPage from './consultation/ConsultantHistoryPage'
import ConsultationsPage from './consultation/ConsultationsPage'
import CreateConsultationPage from './consultation/CreateConsultationPage'
import ConsultationDetailAdminPage from './consultation/ConsultationDetailAdminPage'
import DoctorClinicsPage from './consultation/DoctorClinicsPage'
import DoctorClinicHistoryPage from './consultation/DoctorClinicHistoryPage'
import DoctorConsultationsPage from './consultation/DoctorConsultationsPage'
import ConsultationDetailDoctorPage from './consultation/ConsultationDetailDoctorPage'
import TableScrollHint from '../../components/shared/TableScrollHint';
import SaDashboard from './superadmin/SaDashboard'
import SaClinics from './superadmin/SaClinics'
import SaClinicDetail from './superadmin/SaClinicDetail'
import SaUsers from './superadmin/SaUsers'
import SaPatients from './superadmin/SaPatients'
import SaAnalyses from './superadmin/SaAnalyses'
import SaDictionaries from './superadmin/SaDictionaries'
import SaAiUsage from './superadmin/SaAiUsage'
import ImpersonationBanner from './superadmin/ImpersonationBanner'
import SaBilling from './superadmin/SaBilling'
import SaShopOrders from './superadmin/SaShopOrders'
import Billing from './billing/Billing'
import { BillingLimitModal, BillingStrip } from '../../components/BillingLimitModal'

// ─── Rol asosida himoya ──────────────────────────────────────────────────────
const ProtectedRoute = ({ allowedRoles, userRole, children }) => {
    if (allowedRoles.length === 0 || allowedRoles.includes(userRole)) {
        return children
    }
    return <Navigate to="/" replace />
}

// ─── SuperAdmin: klinika tahlilini ko'rish sahifalari ─────────────────────────
// Mavjud `/…/view/:id` sahifalari tahlilni foydalanuvchining KLINIKASI bilan
// so'raydi; SuperAdminda klinika yo'q → 401 → sessiya o'chardi (bemor
// kartasidagi qatorni bosganda). U o'z kabinetidagi tafsilotga yo'naltiriladi.
const SaViewRedirect = ({ type }) => {
    const { id } = useParams()
    return <Navigate to={`/sa/analyses?open=${type}-${id}`} replace />
}

// ─── Shifoxona faollik gate: is_active=false bo'lsa blok xabari ko'rsatadi ────
// Faqat admin/direktor uchun qo'llaniladi (shifokor/hamshira loginda bloklanadi)
const ClinicGatedRoute = ({ allowedRoles, userRole, clinicIsActive, children }) => {
    if (allowedRoles.length > 0 && !allowedRoles.includes(userRole)) {
        return <Navigate to="/" replace />
    }
    return (
        <ClinicActivationGate isActive={clinicIsActive}>
            {children}
        </ClinicActivationGate>
    )
}

export default function Main() {
    const { t } = useTranslation()
    const { complaints, setcomplaints, user, setlab_values, lab_values } = useStore()

    // Shifoxona faollik holati — SuperAdmin (1) uchun har doim true
    const clinicIsActive = user?.roleId === 1
        ? true
        : (user?.clinic?.isActive ?? false)

    useEffect(() => {
        if (complaints.length === 0) {
            getComplaints()
        }
        if (lab_values.length === 0) {
            getLabValuesTypes()
        }
    }, [])

    const getComplaints = async () => {
        try {
            const res = await get_complaints_data()
            setcomplaints(res.data)
        } catch (err) { }
    }

    const getLabValuesTypes = async () => {
        try {
            const res = await get_lab_values_data()
            setlab_values(res.data)
        } catch (err) { }
    }

    return (
        <div className='main_box'>
            <TourProvider>
            <SideBar />
            <div className='content_box'>
                <Header />
                {user != null ? <div className='content'>
                    {/* Gorizontal aylantiriladigan jadvallarga ishora (mobil) */}
                    <TableScrollHint />
                    {/* SuperAdmin xodim sifatida kirgan bo'lsa — qaytish tugmasi */}
                    <ImpersonationBanner />
                    {/* Tarif limiti tugayotgani yoki AI tahlil bloklangani haqida */}
                    <BillingStrip />

                    <Routes>
                        {/* ── Bosh sahifa va Dashboard ───────────────────────── */}
                        <Route path="/" element={
                            user.roleId === 1
                                ? <SaDashboard />
                                // Klinika rollari (2..5): to'liq statistika paneli. Ilgari
                                // shifokor/hamshiraga bu yerda EKG ro'yxati ochilardi.
                                : <Dashboard />
                        } />
                        <Route path="/cabinet" element={<Navigate to="/" replace />} />
                        <Route path="/dashboard" element={<Dashboard />} />

                        {/* ── Admin/Direktor: shifoxona faollashtirilmasa ham kirishi mumkin ── */}
                        <Route path="/doctor" element={
                            <ProtectedRoute allowedRoles={[2, 3]} userRole={user.roleId}>
                                <Doctors />
                            </ProtectedRoute>
                        } />
                        <Route path="/doctor/create" element={
                            <ProtectedRoute allowedRoles={[2, 3]} userRole={user.roleId}>
                                <CreateUpdateDoctor />
                            </ProtectedRoute>
                        } />
                        <Route path="/doctor/create/:id" element={
                            <ProtectedRoute allowedRoles={[2, 3]} userRole={user.roleId}>
                                <CreateUpdateDoctor />
                            </ProtectedRoute>
                        } />
                        {/* ── Tarif va to'lovlar — Admin/Direktor ── */}
                        <Route path="/billing" element={
                            <ProtectedRoute allowedRoles={[2, 3]} userRole={user.roleId}>
                                <Billing />
                            </ProtectedRoute>
                        } />
                        <Route path="/settings" element={
                            <ProtectedRoute allowedRoles={[2, 3]} userRole={user.roleId}>
                                <ClinicInfo />
                            </ProtectedRoute>
                        } />

                        {/* ── Tahlil ro'yxatlari — shifoxona faol bo'lsa ochiladi ── */}
                        <Route path="/ecg-analyses" element={
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <EcgAnalysesList />
                            </ClinicGatedRoute>
                        } />
                        <Route path="/smad-analyses" element={
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <SmadAnalysesList />
                            </ClinicGatedRoute>
                        } />
                        <Route path="/holter-analyses" element={
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <HolterAnalysesList />
                            </ClinicGatedRoute>
                        } />
                        <Route path="/lab-analyses" element={
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <LabAnalysesList />
                            </ClinicGatedRoute>
                        } />
                        <Route path="/patient-diagnoses" element={
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <DiagnosesList />
                            </ClinicGatedRoute>
                        } />

                        {/* ── Tahlil yaratish — shifoxona faol bo'lsa ochiladi ── */}
                        <Route path="/analyse-ecg" element={
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <EcgAnalyzer />
                            </ClinicGatedRoute>
                        } />
                        <Route path="/analyse-holter" element={
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <HolterAnalyzer />
                            </ClinicGatedRoute>
                        } />
                        <Route path="/analyse-smad" element={
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <SmadAnalyzer />
                            </ClinicGatedRoute>
                        } />
                        <Route path="/analyse-lab" element={
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <LabAnalyzer />
                            </ClinicGatedRoute>
                        } />
                        <Route path="/diagnoses-create" element={
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <Diagnoses />
                            </ClinicGatedRoute>
                        } />

                        {/* ── Ko'rish sahifalari — shifoxona faol bo'lsa ochiladi ── */}
                        <Route path="/ecg-analyses/view/:id" element={
                            user.roleId === 1 ? <SaViewRedirect type="ecg" /> : (
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <EcgAnalyseView />
                            </ClinicGatedRoute>
                            )
                        } />
                        <Route path="/holter-analyses/view/:id" element={
                            user.roleId === 1 ? <SaViewRedirect type="holter" /> : (
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <HolterAnalyseView />
                            </ClinicGatedRoute>
                            )
                        } />
                        <Route path="/smad-analyses/view/:id" element={
                            user.roleId === 1 ? <SaViewRedirect type="smad" /> : (
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <SmadAnalyseView />
                            </ClinicGatedRoute>
                            )
                        } />
                        <Route path="/lab-analyses/view/:id" element={
                            user.roleId === 1 ? <SaViewRedirect type="lab" /> : (
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <LabAnalyseView />
                            </ClinicGatedRoute>
                            )
                        } />
                        <Route path="/patient-diagnoses/view/:id" element={
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <DiagnoseView />
                            </ClinicGatedRoute>
                        } />

                        {/* ── Parazitologiya — shifoxona faol bo'lsa ochiladi ── */}
                        <Route path="/parasitology-analyses" element={
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <ParasitologyAnalysesList />
                            </ClinicGatedRoute>
                        } />
                        <Route path="/parasitology-analyzer" element={
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <ParasitologyAnalyzer />
                            </ClinicGatedRoute>
                        } />
                        <Route path="/parasitology-analyses/view/:id" element={
                            user.roleId === 1 ? <SaViewRedirect type="parasitology" /> : (
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <ParasitologyAnalyseView />
                            </ClinicGatedRoute>
                            )
                        } />

                        {/* ── Bemorlar — shifoxona faol bo'lsa ochiladi ── */}
                        <Route path="/patcients" element={
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <Patcients />
                            </ClinicGatedRoute>
                        } />
                        {/* Passport bo'yicha qidiruv — `:id` dan OLDIN:
                            React Router statik segmentni ustun qo'ysa ham,
                            tartib o'qishni osonlashtiradi */}
                        <Route path="/patcients/search" element={
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <PatcientPassportSearch />
                            </ClinicGatedRoute>
                        } />
                        <Route path="/patcients/:id" element={
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <PatcientCard />
                            </ClinicGatedRoute>
                        } />
                        {/* ── Vipiska (chiqarish epikrizi) — faqat shifokor ── */}
                        <Route path="/patcients/:patientId/discharge/new" element={
                            <ClinicGatedRoute allowedRoles={[4]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <DischargeEditor />
                            </ClinicGatedRoute>
                        } />
                        {/* Vipiskalar ro'yxati: admin/direktor — klinikaniki, shifokor — o'z bemorlariniki */}
                        <Route path="/discharges" element={
                            <ClinicGatedRoute allowedRoles={[2, 3, 4]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <DischargeList />
                            </ClinicGatedRoute>
                        } />
                        <Route path="/discharges/:id/edit" element={
                            <ClinicGatedRoute allowedRoles={[4]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <DischargeEditor />
                            </ClinicGatedRoute>
                        } />
                        {/* ── Kompleks (ko'p tahlilli) AI xulosasi — to'rttala rol uchun ── */}
                        <Route path="/combined-analyses" element={
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <CombinedAnalysesList />
                            </ClinicGatedRoute>
                        } />
                        <Route path="/combined-analyzer" element={
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <CombinedAnalyzer />
                            </ClinicGatedRoute>
                        } />
                        <Route path="/combined-analyses/view/:id" element={
                            user.roleId === 1 ? <SaViewRedirect type="combined" /> : (
                            <ClinicGatedRoute allowedRoles={[]} userRole={user.roleId} clinicIsActive={clinicIsActive}>
                                <CombinedAnalyseView />
                            </ClinicGatedRoute>
                            )
                        } />

                        {/* ── Video Konferensiya — Admin/Direktor/Shifokor ── */}
                        <Route path="/video-conference" element={
                            <ProtectedRoute allowedRoles={[2, 3, 4]} userRole={user.roleId}>
                                <VideoConference />
                            </ProtectedRoute>
                        } />
                        <Route path="/video-conference/:id" element={
                            <ProtectedRoute allowedRoles={[2, 3, 4]} userRole={user.roleId}>
                                <VideoConference />
                            </ProtectedRoute>
                        } />

                        {/* ── Laboratoriya statistikasi va xavf signallari — Admin/Direktor ── */}
                        <Route path="/lab-statistics" element={
                            <ProtectedRoute allowedRoles={[2, 3]} userRole={user.roleId}>
                                <LabStatistics />
                            </ProtectedRoute>
                        } />
                        {/* Dizayn tanlovi davridagi sinov manzillari — saqlangan havolalar uchun */}
                        <Route path="/lab-statistics-new" element={<Navigate to="/lab-statistics" replace />} />
                        <Route path="/lab-statistics-new-1" element={<Navigate to="/lab-statistics" replace />} />

                        {/* ── Online Konsultatsiya — Admin/Direktor ── */}
                        <Route path="/consultants" element={
                            <ProtectedRoute allowedRoles={[2, 3]} userRole={user.roleId}>
                                <ConsultantsPage />
                            </ProtectedRoute>
                        } />
                        <Route path="/consultants/add" element={
                            <ProtectedRoute allowedRoles={[2, 3]} userRole={user.roleId}>
                                <AddConsultantPage />
                            </ProtectedRoute>
                        } />
                        <Route path="/consultants/:id/history" element={
                            <ProtectedRoute allowedRoles={[2, 3]} userRole={user.roleId}>
                                <ConsultantHistoryPage />
                            </ProtectedRoute>
                        } />
                        <Route path="/consultations" element={
                            <ProtectedRoute allowedRoles={[2, 3]} userRole={user.roleId}>
                                <ConsultationsPage />
                            </ProtectedRoute>
                        } />
                        <Route path="/consultations/create" element={
                            <ProtectedRoute allowedRoles={[2, 3]} userRole={user.roleId}>
                                <CreateConsultationPage />
                            </ProtectedRoute>
                        } />
                        <Route path="/consultations/:id" element={
                            <ProtectedRoute allowedRoles={[2, 3]} userRole={user.roleId}>
                                <ConsultationDetailAdminPage />
                            </ProtectedRoute>
                        } />

                        {/* ── Online Konsultatsiya — Shifokor ── */}
                        <Route path="/doctor/clinics" element={
                            <ProtectedRoute allowedRoles={[4]} userRole={user.roleId}>
                                <DoctorClinicsPage />
                            </ProtectedRoute>
                        } />
                        <Route path="/doctor/clinics/:id/history" element={
                            <ProtectedRoute allowedRoles={[4]} userRole={user.roleId}>
                                <DoctorClinicHistoryPage />
                            </ProtectedRoute>
                        } />
                        <Route path="/doctor/consultations" element={
                            <ProtectedRoute allowedRoles={[4]} userRole={user.roleId}>
                                <DoctorConsultationsPage />
                            </ProtectedRoute>
                        } />
                        <Route path="/doctor/consultations/:id" element={
                            <ProtectedRoute allowedRoles={[4]} userRole={user.roleId}>
                                <ConsultationDetailDoctorPage />
                            </ProtectedRoute>
                        } />

                        {/* 404 */}
                        {/* ── Yangi sahifalar (T-062) ── */}
                        <Route path="/profile" element={<Profile />} />
                        <Route path="/help" element={<Help />} />
                        <Route path="/audit-logs" element={
                            <ProtectedRoute allowedRoles={[1]} userRole={user.roleId}>
                                <AuditLogs />
                            </ProtectedRoute>
                        } />
                        <Route path="/system-status" element={
                            <ProtectedRoute allowedRoles={[1]} userRole={user.roleId}>
                                <SystemStatus />
                            </ProtectedRoute>
                        } />

                        {/* ── SuperAdmin kabineti (tasks-superadmin.md) ── */}
                        {[
                            ['/sa/clinics', <SaClinics />],
                            ['/sa/clinics/:id', <SaClinicDetail />],
                            ['/sa/users', <SaUsers />],
                            ['/sa/patients', <SaPatients />],
                            ['/sa/analyses', <SaAnalyses />],
                            ['/sa/dictionaries', <SaDictionaries />],
                            ['/sa/ai-usage', <SaAiUsage />],
                            ['/sa/billing', <SaBilling />],
                            ['/sa/shop', <SaShopOrders />],
                        ].map(([path, element]) => (
                            <Route key={path} path={path} element={
                                <ProtectedRoute allowedRoles={[1]} userRole={user.roleId}>{element}</ProtectedRoute>
                            } />
                        ))}

                        {/* Tizimga kirgan foydalanuvchi `/login` yoki `/register`
                            manziliga o'tsa 404 ko'rsatish noto'g'ri — u allaqachon
                            kirgan, shuning uchun bosh sahifaga yo'naltiriladi */}
                        <Route path="/login" element={<Navigate to="/" replace />} />
                        <Route path="/register" element={<Navigate to="/" replace />} />
                        <Route path="/reset-password" element={<Navigate to="/" replace />} />

                        {/* Qolgan noma'lum manzil endi jimgina bosh sahifaga
                            yo'naltirilmaydi — foydalanuvchi nima bo'lganini ko'radi */}
                        <Route path="*" element={<NotFound />} />
                    </Routes>
                </div> : <></>}
            </div>
            <AdminModal />
            {/* AI tahlil 402 qaytarganda (tarif/limit) — sababini tushuntiruvchi oyna */}
            <BillingLimitModal />
            </TourProvider>
        </div>
    )
}
