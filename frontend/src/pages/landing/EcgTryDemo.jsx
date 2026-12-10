import React, { useCallback, useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { useGoogleReCaptcha } from 'react-google-recaptcha-v3';
import {
  FiAlertTriangle, FiArrowRight, FiCheck, FiClock, FiCpu, FiEyeOff, FiFileText,
  FiLock, FiRefreshCw, FiRepeat, FiUploadCloud, FiX,
} from 'react-icons/fi';
import AnalysisResultBody from '../../components/results/AnalysisResultBody';
import { ecg_demo_analyze } from '../../host/requests/EcgDemoRequest';
import './EcgTryDemo.css';

/**
 * Landing: «EKG ni sinab ko'ring» — loginsiz EKG rasm tahlili.
 *
 * Platformadagi EKG RASM tahlili bilan bir xil AI (backend `EcgDemoController`
 * → Python `/api/demo/ecg-analyze`), natija ham o'sha `AnalysisResultBody`
 * bilan chiziladi. Farqi: hech narsa saqlanmaydi, bemor ma'lumoti so'ralmaydi,
 * natijani yuklab olish/chop etish yo'q (PDF tugmasi yo'q, matnni belgilash
 * va chop etish o'chirilgan, natija ustida «DEMO» suv belgisi).
 */

const MAX_BYTES = 15 * 1024 * 1024; // backend `EcgDemoController.MaxUploadBytes` bilan bir xil
const ACCEPT = ['image/jpeg', 'image/png'];
/** Taxminiy davomiylik (s) — progress chizig'i uchun; haqiqiy vaqt 1–3 daqiqa. */
const EXPECTED_SECONDS = 120;

const LANGS = [
  { value: 'uz', label: "O'zbekcha", short: 'UZ' },
  { value: 'ru', label: 'Русский', short: 'RU' },
  { value: 'en', label: 'English', short: 'EN' },
];

const TRUST = [
  { icon: <FiLock />, label: 'Rasm va natija saqlanmaydi' },
  { icon: <FiEyeOff />, label: 'Bemor ma’lumoti kerak emas' },
  { icon: <FiCpu />, label: 'Platformadagi AI bilan bir xil' },
  { icon: <FiClock />, label: 'Natija 30 soniyada' },
];

const TIPS = [
  '12 ta tarmoq to‘liq ko‘rinsin',
  'Rasm tekis, yorug‘ va tiniq bo‘lsin',
  'Bemor ismi bo‘lsa — qirqib tashlang',
];

const STEPS = [
  { at: 0, label: 'Rasm sifati tekshirilmoqda' },
  { at: 8, label: 'AI EKG tasmasini o‘qimoqda' },
  { at: 45, label: 'Ritm, intervallar va ST–T baholanmoqda' },
  { at: 100, label: 'Xulosa va tavsiyalar yozilmoqda' },
];

const PLATFORM_EXTRAS = ['PDF hisobot', 'Bemor kartasi', 'Shifokor xulosasi', 'Dinamika va kompleks AI'];

/** Monitor tasmasi — ikki nusxa yonma-yon, siljib cheksiz aylanadi. */
const BEAT = 'l40 0 l8 -10 l8 10 l10 0 l6 12 l8 -62 l8 74 l6 -24 l16 0 l12 -14 l14 14 l44 0';
const TRACE = `M0 70 ${Array.from({ length: 4 }, () => BEAT).join(' ')}`;

function errorMessage(err) {
  const status = err?.response?.status;
  const serverMessage = err?.response?.data?.message;
  if (serverMessage) return serverMessage;
  if (status === 429) return "So'rovlar soni chegaradan oshdi. Birozdan so'ng qayta urinib ko'ring.";
  if (status === 413) return 'Rasm hajmi 15 MB dan oshmasin.';
  if (err?.code === 'ECONNABORTED') return "Javob juda uzoq kechikdi. Qayta urinib ko'ring.";
  if (!err?.response) return "Serverga ulanib bo'lmadi. Internetni tekshiring.";
  return "Tahlil qilib bo'lmadi. Qayta urinib ko'ring.";
}

function useElapsed(running) {
  const [seconds, setSeconds] = useState(0);
  useEffect(() => {
    if (!running) return undefined;
    setSeconds(0);
    const started = Date.now();
    const id = window.setInterval(() => setSeconds(Math.floor((Date.now() - started) / 1000)), 1000);
    return () => window.clearInterval(id);
  }, [running]);
  return seconds;
}

function formatElapsed(total) {
  const m = Math.floor(total / 60);
  const s = total % 60;
  return `${m}:${String(s).padStart(2, '0')}`;
}

function formatSize(bytes) {
  return bytes >= 1024 * 1024 ? `${(bytes / 1024 / 1024).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1024))} KB`;
}

/** Bo'sh holat: natija qanday ko'rinishini xira «arvoh» shaklda ko'rsatadi. */
function GhostResult() {
  return (
    <div className="etd-ghost">
      <div className="etd-ghost-sheet" aria-hidden="true">
        <div className="etd-ghost-hero">
          <span className="etd-ghost-pill" />
          <span className="etd-ghost-line w-90" />
          <span className="etd-ghost-line w-70" />
        </div>
        <div className="etd-ghost-block">
          <span className="etd-ghost-line w-30 is-dark" />
          <span className="etd-ghost-line w-80" />
          <span className="etd-ghost-line w-60" />
        </div>
        <div className="etd-ghost-grid">
          {Array.from({ length: 6 }, (_, i) => (
            <div key={i}><span className="etd-ghost-line w-50" /><span className="etd-ghost-line w-70 is-dark" /></div>
          ))}
        </div>
      </div>
      <div className="etd-ghost-badge">
        <span className="etd-ghost-icon"><FiFileText /></span>
        <strong>AI xulosasi shu yerda paydo bo‘ladi</strong>
        <p>Yakuniy xulosa · aniqlangan o‘zgarishlar · raqamli o‘lchovlar · tavsiyalar</p>
      </div>
    </div>
  );
}

function Monitor({ elapsed, currentStep }) {
  const progress = Math.min(95, Math.round((elapsed / EXPECTED_SECONDS) * 100));
  return (
    <div className="etd-loading">
      <div className="etd-monitor">
        <div className="etd-monitor-top">
          <span className="etd-live"><i /> AI tahlil qilmoqda</span>
          <span className="etd-timer">{formatElapsed(elapsed)}</span>
        </div>
        <div className="etd-monitor-screen" aria-hidden="true">
          <svg className="etd-trace" viewBox="0 0 1440 120" preserveAspectRatio="none">
            <path d={TRACE} />
            <path d={TRACE} transform="translate(720 0)" />
          </svg>
        </div>
        <div className="etd-progress" role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={progress}>
          <span style={{ width: `${progress}%` }} />
        </div>
      </div>

      <ol className="etd-steps">
        {STEPS.map((step, i) => (
          <li key={step.label} className={i < currentStep ? 'is-done' : i === currentStep ? 'is-active' : ''}>
            <span className="etd-step-dot">{i < currentStep ? <FiCheck /> : i + 1}</span>
            <span>{step.label}</span>
          </li>
        ))}
      </ol>
      <p className="etd-hint">Odatda 30 soniya davom etadi — sahifani yopmang.</p>
    </div>
  );
}

export default function EcgTryDemo() {
  const { executeRecaptcha } = useGoogleReCaptcha();
  const inputRef = useRef(null);
  const abortRef = useRef(null);
  const outputRef = useRef(null);

  const [file, setFile] = useState(null);
  const [preview, setPreview] = useState(null);
  const [lang, setLang] = useState('uz');
  const [dragging, setDragging] = useState(false);
  const [status, setStatus] = useState('idle'); // idle | loading | done | error
  const [result, setResult] = useState(null);
  const [error, setError] = useState('');
  const [resultLang, setResultLang] = useState('uz');
  // Shu rasm bilan qayta urinish mantiqiymi (tarmoq/server xatosi) yoki rasmni almashtirish kerakmi (400/403/422)
  const [retryable, setRetryable] = useState(false);

  const loading = status === 'loading';
  const elapsed = useElapsed(loading);
  const currentStep = STEPS.reduce((acc, step, i) => (elapsed >= step.at ? i : acc), 0);

  // Rasm havolasi faqat brauzer xotirasida — serverda saqlanmaydi
  useEffect(() => () => { if (preview) URL.revokeObjectURL(preview); }, [preview]);
  useEffect(() => () => abortRef.current?.abort(), []);

  const openPicker = () => { if (!loading) inputRef.current?.click(); };

  const pickFile = useCallback((picked) => {
    if (!picked) return;
    if (!ACCEPT.includes(picked.type)) {
      setError('Faqat EKG rasmi (JPG yoki PNG) yuklang.');
      setStatus('error');
      return;
    }
    if (picked.size > MAX_BYTES) {
      setError('Rasm hajmi 15 MB dan oshmasin.');
      setStatus('error');
      return;
    }
    setFile(picked);
    setPreview(URL.createObjectURL(picked));
    setResult(null);
    setError('');
    setStatus('idle');
  }, []);

  const reset = () => {
    abortRef.current?.abort();
    setFile(null);
    setPreview(null);
    setResult(null);
    setError('');
    setStatus('idle');
    if (inputRef.current) inputRef.current.value = '';
  };

  const analyze = async () => {
    if (!file || loading) return;
    setStatus('loading');
    setError('');
    setResult(null);
    // Telefonda natija paneli yuklash formasining ostida — jarayon ko'rinsin
    if (window.matchMedia('(max-width: 960px)').matches) {
      outputRef.current?.scrollIntoView({ behavior: 'smooth', block: 'start' });
    }

    let token;
    try {
      token = executeRecaptcha ? await executeRecaptcha('ecg_demo') : undefined;
    } catch {
      token = undefined; // server o'zi rad etadi va sababini aytadi
    }

    const controller = new AbortController();
    abortRef.current = controller;
    try {
      const res = await ecg_demo_analyze(file, lang, token, controller.signal);
      setResult(res.data?.result ?? null);
      setResultLang(lang);
      setStatus('done');
    } catch (err) {
      if (controller.signal.aborted) return;
      const code = err?.response?.status;
      setRetryable(!code || code >= 500 || code === 429);
      setError(errorMessage(err));
      setStatus('error');
    }
  };

  const onDrop = (event) => {
    event.preventDefault();
    setDragging(false);
    if (loading) return;
    pickFile(event.dataTransfer.files?.[0]);
  };

  const blockCopy = (event) => event.preventDefault();
  const langLabel = LANGS.find((item) => item.value === resultLang)?.short;

  return (
    <section className="landing-section etd" id="sinab-korish">
      <div className="etd-bg" aria-hidden="true" />
      <div className="landing-container">
        <div className="landing-head reveal">
          <span className="landing-eyebrow">Bepul demo · ro‘yxatdan o‘tmasdan</span>
          <h2 className="landing-title">
            EKG rasmingizni yuklang — <span>AI xulosasini ko‘ring</span>
          </h2>
          <p className="landing-subtitle">
            Shifokorlar platformada ishlatadigan AI tahlilining o‘zi. Telefon yoki skaner orqali olingan
            EKG tasmasi rasmi yetarli.
          </p>
        </div>

        <ul className="etd-trust reveal" data-delay="1">
          {TRUST.map((item) => (
            <li key={item.label}>{item.icon}{item.label}</li>
          ))}
        </ul>

        <div className="etd-window reveal" data-delay="2">
          <div className="etd-window-bar">
            <span className="etd-dots"><i /><i /><i /></span>
            <b>nmed.uz · EKG AI demo</b>
            <span className="etd-window-lock"><FiLock /> Saqlanmaydi</span>
          </div>

          <div className="etd-grid">
            {/* ── Chap: yuklash ── */}
            <div className="etd-side">
              <div className="etd-side-inner">
                <div className="etd-step-head"><span>1</span> EKG rasmi</div>

                {preview ? (
                  <div className="etd-file-card">
                    <div className="etd-file-image">
                      <img src={preview} alt="Yuklangan EKG" />
                      {loading && <span className="etd-scan" aria-hidden="true" />}
                    </div>
                    <div className="etd-file-meta">
                      <div>
                        <strong title={file?.name}>{file?.name}</strong>
                        <small>{file ? formatSize(file.size) : ''}</small>
                      </div>
                      {!loading && (
                        <div className="etd-file-actions">
                          <button type="button" onClick={openPicker} title="Boshqa rasm tanlash">
                            <FiRepeat /> Almashtirish
                          </button>
                          <button type="button" className="is-icon" onClick={reset} aria-label="Rasmni olib tashlash">
                            <FiX />
                          </button>
                        </div>
                      )}
                    </div>
                  </div>
                ) : (
                  <div
                    className={`etd-drop ${dragging ? 'is-dragging' : ''}`}
                    onDragOver={(e) => { e.preventDefault(); if (!loading) setDragging(true); }}
                    onDragLeave={() => setDragging(false)}
                    onDrop={onDrop}
                    onClick={openPicker}
                    role="button"
                    tabIndex={0}
                    onKeyDown={(e) => {
                      if (e.key === 'Enter' || e.key === ' ') {
                        e.preventDefault();
                        openPicker();
                      }
                    }}
                  >
                    <span className="etd-drop-icon"><FiUploadCloud /></span>
                    <strong>Rasmni shu yerga tashlang</strong>
                    <span className="etd-drop-sub">yoki <u>faylni tanlang</u></span>
                    <span className="etd-drop-formats">JPG · PNG · 15 MB gacha</span>
                  </div>
                )}

                <input
                  ref={inputRef}
                  type="file"
                  accept=".jpg,.jpeg,.png,image/jpeg,image/png"
                  hidden
                  onChange={(e) => { pickFile(e.target.files?.[0]); e.target.value = ''; }}
                />

                <ul className="etd-tips">
                  {TIPS.map((tip) => <li key={tip}><FiCheck /> {tip}</li>)}
                </ul>

                <div className="etd-step-head"><span>2</span> Xulosa tili</div>
                <div className="etd-lang" role="radiogroup" aria-label="Xulosa tili">
                  {LANGS.map((item) => (
                    <button
                      key={item.value}
                      type="button"
                      role="radio"
                      aria-checked={lang === item.value}
                      className={lang === item.value ? 'is-active' : ''}
                      disabled={loading}
                      onClick={() => setLang(item.value)}
                    >
                      {item.label}
                    </button>
                  ))}
                </div>

                <button
                  type="button"
                  className={`etd-submit ${loading ? 'is-busy' : ''}`}
                  disabled={!file || loading}
                  onClick={analyze}
                >
                  {loading
                    ? <><FiRefreshCw className="etd-spin" /> Tahlil qilinmoqda…</>
                    : <><FiCpu /> {status === 'done' ? 'Qayta tahlil qilish' : 'AI bilan tahlil qilish'}</>}
                </button>
                {!file && <p className="etd-submit-hint">Avval EKG rasmini yuklang</p>}
              </div>
            </div>

            {/* ── O'ng: natija ── */}
            <div className="etd-stage" aria-live="polite" ref={outputRef}>
              {status === 'idle' && <GhostResult />}

              {loading && <Monitor elapsed={elapsed} currentStep={currentStep} />}

              {status === 'error' && (
                <div className="etd-error">
                  <span className="etd-error-icon"><FiAlertTriangle /></span>
                  <strong>Tahlil bajarilmadi</strong>
                  <p>{error}</p>
                  <div className="etd-error-actions">
                    {file && retryable && (
                      <button type="button" className="etd-btn etd-btn-primary" onClick={analyze}>
                        <FiRefreshCw /> Qayta urinish
                      </button>
                    )}
                    <button
                      type="button"
                      className={`etd-btn ${file && retryable ? '' : 'etd-btn-primary'}`}
                      onClick={openPicker}
                    >
                      <FiRepeat /> {file ? 'Boshqa rasm' : 'Rasm tanlash'}
                    </button>
                  </div>
                </div>
              )}

              {status === 'done' && result && (
                <div className="etd-result">
                  <div className="etd-result-head">
                    <div>
                      <span className="etd-result-kicker">AI xulosasi</span>
                      <strong>EKG tahlili natijasi</strong>
                    </div>
                    <div className="etd-result-tags">
                      <span>{langLabel}</span>
                      <span className="is-demo">Demo · saqlanmaydi</span>
                    </div>
                  </div>

                  <div
                    className="etd-protected"
                    onCopy={blockCopy}
                    onCut={blockCopy}
                    onContextMenu={blockCopy}
                    onDragStart={blockCopy}
                  >
                    <AnalysisResultBody kind="ecg" result={result} image={null} />
                  </div>

                  <p className="etd-disclaimer">
                    <FiAlertTriangle />
                    Bu AI tomonidan tayyorlangan namunaviy xulosa — tashxis emas va shifokor ko‘rigining
                    o‘rnini bosmaydi. Natija hech qayerda saqlanmaydi va yuklab olinmaydi.
                  </p>

                  <div className="etd-cta">
                    <div>
                      <strong>Klinikangizda to‘liq ishlating</strong>
                      <ul>{PLATFORM_EXTRAS.map((item) => <li key={item}><FiCheck /> {item}</li>)}</ul>
                    </div>
                    <div className="etd-cta-actions">
                      <Link className="etd-btn etd-btn-primary" to="/register">
                        Ro‘yxatdan o‘tish <FiArrowRight />
                      </Link>
                      <button type="button" className="etd-btn etd-btn-ghost" onClick={reset}>
                        <FiRepeat /> Boshqa rasm
                      </button>
                    </div>
                  </div>
                </div>
              )}
            </div>
          </div>
        </div>
      </div>
    </section>
  );
}
