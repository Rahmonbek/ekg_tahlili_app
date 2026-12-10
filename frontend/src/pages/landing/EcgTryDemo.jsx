import React, { useCallback, useEffect, useRef, useState } from 'react';
import { Link } from 'react-router-dom';
import { useGoogleReCaptcha } from 'react-google-recaptcha-v3';
import {
  FiAlertTriangle, FiCheck, FiCpu, FiEyeOff, FiImage, FiLock, FiRefreshCw, FiUpload, FiX,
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
 * va chop etish o'chirilgan).
 */

const MAX_BYTES = 15 * 1024 * 1024; // backend `EcgDemoController.MaxUploadBytes` bilan bir xil
const ACCEPT = ['image/jpeg', 'image/png'];

const LANGS = [
  { value: 'uz', label: "O'zbekcha" },
  { value: 'ru', label: 'Русский' },
  { value: 'en', label: 'English' },
];

const STEPS = [
  { at: 0, label: 'Rasm tekshirilmoqda' },
  { at: 8, label: "AI EKG tasmasini o'qimoqda" },
  { at: 45, label: "Ritm, intervallar va ST o'zgarishlari baholanmoqda" },
  { at: 100, label: 'Xulosa tayyorlanmoqda' },
];

function errorMessage(err) {
  const status = err?.response?.status;
  const serverMessage = err?.response?.data?.message;
  if (serverMessage) return serverMessage;
  if (status === 429) return "So'rovlar soni chegaradan oshdi. Birozdan so'ng qayta urinib ko'ring.";
  if (status === 413) return "Rasm hajmi 15 MB dan oshmasin.";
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

  const loading = status === 'loading';
  const elapsed = useElapsed(loading);
  const currentStep = STEPS.reduce((acc, step, i) => (elapsed >= step.at ? i : acc), 0);

  // Rasm havolasi faqat brauzer xotirasida — serverda saqlanmaydi
  useEffect(() => () => { if (preview) URL.revokeObjectURL(preview); }, [preview]);
  useEffect(() => () => abortRef.current?.abort(), []);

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
    if (window.matchMedia('(max-width: 900px)').matches) {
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
      setStatus('done');
    } catch (err) {
      if (controller.signal.aborted) return;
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

  return (
    <section className="landing-section etd" id="sinab-korish">
      <div className="landing-container">
        <div className="landing-head reveal">
          <span className="landing-eyebrow">Bepul · ro‘yxatdan o‘tmasdan</span>
          <h2 className="landing-title">
            EKG rasmini yuklang — <span>AI xulosasini ko‘ring</span>
          </h2>
          <p className="landing-subtitle">
            Platformadagi bilan aynan bir xil AI tahlili. Rasm va natija saqlanmaydi, bemor
            ma’lumotlari so‘ralmaydi.
          </p>
        </div>

        <div className="etd-grid">
          {/* ── Chap: yuklash ── */}
          <div className="etd-panel etd-upload">
            <div
              className={`etd-drop ${dragging ? 'is-dragging' : ''} ${preview ? 'has-file' : ''}`}
              onDragOver={(e) => { e.preventDefault(); if (!loading) setDragging(true); }}
              onDragLeave={() => setDragging(false)}
              onDrop={onDrop}
              onClick={() => !loading && !preview && inputRef.current?.click()}
              role={preview ? undefined : 'button'}
              tabIndex={preview ? -1 : 0}
              onKeyDown={(e) => {
                if (!preview && (e.key === 'Enter' || e.key === ' ')) {
                  e.preventDefault();
                  inputRef.current?.click();
                }
              }}
            >
              {preview ? (
                <>
                  <img src={preview} alt="Yuklangan EKG" className="etd-preview" />
                  {!loading && (
                    <button type="button" className="etd-remove" onClick={reset} aria-label="Rasmni olib tashlash">
                      <FiX />
                    </button>
                  )}
                </>
              ) : (
                <div className="etd-drop-empty">
                  <span className="etd-drop-icon"><FiUpload /></span>
                  <strong>EKG rasmini shu yerga tashlang</strong>
                  <span>yoki bosib tanlang · JPG, PNG · 15 MB gacha</span>
                </div>
              )}
              <input
                ref={inputRef}
                type="file"
                accept=".jpg,.jpeg,.png,image/jpeg,image/png"
                hidden
                onChange={(e) => pickFile(e.target.files?.[0])}
              />
            </div>

            {file && (
              <div className="etd-file">
                <FiImage />
                <span title={file.name}>{file.name}</span>
                <small>{(file.size / 1024 / 1024).toFixed(1)} MB</small>
              </div>
            )}

            <div className="etd-lang" role="radiogroup" aria-label="Natija tili">
              <span className="etd-lang-label">Natija tili</span>
              <div className="etd-lang-options">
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
            </div>

            <button
              type="button"
              className="landing-btn landing-btn-primary landing-btn-lg etd-submit"
              disabled={!file || loading}
              onClick={analyze}
            >
              {loading ? <><FiRefreshCw className="etd-spin" /> Tahlil qilinmoqda…</> : <><FiCpu /> AI bilan tahlil qilish</>}
            </button>

            <ul className="etd-notes">
              <li><FiLock /> Rasm faqat tahlil vaqtida ishlatiladi, serverda saqlanmaydi</li>
              <li><FiEyeOff /> F.I.O., yosh yoki boshqa bemor ma’lumoti kerak emas</li>
              <li><FiCheck /> Rasmda bemor ismi bo‘lsa, yuklashdan oldin qirqib tashlang</li>
            </ul>
          </div>

          {/* ── O'ng: natija ── */}
          <div className="etd-panel etd-output" aria-live="polite" ref={outputRef}>
            {status === 'idle' && !result && (
              <div className="etd-empty">
                <span className="etd-empty-icon"><FiCpu /></span>
                <strong>Natija shu yerda chiqadi</strong>
                <p>
                  EKG tasmasining aniq, yorug‘ va to‘liq rasmini yuklang. AI ritm, yurak urish
                  tezligi, intervallar va ST–T o‘zgarishlarini baholab, xulosa va tavsiya beradi.
                </p>
              </div>
            )}

            {loading && (
              <div className="etd-loading">
                <div className="etd-pulse">
                  <svg viewBox="0 0 360 74" aria-hidden="true">
                    <path d="M0 37 L78 37 L96 14 L110 61 L124 8 L138 64 L152 37 L246 37 L296 37 L308 18 L322 57 L336 12 L350 61 L360 37" />
                  </svg>
                </div>
                <ol className="etd-steps">
                  {STEPS.map((step, i) => (
                    <li
                      key={step.label}
                      className={i < currentStep ? 'is-done' : i === currentStep ? 'is-active' : ''}
                    >
                      <span className="etd-step-dot">{i < currentStep ? <FiCheck /> : i + 1}</span>
                      {step.label}
                    </li>
                  ))}
                </ol>
                <p className="etd-elapsed">
                  {formatElapsed(elapsed)} · odatda 1–2 daqiqa davom etadi, sahifani yopmang
                </p>
              </div>
            )}

            {status === 'error' && (
              <div className="etd-error">
                <FiAlertTriangle />
                <div>
                  <strong>Tahlil bajarilmadi</strong>
                  <p>{error}</p>
                </div>
              </div>
            )}

            {status === 'done' && result && (
              <div className="etd-result">
                <div
                  className="etd-protected"
                  onCopy={blockCopy}
                  onCut={blockCopy}
                  onContextMenu={blockCopy}
                  onDragStart={blockCopy}
                >
                  <AnalysisResultBody kind="ecg" result={result} image={null} />
                </div>
                <div className="etd-result-foot">
                  <p>
                    <FiAlertTriangle /> Bu namunaviy AI xulosasi — tashxis emas va shifokor
                    ko‘rigining o‘rnini bosmaydi. Natija saqlanmaydi va yuklab olinmaydi.
                  </p>
                  <div className="etd-result-actions">
                    <button type="button" className="landing-btn landing-btn-outline landing-btn-sm" onClick={reset}>
                      <FiRefreshCw /> Boshqa rasm
                    </button>
                    <Link className="landing-btn landing-btn-primary landing-btn-sm" to="/register">
                      PDF hisobot va bemor kartasi — platformada
                    </Link>
                  </div>
                </div>
              </div>
            )}
          </div>
        </div>
      </div>
    </section>
  );
}
