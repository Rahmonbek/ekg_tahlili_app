"""Landing EKG demo (`/api/demo/ecg-analyze`): bazasiz, faqat xizmat tokeni bilan.

`main` og'ir modul (neurokit2) — import bir necha soniya oladi.
"""
import asyncio
import io
import json
from types import SimpleNamespace

import pytest
from fastapi import HTTPException, UploadFile
from PIL import Image

import main

SYSTEM = {"role": "System"}


def _png() -> bytes:
    buf = io.BytesIO()
    Image.new("RGB", (1600, 900), "white").save(buf, format="PNG")
    return buf.getvalue()


def _upload(content: bytes, name: str) -> UploadFile:
    return UploadFile(file=io.BytesIO(content), filename=name)


def _call(user, upload, lang="uz"):
    return asyncio.run(main.demo_ecg_analyze(user=user, file=upload, lang=lang))


@pytest.fixture
def no_db(monkeypatch):
    """Demo bazaga TEGMASLIGI kerak: har qanday yozuv funksiyasi testni yiqitadi."""
    def boom(*a, **k):
        raise AssertionError("Demo bazaga yozmasligi kerak")
    for name in ("create_ecg_analyse", "update_ecg_analyse", "save_analyse_file",
                 "save_generated_file", "save_generated_short_file"):
        monkeypatch.setattr(main, name, boom)
    monkeypatch.setattr(main, "OPENAI_API_KEY", "test")
    monkeypatch.setattr(main, "validate_upload", lambda *a, **k: None)
    monkeypatch.setattr(main, "classify_document", lambda *a, **k: None)


def test_user_token_rejected(no_db):
    """Foydalanuvchi tokeni (.NET demo limitlarini chetlab o'tish) qabul qilinmaydi."""
    with pytest.raises(HTTPException) as exc:
        _call({"role": "Doctor"}, _upload(_png(), "a.png"))
    assert exc.value.status_code == 403


def test_pdf_rejected(no_db):
    with pytest.raises(HTTPException) as exc:
        _call(SYSTEM, _upload(b"%PDF-1.4 test", "a.pdf"))
    assert exc.value.status_code == 400


def test_mismatch_returns_422(no_db, monkeypatch):
    mismatch = SimpleNamespace(to_ai_answer=lambda lang: json.dumps({"xabar": "EKG emas"}))
    monkeypatch.setattr(main, "classify_document", lambda *a, **k: mismatch)
    res = _call(SYSTEM, _upload(_png(), "a.png"))
    assert res.status_code == 422
    assert json.loads(res.body)["message"] == "EKG emas"


def test_success_returns_result_without_saving(no_db, monkeypatch):
    calls = {}

    def fake_ai(content, fname, lang):
        calls["lang"] = lang
        return json.dumps({"final_summary": "Sinus ritm", "automatic_analysis_bool": 1})

    monkeypatch.setattr(main, "_sync_ecg_demo_ai", fake_ai)
    res = _call(SYSTEM, _upload(_png(), "ekg.PNG"), lang="xx")
    assert res.status_code == 200
    assert json.loads(res.body)["result"]["final_summary"] == "Sinus ritm"
    assert calls["lang"] == "uz"  # noma'lum til → uz


def test_ai_error_returns_502_with_message(no_db, monkeypatch):
    def fail(*a):
        raise TimeoutError("timeout")

    monkeypatch.setattr(main, "_sync_ecg_demo_ai", fail)
    res = _call(SYSTEM, _upload(_png(), "a.jpg"))
    assert res.status_code == 502
    assert json.loads(res.body)["message"]
