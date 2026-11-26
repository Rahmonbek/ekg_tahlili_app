import React, { useEffect, useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { Form, Input, InputNumber, Modal } from 'antd';
import {
  FiArrowLeft, FiCheck, FiCheckCircle, FiClock, FiCpu, FiHardDrive, FiPhoneCall,
  FiShield, FiShoppingBag, FiUploadCloud, FiWifi, FiZap,
} from 'react-icons/fi';
import '../LandingPage.css';
import './ShopPage.css';
import logo from '../../images/logo.png';
import PhoneInput from '../../components/shared/PhoneInput';
import { useStore } from '../../store/Store';
import { shop_create_order, shop_products } from '../../host/requests/ShopRequest';
import useDocumentTitle from '../../tools/useDocumentTitle';

import adapterGraphite from '../../images/shop/adapter-graphite.webp';
import adapterWhite from '../../images/shop/adapter-white.webp';
import ecgGraphite from '../../images/shop/ecg-graphite.webp';
import ecgWhite from '../../images/shop/ecg-white.webp';
import holterGraphite from '../../images/shop/holter-graphite.webp';
import holterWhite from '../../images/shop/holter-white.webp';
import smadGraphite from '../../images/shop/smad-graphite.webp';
import smadWhite from '../../images/shop/smad-white.webp';

/*
 * Online do'kon (`/shop`) — ochiq sahifa, login talab qilinmaydi.
 * Narx va "sotuvda bormi" — backend `ShopCatalog` (GET api/shop/products);
 * quyidagi ro'yxat rasm/matn va server javob bermasa zaxira narxlar uchun.
 * Buyurtma — so'rov: SuperAdmin `/sa/shop` da ko'rib mijoz bilan bog'lanadi.
 */

const COLORS = {
  graphite: { label: 'Grafit', swatch: '#3b434b' },
  white: { label: 'Oq', swatch: '#f3f6f6' },
};

const PRODUCTS = [
  {
    code: 'adapter',
    name: 'NMED Adapter',
    kicker: 'Universal ulash moduli',
    description:
      'EKG, Holter va SMAD apparatingizga ulanadi va tekshiruv natijasini qo‘lda yuklamasdan to‘g‘ridan-to‘g‘ri NMED platformasiga yuboradi.',
    price: 439999,
    available: true,
    images: { graphite: adapterGraphite, white: adapterWhite },
  },
  {
    code: 'ecg',
    name: 'EKG apparati',
    kicker: '12 kanalli elektrokardiograf',
    description: 'Termoprinterli EKG apparati NMED Adapter bilan to‘plamda — yozuv darhol platformaga tushadi.',
    price: 4999999,
    available: false,
    images: { graphite: ecgGraphite, white: ecgWhite },
  },
  {
    code: 'holter',
    name: 'Holter monitori',
    kicker: 'Sutkalik EKG monitoringi',
    description: 'Ko‘chma Holter qayd qilgichi, g‘ilof va elektrodlar — NMED Adapter bilan to‘plamda.',
    price: 3999999,
    available: false,
    images: { graphite: holterGraphite, white: holterWhite },
  },
  {
    code: 'smad',
    name: 'SMAD apparati',
    kicker: 'Sutkalik arterial bosim monitoringi',
    description: 'Manjetli SMAD qayd qilgichi va g‘ilof — NMED Adapter bilan to‘plamda.',
    price: 3499999,
    available: false,
    images: { graphite: smadGraphite, white: smadWhite },
  },
];

const ADAPTER_PORTS = [
  { icon: <FiZap />, title: 'USB-C 5V', text: 'Quvvat manbai' },
  { icon: <FiShield />, title: 'USB va RS-232', text: 'Galvanik izolyatsiyalangan portlar' },
  { icon: <FiWifi />, title: 'LAN (RJ-45)', text: 'Klinika tarmog‘iga ulanish' },
  { icon: <FiHardDrive />, title: 'microSD', text: 'Mahalliy xotira' },
];

const STEPS = [
  {
    icon: <FiCpu />,
    title: 'Apparatga ulang',
    text: 'Adapter apparatning USB yoki Serial portiga, LAN orqali esa klinika tarmog‘iga ulanadi.',
  },
  {
    icon: <FiUploadCloud />,
    title: 'Natija o‘zi yuboriladi',
    text: 'Tekshiruv tugashi bilan adapter natijani platformaga yuboradi — fayl saqlash va yuklash shart emas.',
  },
  {
    icon: <FiCheckCircle />,
    title: 'AI xulosa tayyor',
    text: 'Natija bemor kartasiga tushadi va NMED AI uni tahlil qiladi — shifokor xulosani darhol ko‘radi.',
  },
];

const formatSum = (value) => Math.round(Number(value)).toLocaleString('ru-RU');

/** Ikki rangdagi rasm: ikkalasi ustma-ust, tanlangani ko'rinadi (silliq almashadi). */
function ProductImage({ product, color, className = '' }) {
  return (
    <div className={`shop-image ${className}`}>
      {Object.entries(product.images).map(([key, src]) => (
        <img
          key={key}
          src={src}
          alt={`${product.name} — ${COLORS[key].label.toLowerCase()} rang`}
          loading={key === color ? 'eager' : 'lazy'}
          className={key === color ? 'is-active' : ''}
          aria-hidden={key !== color}
        />
      ))}
    </div>
  );
}

function ColorPicker({ value, onChange, colors, compact = false }) {
  return (
    <div className={`shop-colors ${compact ? 'is-compact' : ''}`} role="radiogroup" aria-label="Rang">
      {colors.map((key) => (
        <button
          key={key}
          type="button"
          role="radio"
          aria-checked={value === key}
          className={`shop-color ${value === key ? 'is-active' : ''}`}
          onClick={() => onChange(key)}
          title={COLORS[key].label}
        >
          <span className="shop-color-dot" style={{ background: COLORS[key].swatch }} />
          {!compact && <span>{COLORS[key].label}</span>}
        </button>
      ))}
    </div>
  );
}

function ShopHeader({ loggedIn }) {
  return (
    <header className="shop-header">
      <div className="landing-container shop-header-inner">
        <Link className="landing-brand" to="/">
          <span className="landing-brand-mark">
            <img src={logo} alt="NMED" />
          </span>
          <span className="landing-brand-text">NMED</span>
          <span className="shop-header-tag">Do‘kon</span>
        </Link>
        <nav className="shop-header-links">
          <Link to="/" aria-label="Bosh sahifa"><FiArrowLeft /> <span>Bosh sahifa</span></Link>
        </nav>
        <Link className="landing-btn landing-btn-primary landing-btn-sm" to={loggedIn ? '/' : '/login'}>
          {loggedIn ? 'Kabinetga' : 'Kirish'}
        </Link>
      </div>
    </header>
  );
}

function OrderModal({ product, color, onClose }) {
  const [form] = Form.useForm();
  const { user } = useStore();
  const [sending, setSending] = useState(false);
  const [error, setError] = useState(null);
  const [done, setDone] = useState(null);
  const [selectedColor, setSelectedColor] = useState(color);
  const quantity = Form.useWatch('quantity', form) ?? 1;

  // Tizimga kirgan xodim uchun maydonlar oldindan to'ldiriladi
  const initialValues = useMemo(() => {
    const doctor = user?.doctor;
    const name = [doctor?.lastName ?? user?.lastName, doctor?.firstName ?? user?.firstName].filter(Boolean).join(' ');
    const phone = String(user?.phone ?? '').replace(/\D/g, '');
    return {
      clinicName: user?.clinic?.clinicName ?? '',
      fullName: name,
      phone: phone.length === 12 ? `+${phone}` : '',
      quantity: 1,
      website: '',
    };
  }, [user]);

  const submit = async (values) => {
    setSending(true);
    setError(null);
    try {
      const res = await shop_create_order({
        productCode: product.code,
        color: selectedColor,
        quantity: values.quantity,
        clinicName: values.clinicName,
        fullName: values.fullName,
        phone: values.phone,
        website: values.website,
      });
      setDone(res.data);
    } catch (err) {
      const status = err?.response?.status;
      setError(
        status === 429
          ? 'So‘rovlar soni ko‘payib ketdi. Bir necha daqiqadan keyin qayta urinib ko‘ring.'
          : err?.response?.data?.message || 'So‘rovni yuborib bo‘lmadi. Internet aloqasini tekshirib, qayta urinib ko‘ring.'
      );
    } finally {
      setSending(false);
    }
  };

  return (
    <Modal
      open
      onCancel={onClose}
      footer={null}
      width={560}
      centered
      destroyOnHidden
      rootClassName="shop-modal"
      title={done ? null : 'Buyurtma berish'}
    >
      {done ? (
        <div className="shop-done">
          <span className="shop-done-icon"><FiCheck /></span>
          <h3>So‘rovingiz qabul qilindi</h3>
          {done.id > 0 && <p className="shop-done-number">Buyurtma raqami: <b>№{done.id}</b></p>}
          <p>
            Mutaxassisimiz tez orada ko‘rsatilgan raqamga qo‘ng‘iroq qilib, apparatingizga moslik,
            to‘lov va yetkazib berishni kelishib oladi.
          </p>
          <button type="button" className="landing-btn landing-btn-primary" onClick={onClose}>
            Yaxshi
          </button>
        </div>
      ) : (
        <>
          <div className="shop-order-product">
            <ProductImage product={product} color={selectedColor} className="is-thumb" />
            <div>
              <strong>{product.name}</strong>
              <span>{product.kicker}</span>
              <ColorPicker value={selectedColor} onChange={setSelectedColor} colors={Object.keys(product.images)} />
            </div>
          </div>

          <Form form={form} layout="vertical" initialValues={initialValues} onFinish={submit} requiredMark={false}>
            <Form.Item
              name="clinicName"
              label="Klinika nomi"
              rules={[{ required: true, whitespace: true, min: 2, message: 'Klinika nomini kiriting' }]}
            >
              <Input maxLength={200} placeholder="Masalan: Shifo Med klinikasi" autoComplete="organization" />
            </Form.Item>
            <Form.Item
              name="fullName"
              label="Ism va familiya"
              rules={[{ required: true, whitespace: true, min: 3, message: 'Ism va familiyani kiriting' }]}
            >
              <Input maxLength={120} placeholder="Familiya Ism" autoComplete="name" />
            </Form.Item>
            <div className="shop-form-row">
              <Form.Item
                name="phone"
                label="Telefon raqam"
                getValueFromEvent={(e) => e.target.value}
                rules={[{
                  validator: (_, v) => (String(v ?? '').replace(/\D/g, '').length === 12
                    ? Promise.resolve()
                    : Promise.reject(new Error('Telefon raqamni to‘liq kiriting'))),
                }]}
              >
                <PhoneInput autoComplete="tel" />
              </Form.Item>
              <Form.Item name="quantity" label="Soni" rules={[{ required: true, message: 'Sonini kiriting' }]}>
                <InputNumber min={1} max={50} precision={0} style={{ width: '100%' }} />
              </Form.Item>
            </div>
            {/* Yashirin maydon: odam ko'rmaydi, bot to'ldiradi */}
            <Form.Item name="website" className="shop-hp" aria-hidden>
              <Input tabIndex={-1} autoComplete="off" />
            </Form.Item>

            <div className="shop-order-total">
              <span>Jami</span>
              <b>{formatSum(product.price * (Number(quantity) || 1))} so‘m</b>
            </div>

            {error && <div className="shop-order-error" role="alert">{error}</div>}

            <button type="submit" className="landing-btn landing-btn-primary shop-order-submit" disabled={sending}>
              {sending ? 'Yuborilmoqda…' : 'So‘rov yuborish'}
            </button>
            <p className="shop-order-note">
              Hozir to‘lov olinmaydi — mutaxassisimiz qo‘ng‘iroq qilib, buyurtmani tasdiqlaydi.
            </p>
          </Form>
        </>
      )}
    </Modal>
  );
}

function KitCard({ product, onPick }) {
  const [color, setColor] = useState('graphite');
  return (
    <article className="shop-card">
      <div className="shop-card-media">
        <ProductImage product={product} color={color} />
        {product.available
          ? <span className="shop-badge is-available"><FiCheck /> Sotuvda</span>
          : <span className="shop-badge is-soon"><FiClock /> Tez kunda</span>}
      </div>
      <div className="shop-card-body">
        <div className="shop-card-top">
          <span className="shop-card-kicker">{product.kicker}</span>
          <ColorPicker value={color} onChange={setColor} colors={Object.keys(product.images)} compact />
        </div>
        <h3>{product.name} <small>+ NMED Adapter</small></h3>
        <p>{product.description}</p>
        <div className="shop-card-foot">
          <div className="shop-price">
            <b>{formatSum(product.price)}</b>
            <span>so‘m</span>
          </div>
          {product.available ? (
            <button type="button" className="landing-btn landing-btn-primary landing-btn-sm" onClick={() => onPick(product, color)}>
              Buyurtma berish
            </button>
          ) : (
            <span className="shop-soon-note">Sotuvga tez orada chiqadi</span>
          )}
        </div>
      </div>
    </article>
  );
}

export default function ShopPage() {
  useDocumentTitle('Do‘kon');
  const { user_id } = useStore();
  const [catalog, setCatalog] = useState(PRODUCTS);
  const [adapterColor, setAdapterColor] = useState('graphite');
  const [order, setOrder] = useState(null);

  useEffect(() => {
    window.scrollTo(0, 0);
    let alive = true;
    shop_products()
      .then((res) => {
        if (!alive || !Array.isArray(res.data)) return;
        // Narx va mavjudlik serverdan; rasm va matn — shu yerdan
        setCatalog(PRODUCTS.map((p) => {
          const remote = res.data.find((r) => r.code === p.code);
          return remote ? { ...p, price: remote.price, available: remote.available } : p;
        }));
      })
      .catch(() => {
        // Server javob bermadi — zaxira narxlar ko'rsatilaveradi
      });
    return () => {
      alive = false;
    };
  }, []);

  const adapter = catalog.find((p) => p.code === 'adapter');
  const kits = catalog.filter((p) => p.code !== 'adapter');

  return (
    <div className="landing-page-shell shop-page">
      <ShopHeader loggedIn={user_id != null} />

      <main>
        <section className="shop-hero">
          <div className="landing-container">
            <div className="shop-hero-head">
              <span className="landing-eyebrow">NMED do‘kon</span>
              <h1>
                Apparatdan platformaga — <span className="shop-accent">bitta adapter bilan</span>
              </h1>
              <p>
                Har qanday EKG, Holter va SMAD apparatini NMED ga ulang: natijalar fayl saqlash va
                qo‘lda yuklashsiz, to‘g‘ridan-to‘g‘ri bemor kartasiga tushadi.
              </p>
            </div>

            <div className="shop-spotlight">
              <div className="shop-spotlight-media">
                <ProductImage product={adapter} color={adapterColor} />
                <span className="shop-badge is-available"><FiCheck /> Sotuvda</span>
              </div>

              <div className="shop-spotlight-info">
                <span className="shop-card-kicker">{adapter.kicker}</span>
                <h2>{adapter.name}</h2>
                <p>{adapter.description}</p>

                <div className="shop-spotlight-colors">
                  <span>Rang: <b>{COLORS[adapterColor].label}</b></span>
                  <ColorPicker value={adapterColor} onChange={setAdapterColor} colors={Object.keys(adapter.images)} />
                </div>

                <div className="shop-spotlight-price">
                  <b>{formatSum(adapter.price)}</b>
                  <span>so‘m</span>
                </div>

                {adapter.available ? (
                  <button
                    type="button"
                    className="landing-btn landing-btn-primary landing-btn-lg shop-spotlight-cta"
                    onClick={() => setOrder({ product: adapter, color: adapterColor })}
                  >
                    <FiShoppingBag /> Buyurtma berish
                  </button>
                ) : (
                  <span className="shop-badge is-soon"><FiClock /> Tez kunda</span>
                )}

                <ul className="shop-spotlight-perks">
                  <li><FiCheck /> EKG, Holter va SMAD apparatlari bilan ishlaydi</li>
                  <li><FiCheck /> Natija bemor kartasiga avtomatik tushadi</li>
                  <li><FiPhoneCall /> Ulash va sozlashda mutaxassis yordam beradi</li>
                </ul>
              </div>
            </div>

            <div className="shop-ports">
              {ADAPTER_PORTS.map((port) => (
                <div key={port.title} className="shop-port">
                  <span className="shop-port-icon">{port.icon}</span>
                  <div>
                    <strong>{port.title}</strong>
                    <span>{port.text}</span>
                  </div>
                </div>
              ))}
            </div>
          </div>
        </section>

        <section className="shop-section shop-section-alt">
          <div className="landing-container">
            <div className="shop-section-head">
              <span className="landing-eyebrow">Qanday ishlaydi</span>
              <h2>Uch qadamda raqamli diagnostika</h2>
            </div>
            <ol className="shop-steps">
              {STEPS.map((step, index) => (
                <li key={step.title} className="shop-step">
                  <span className="shop-step-num">{index + 1}</span>
                  <span className="shop-step-icon">{step.icon}</span>
                  <h3>{step.title}</h3>
                  <p>{step.text}</p>
                </li>
              ))}
            </ol>
          </div>
        </section>

        <section className="shop-section">
          <div className="landing-container">
            <div className="shop-section-head">
              <span className="landing-eyebrow">Adapter bilan to‘plamlar</span>
              <h2>Ulashga tayyor apparatlar</h2>
              <p>Apparat va NMED Adapter bitta to‘plamda — qutidan chiqarib, ishga tushiring. Ikki rangda.</p>
            </div>
            <div className="shop-grid">
              {kits.map((product) => (
                <KitCard
                  key={product.code}
                  product={product}
                  onPick={(p, c) => setOrder({ product: p, color: c })}
                />
              ))}
            </div>
          </div>
        </section>
      </main>

      <footer className="shop-footer">
        <div className="landing-container shop-footer-inner">
          <span>© 2026 NMED · nmed.uz</span>
          <Link to="/">Bosh sahifaga qaytish</Link>
        </div>
      </footer>

      {order && <OrderModal product={order.product} color={order.color} onClose={() => setOrder(null)} />}
    </div>
  );
}
