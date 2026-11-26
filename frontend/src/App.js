import React, { useEffect, useState } from 'react'
import './App.css'
import './Ekg.css'
import Auth from './pages/auth/Auth'
import './locale/i18next'
import { useStore } from './store/Store'
import Main from './pages/cabinet/Main'
import { getTokenAccess, LOGIN_PATH } from './host/Host'
import { useLocation, useNavigate } from 'react-router-dom'
import { get_user_data } from './host/requests/UserRequest';
import Loader from './components/Loader';
import { get_unviewed_counts } from './host/requests/DashboardRequest'
import { getConsultationBadgeCounts } from './host/requests/ConsultationRequest'
import ClinicSetupModal from './components/ClinicSetupModal'
import AnalysisProgressFloat from './components/AnalysisProgressFloat'
import useVideoSignalR from './hooks/useVideoSignalR'
import useConsultationSignalR from './hooks/useConsultationSignalR'
import useAnalysisSignalR from './hooks/useAnalysisSignalR'
import IncomingCallModal from './components/video/IncomingCallModal'
import ConsultationVerificationPage from './pages/ConsultationVerificationPage'
import ShopPage from './pages/shop/ShopPage'

export default function App() {
  const {
    user_id, setuser_id, user, setuser,
    open_admin_modal, setopen_admin_modal,
    loader,
    setecg_unread, setholter_unread, setsmad_unread, setlab_unread, setdiagnoses_unread,
    setclinic_setup_modal, setConsultationBadge
  } = useStore()

  // SignalR video qo'ng'iroq — faqat Admin/Direktor/Shifokor uchun ulanadi
  const videoEnabled = !!user_id && [2, 3, 4].includes(user?.roleId)
  useVideoSignalR(videoEnabled)

  // SignalR konsultatsiya bildirishnomalari — faqat Admin/Direktor/Shifokor uchun
  useConsultationSignalR(videoEnabled)
  useAnalysisSignalR(!!user_id)

  const [first_load, setfirst_load] = useState(false)
  const navigate = useNavigate()
  const location = useLocation()
  // QR kod orqali ochiladigan ommaviy tasdiqlash sahifasi: /verify/{token}
  const isPublicVerify = location.pathname.startsWith('/verify/')
  // Online do'kon — tizimga kirgan-kirmaganidan qat'i nazar bir xil ochiladi
  const isShop = location.pathname === '/shop'
  const publicPaths = ['/', '/login', '/register', '/reset-password', '/shop']
  const isPublicPath = publicPaths.includes(location.pathname)

  // Boshlang'ich yuklanish: faqat user yuklanmagan bo'lsa fetch qilish
  useEffect(() => {
    const token = getTokenAccess()
    if (isPublicVerify) {
      setfirst_load(true)
      return
    }
    if (token != null) {
      if (user == null) {
        getUserData()
      }
    } else {
      if (!isPublicPath) {
        // Token yo'q (muddati tugagan yoki chiqib ketilgan) — landing
        // sahifa emas, KIRISH sahifasi ochiladi: foydalanuvchi kabinetda
        // ishlayotgan edi, unga kirish tugmasini qidirtirish kerak emas
        navigate(`${LOGIN_PATH}?session=expired`)
      }
      setfirst_load(true)
    }
  }, [isPublicVerify, isPublicPath, user, user_id])

  // AdminModal yopilgandan keyin: user ma'lumotlarini yangilash va shifoxona setupni tekshirish
  useEffect(() => {
    if (!open_admin_modal && user != null) {
      getUserData(true)
    }
  }, [open_admin_modal])

  /**
   * Shifoxona setup kerakmi yoki yo'q tekshirish.
   * Faqat Admin (2) va Direktor (3) uchun.
   */
  const checkClinicSetup = (userData) => {
    const isAdmin = userData?.roleId === 2 || userData?.roleId === 3
    if (!isAdmin) return

    // Profil to'ldirilgan bo'lsa
    const profileDone = userData?.doctor?.firstName != null &&
      userData?.doctor?.firstName?.trim() !== ''
    if (!profileDone) return  // Avval profil to'ldirilsin (AdminModal ko'rsatadi)

    // Shifoxona asosiy ma'lumotlari bormi?
    const clinicName = userData?.clinic?.clinicName
    const address = userData?.clinic?.clinicDetail?.address
    const clinicDone = clinicName && clinicName.trim() !== '' &&
      address && address.trim() !== ''

    if (!clinicDone) {
      setclinic_setup_modal(true)
    }
  }

  const getUserData = async (isRefresh = false) => {
    try {
      const res = await get_user_data()
      setuser(res.data)
      setuser_id(res.data.id)
      setfirst_load(true)

      // Shifokor profili to'ldirilmagan bo'lsa — AdminModal ochish
      if (res.data.doctor == null || res.data.doctor.firstName == null ||
        res.data.doctor.firstName.trim() === '') {
        setopen_admin_modal(true)
      } else {
        // Profil to'liq — shifoxona setup ni tekshirish
        checkClinicSetup(res.data)
      }

      // Shifokor/hamshira uchun ko'rilmagan tahlillar sonini yuklash
      if (res.data.roleId === 4 || res.data.roleId === 5) {
        fetchUnreadCounts()
      }

      if ([2, 3, 4].includes(res.data.roleId)) {
        fetchConsultationBadgeCounts()
      }
    } catch (err) {
      // Faqat boshlang'ich yuklashda token muammosi bo'lsa — kirish
      // sahifasiga yo'naltir (401 bo'lsa interceptor buni allaqachon
      // qiladi; bu yerda tarmoq uzilishi kabi holatlar qoladi)
      if (!isRefresh) {
        if (!isPublicPath) {
          navigate(LOGIN_PATH)
        }
        setfirst_load(true)
      }
    }
  }

  const fetchUnreadCounts = async () => {
    try {
      const res = await get_unviewed_counts();
      const data = res.data;
      setecg_unread(data.ecg || 0);
      setholter_unread(data.holter || 0);
      setsmad_unread(data.smad || 0);
      setlab_unread(data.lab || 0);
      setdiagnoses_unread(data.diagnoses || 0);
    } catch {
      // Badge sonlari ikkinchi darajali — xatolik foydalanuvchiga ko'rsatilmaydi,
      // lekin jimgina yutib yuborilmaydi ham: interceptor uni allaqachon log qiladi.
      setecg_unread(0); setholter_unread(0); setsmad_unread(0);
      setlab_unread(0); setdiagnoses_unread(0);
    }
  }

  const fetchConsultationBadgeCounts = async () => {
    try {
      const res = await getConsultationBadgeCounts();
      setConsultationBadge(res.data || {});
    } catch {
      // Konsultatsiya badge'lari ikkinchi darajali — nolga tushiriladi
      setConsultationBadge({});
    }
  }

  return (
    <>
      {first_load && (
        <div className="main_app">
          {isPublicVerify ? <ConsultationVerificationPage />
            : isShop ? <ShopPage />
            : user_id == null ? <Auth /> : <Main />}
          {loader ? <Loader /> : <></>}
        </div>
      )}
      {/* Shifoxona ma'lumotlari setup modali (2-qadam onboarding) */}
      <ClinicSetupModal />
      {/* Fon rejimidagi tahlillar float paneli */}
      {user_id != null && <AnalysisProgressFloat />}
      {/* Kiruvchi video qo'ng'iroq modali */}
      <IncomingCallModal />
    </>
  )
}
