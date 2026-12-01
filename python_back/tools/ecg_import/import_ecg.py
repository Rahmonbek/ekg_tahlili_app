"""EKG rasmlari, Holter va SMAD PDF larini API orqali bemorlarga yuklash.

`plan.json` (`build_plan.py` natijasi) bo'yicha ishlaydi:
  1. Har bemor: avval holat faylida (`state.json`), keyin bazada qidiriladi
     (familiya + ism bosh harfi + tug'ilgan YILI aniq mos kelgan YAGONA bemor);
     topilmasa yaratiladi (`save-patient-data`). Tug'ilgan yili noma'lum bemor
     mavjudlariga ULANMAYDI (noto'g'ri bemorga qo'shilib ketmasin) — yangi yaratiladi.
  2. Har fayl: oddiy yuklash bilan AYNAN bir xil yo'l — `POST ecg-analyses/analyze`,
     `holter-analyses/analyze`, `smad-analyses/analyze` (fayl tekshiruvi, takror
     himoyasi, hujjat turi tasnifi, AI). Yosh, jins va tekshiruv sanasi fayldan.
  3. Holat har qadamdan keyin yoziladi — to'xtab qolsa, xuddi shu buyruq bilan
     davom etadi, hech narsa takror yuklanmaydi.

AI so'rovlari uchun API da UMUMIY chegara bor (daqiqasiga 10 ta, barcha
foydalanuvchilar uchun) — `--rate` dan oshirmang; 429 javobida skript o'zi kutadi.

Buyruqlar:
    run      — yuklash (`--dry-run` — faqat reja va fayllarni tekshiradi;
               birinchi marta `--limit 5` bilan sinab ko'ring;
               `--retry-errors` — yuklashda rad etilgan fayllarni qayta yuborish)
    check    — yuborilgan tahlillar holatini yangilash va hisobot
    retry    — AI xatosi (-1) bilan tugaganlarini qayta yuborish
    doctors  — klinika shifokorlari ro'yxati (`--main-doctor` uchun; faqat serverda)
    match    — bemor ma'lumoti ko'rinmaydigan EKG lar uchun MAVJUD bemorlardan nomzodlar →
               `biriktirish.csv` (+ `klinika_bemorlari.csv`); faqat serverda. So'ng
               `run --assign biriktirish.csv` — bu fayllar uchun yangi bemor YARATILMAYDI
    vipiska-template — tahlili yuklangan har bir bemor uchun qator → `vipiska.csv`
    vipiska-create   — to'ldirilgan `vipiska.csv` bo'yicha vipiskalarni yaratish: har bemorniki
               O'SHA bemorning asosiy davolovchi shifokori nomidan (token serverda,
               xotirada yaratiladi; `--pdf PAPKA` — PDF larni yuklab olish)

Davolovchi shifokorlar va «yuklagan xodim» yuklashda BELGILANMAYDI — ularni importdan
keyin alohida skript taqsimlaydi; vipiska shundan KEYIN chiqariladi.

Holter va SMAD uchun «hisobot muallifi» shifokor (`main_doctor_id`) majburiy:
token shifokorniki bo'lsa — uning o'zi, aks holda `--main-doctor ID`.

Misol (serverda):
    venv/bin/python tools/ecg_import/import_ecg.py run --plan /root/import_ecg/plan.json \
        --token-file /root/import_ecg/token.txt --limit 5
"""
import argparse
import base64
import collections
import csv
import datetime
import hashlib
import json
import mimetypes
import os
import re
import sys
import time

KINDS = {
    "ecg": {"post": "ecg-analyses/analyze", "id": "ecg_id", "get": "ecg-analyses/{}",
            "retry": "ecg-analyses/send-to-ai", "table": "ecg_analyses", "main_doctor": False, "name": "EKG"},
    "holter": {"post": "holter-analyses/analyze", "id": "holter_id", "get": "holter-analyses/{}",
               "retry": "holter-analyses/retry", "table": "holter_analyses", "main_doctor": True, "name": "Holter"},
    "smad": {"post": "smad-analyses/analyze", "id": "smad_id", "get": "smad-analyses/{}",
             "retry": "smad-analyses/retry", "table": "smad_analyses", "main_doctor": True, "name": "SMAD"},
}
ALLOWED_EXT = {".pdf", ".png", ".jpg", ".jpeg"}
MAX_BYTES = 25 * 1024 * 1024
STATUS_NAMES = {0: "kutmoqda", 1: "kutmoqda", 2: "tayyor", -1: "AI xatosi", 3: "fayl turi mos emas"}
NS = "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/"


def log(msg):
    print(f"{datetime.datetime.now():%H:%M:%S} {msg}", flush=True)


class Api:
    def __init__(self, base, token_file):
        import requests  # dry-run uchun kerak emas
        self._requests = requests
        self.base = base.rstrip("/")
        self.token_file = token_file
        self.s = requests.Session()

    def token(self):
        with open(self.token_file, encoding="utf-8") as fh:
            return fh.readline().strip()

    def call(self, method, path, token=None, **kw):
        """So'rov; 429 va tarmoq xatosida kutib qayta urinadi. 401 — to'xtaydi.
        `token` — boshqa xodim nomidan (vipiska: har bemorning o'z shifokori)."""
        for attempt in range(8):
            try:
                r = self.s.request(method, f"{self.base}/{path}",
                                   headers={"Authorization": f"Bearer {token or self.token()}"}, timeout=180, **kw)
            except self._requests.RequestException as e:
                wait = min(300, 15 * (attempt + 1))
                log(f"  tarmoq xatosi ({type(e).__name__}), {wait} s kutiladi")
                time.sleep(wait)
                continue
            if r.status_code == 429:
                log("  429 — AI so'rovlari chegarasi, 30 s kutiladi")
                time.sleep(30)
                continue
            if r.status_code == 401:
                sys.exit("401 — token yaroqsiz yoki muddati tugagan. Yangi token yarating va qayta ishga tushiring.")
            if r.status_code >= 500 and attempt < 3:
                log(f"  {r.status_code} — 20 s kutiladi")
                time.sleep(20)
                continue
            return r
        raise RuntimeError(f"{path}: urinishlar tugadi")


# ── Holat fayli ──────────────────────────────────────────────────────────────
def load_state(path):
    if os.path.exists(path):
        with open(path, encoding="utf-8") as fh:
            return json.load(fh)
    return {"patients": {}, "uploads": {}}


def save_state(path, state):
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as fh:
        json.dump(state, fh, ensure_ascii=False, indent=1)
    os.replace(tmp, path)


def load_plan(path):
    with open(path, encoding="utf-8") as fh:
        plan = json.load(fh)
    return plan["patients"] if isinstance(plan, dict) else plan


def load_held(path):
    """Bemor ma'lumoti ko'rinmaydigan EKG lar (rejada `held`) — mavjud bemorga biriktiriladi."""
    with open(path, encoding="utf-8") as fh:
        plan = json.load(fh)
    return plan.get("held", []) if isinstance(plan, dict) else []


def read_csv(path):
    """CSV (Excel saqlagan `;` yoki `,` ajratuvchili, BOM bilan yoki BOM siz)."""
    with open(path, encoding="utf-8-sig", newline="") as fh:
        head = fh.readline()
        fh.seek(0)
        delim = ";" if head.count(";") >= head.count(",") else ","
        return list(csv.DictReader(fh, delimiter=delim))


def write_csv(path, header, rows):
    with open(path, "w", encoding="utf-8-sig", newline="") as fh:
        w = csv.writer(fh, delimiter=";")
        w.writerow(header)
        w.writerows(rows)


def parse_day(value):
    """«2025-10-02», «02.10.2025» yoki «02/10/2025» → date (Excel sanani qayta formatlaydi)."""
    v = (value or "").strip()
    m = re.fullmatch(r"(\d{4})-(\d{1,2})-(\d{1,2})", v)
    if m:
        y, mo, d = int(m.group(1)), int(m.group(2)), int(m.group(3))
    else:
        m = re.fullmatch(r"(\d{1,2})[./](\d{1,2})[./](\d{4})", v)
        if not m:
            return None
        d, mo, y = int(m.group(1)), int(m.group(2)), int(m.group(3))
    try:
        return datetime.date(y, mo, d)
    except ValueError:
        return None


def age_on(birthdate, day):
    """To'liq yosh: tug'ilgan sana (ISO) va tekshiruv kuni (ISO yoki None — bugun)."""
    b = parse_day(str(birthdate or "")[:10])
    d = parse_day(day) or datetime.date.today()
    if not b:
        return None
    return d.year - b.year - ((d.month, d.day) < (b.month, b.day))


# ── Baza (faqat serverda, Python papkasi yonida ishlaganda) ──────────────────
_db = None


def db():
    """(SessionLocal, text) yoki None — baza ochilmasa navbat nazorati API orqali."""
    global _db
    if _db is None:
        try:
            sys.path.insert(0, os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..")))
            from database import SessionLocal  # noqa: E402
            from sqlalchemy import text  # noqa: E402
            with SessionLocal() as s:
                s.execute(text("SELECT 1"))
            _db = (SessionLocal, text)
        except Exception as e:  # noqa: BLE001 — baza yo'q joyda ham ishlashi kerak
            log(f"  baza ochilmadi ({type(e).__name__}) — navbat faqat shu import bo'yicha kuzatiladi")
            _db = False
    return _db or None


def server_queue():
    """Serverda AI kutayotgan (0/1) EKG+Holter+SMAD tahlillari — BARCHA foydalanuvchilarniki."""
    d = db()
    if not d:
        return None
    SessionLocal, text = d
    with SessionLocal() as s:
        return sum(s.execute(text(
            f"SELECT count(*) FROM {k['table']} WHERE status IN (0, 1) "
            "AND created_at > now() - interval '6 hours'")).scalar() for k in KINDS.values())


def token_user(api):
    """Tokendagi foydalanuvchi: (user_id, role_id). Imzo tekshirilmaydi — faqat o'qiladi."""
    try:
        part = api.token().split(".")[1]
        claims = json.loads(base64.urlsafe_b64decode(part + "=" * (-len(part) % 4)))
        return int(claims[NS + "nameidentifier"]), int(claims.get("roleId") or 0)
    except Exception:  # noqa: BLE001
        return None, None


def clinic_doctors(user_id):
    """Tokendagi xodim klinikasining shifokorlari: [(doctor_id, F.I.O., rol, o'zimi)]."""
    d = db()
    if not d or not user_id:
        return None
    SessionLocal, text = d
    with SessionLocal() as s:
        rows = s.execute(text("""
            SELECT d.id, COALESCE(d.lastname, '') || ' ' || COALESCE(d.firstname, ''), u.role_id, u.id = :uid
              FROM doctors d JOIN users u ON u.id = d.user_id
             WHERE u.clinic_id = (SELECT clinic_id FROM users WHERE id = :uid)
             ORDER BY u.role_id, d.id
        """), {"uid": user_id}).fetchall()
    return [(r[0], r[1].strip(), r[2], bool(r[3])) for r in rows]


def resolve_main_doctor(api, explicit, required=True):
    """Tahlillarga biriktiriladigan shifokor (`doctor_id`; Holter/SMAD da `main_doctor_id` ham):
    ko'rsatilgani yoki token egasi (shifokor bo'lsa).

    `doctor_id` faqat `--attach-doctor` bilan yuboriladi (standart: davolovchi shifokorlarni
    importdan keyin alohida skript taqsimlaydi). `required=False` — aniqlanmasa davom etadi.
    """
    if explicit:
        return explicit
    user_id, role = token_user(api)
    docs = clinic_doctors(user_id)
    if docs is None:
        if not required:
            log("DIQQAT: shifokor aniqlanmadi (baza ochilmadi) — tahlillarga shifokor biriktirilmaydi; "
                "biriktirish uchun --main-doctor ID bering.")
            return None
        sys.exit("Holter/SMAD uchun --main-doctor ID kerak (baza ochilmadi — shifokorni avtomatik aniqlab bo'lmadi).")
    own = [d for d in docs if d[3]]
    if own and own[0][2] == 4:
        log(f"biriktiriladigan shifokor (doctor_id / main_doctor_id): {own[0][1]} — id {own[0][0]}")
        return own[0][0]
    if not required:
        log("DIQQAT: token shifokorniki emas — tahlillarga shifokor biriktirilmaydi; "
            "biriktirish uchun --main-doctor ID bering.")
        return None
    print("Token shifokorniki emas. Holter/SMAD hisobot muallifi sifatida shifokorni tanlang:")
    for doc_id, name, r, _ in docs:
        if r == 4:
            print(f"    --main-doctor {doc_id}    {name}")
    sys.exit("Yuqoridagilardan birini --main-doctor bilan ko'rsatib, qayta ishga tushiring.")


# ── Mavjud bemorlar (ismsiz EKG larni biriktirish) ───────────────────────────
ANALYSIS_TABLES = {"ecg": "ecg_analyses", "holter": "holter_analyses", "smad": "smad_analyses", "lab": "lab_analyses"}


def norm_name(value):
    s = (value or "").upper().strip()
    for ch in "‘’`ʻʼ":
        s = s.replace(ch, "'")
    return re.sub(r"\s{2,}", " ", s)


def user_clinic(user_id):
    d = db()
    if not d or not user_id:
        return None
    SessionLocal, text = d
    with SessionLocal() as s:
        return s.execute(text("SELECT clinic_id FROM users WHERE id = :uid"), {"uid": user_id}).scalar()


def clinic_patients(clinic_id):
    """Klinikada tahlili bor bemorlar (bazadan): id, F.I.O., tug'ilgan sana, jins, tahlillar soni."""
    SessionLocal, text = db()
    ids_sql = " UNION ".join(
        f"SELECT patient_id FROM {t} WHERE clinic_id = :c AND deleted_at IS NULL" for t in ANALYSIS_TABLES.values())
    with SessionLocal() as s:
        rows = s.execute(text(
            "SELECT p.id, p.lastname, p.firstname, p.birthdate, p.gender FROM patients p "
            f"WHERE p.id IN ({ids_sql}) ORDER BY p.lastname, p.firstname, p.id"), {"c": clinic_id}).fetchall()
        counts = {
            k: dict(s.execute(text(
                f"SELECT patient_id, count(*) FROM {t} WHERE clinic_id = :c AND deleted_at IS NULL "
                "GROUP BY patient_id"), {"c": clinic_id}).fetchall())
            for k, t in ANALYSIS_TABLES.items()}
    return [{
        "id": r[0], "lastname": norm_name(r[1]), "firstname": norm_name(r[2]),
        "birthdate": str(r[3])[:10] if r[3] else "", "birth_year": r[3].year if r[3] else None,
        "gender": {True: "male", False: "female"}.get(r[4]),
        **{k: counts[k].get(r[0], 0) for k in ANALYSIS_TABLES},
    } for r in rows]


def match_held(h, patients):
    """Lentada ko'ringan familiya qismi (+ bosh harf, + yil) bo'yicha mos mavjud bemorlar.

    Familiya umuman ko'rinmagan bo'lsa nomzod yo'q — faqat yil bilan tanlab bo'lmaydi.
    """
    pat, ini, year = h.get("pattern"), h.get("initial"), h.get("year")
    if not pat:
        return []
    rx = re.compile("^" + ".*".join(re.escape(x) for x in pat.split("%")) + "$")
    out = []
    for p in patients:
        if not rx.match(p["lastname"]):
            continue
        if ini and not p["firstname"].startswith(ini):
            continue
        if year and p["birth_year"] != year:
            continue
        out.append(p)
    return out


def patient_label(p):
    extra = ", ".join(f"{k} {p[k]}" for k in ANALYSIS_TABLES if p.get(k))
    return f"{p['id']}: {p['lastname']} {p['firstname']} {p['birthdate'][:4]}".strip() + (f" [{extra}]" if extra else "")


def existing_patient(api, pid):
    """Mavjud bemor (id bo'yicha): familiya, ism, tug'ilgan sana, jins. Topilmasa None."""
    d = db()
    if d:
        SessionLocal, text = d
        with SessionLocal() as s:
            r = s.execute(text("SELECT lastname, firstname, birthdate, gender FROM patients WHERE id = :id"),
                          {"id": pid}).first()
        if not r:
            return None
        return {"lastname": norm_name(r[0]), "firstname": norm_name(r[1]),
                "birthdate": str(r[2])[:10] if r[2] else None, "gender": {True: "male", False: "female"}.get(r[3])}
    r = api.call("GET", f"patcient/get-patient-card/{pid}")
    if not r.ok:
        return None
    j = r.json()
    j = j.get("patient") if isinstance(j.get("patient"), dict) else j
    return {"lastname": norm_name(j.get("lastName")), "firstname": norm_name(j.get("firstName")),
            "birthdate": str(j.get("birthDate") or "")[:10] or None,
            "gender": {True: "male", False: "female"}.get(j.get("gender"))}


def assigned_patients(api, held, assign_csv):
    """biriktirish.csv → MAVJUD bemorlarga biriktirilgan EKG lar. Yangi bemor yaratilmaydi:
    `bemor_id` bo'sh qatorlar yuborilmaydi, bazada yo'q id esa xato."""
    by_file = {h["original"]: h for h in held}
    out, missing = {}, []
    for row in read_csv(assign_csv):
        name, pid = (row.get("fayl") or "").strip(), (row.get("bemor_id") or "").strip()
        if not name or not pid:
            continue
        h = by_file.get(name)
        if not h:
            sys.exit(f"{assign_csv}: «{name}» rejadagi ushlab turilgan fayllar ichida yo'q")
        if not pid.isdigit():
            sys.exit(f"{assign_csv}: «{name}» — bemor_id raqam bo'lishi kerak («{pid}»)")
        pid = int(pid)
        if pid not in out:
            info = existing_patient(api, pid)
            if not info:
                missing.append(f"{name} → {pid}")
                continue
            out[pid] = {"key": f"#{pid}", "patient_id": pid, "surename": "", "uploads": [], **info}
        p = out[pid]
        age = age_on(p["birthdate"], h.get("date"))
        p["uploads"].append({"type": "ecg", "file": h["file"], "original": h["original"], "date": h.get("date"),
                             "age": age if age is not None and 0 <= age <= 120 else None,
                             "sha256": h["sha256"], "bytes": h["bytes"]})
    if missing:
        sys.exit("Bazada bunday bemor yo'q (bemor_id ni tuzating): " + "; ".join(missing))
    return list(out.values())


# ── Bemor ────────────────────────────────────────────────────────────────────
def initial_of(name):
    for dig in ("SH", "CH", "YO", "YU", "YA", "TS", "O'", "G'"):
        if name.startswith(dig):
            return dig
    return name[:1]


def find_or_create_patient(api, p, taken_ids):
    """Bazada familiya + bosh harf + tug'ilgan yili mos YAGONA bemor; bo'lmasa yangi.

    Tug'ilgan yili noma'lum bemor qidirilmaydi: faqat familiya va bitta harf bilan
    boshqa odamga qo'shilib ketish xavfi katta. `taken_ids` — shu importda boshqa
    bemorga biriktirilgan id lar (bir xil familiyali ikki bemor qo'shilib ketmasin).
    """
    year = (p.get("birthdate") or "")[:4]
    ini = initial_of(p["firstname"])
    if year:
        # Bosh harf bilan qidiriladi: bazada «KARIMOVA N» deb ham, «KARIMOVA NODIRA» deb ham turishi mumkin
        r = api.call("GET", "patcient/search-by-name", params={"q": f"{p['lastname']} {ini}"})
        rows = (r.json().get("data") or []) if r.ok else []
        cands = [
            c for c in rows
            if (c.get("lastName") or "").upper() == p["lastname"]
            and str(c.get("birthDate") or "")[:4] == year
            and initial_of((c.get("firstName") or "").upper()) == ini
            and c.get("id") not in taken_ids
        ]
        # To'liq ism ma'lum bo'lsa, boshqa to'liq ismli bemor mos emas (MUNISA ≠ MALIKA)
        if len(p["firstname"]) > len(ini):
            cands = [c for c in cands if (c.get("firstName") or "").upper() in (p["firstname"], ini)]
        if len(cands) == 1:
            return cands[0]["id"], "mavjud"
        if len(cands) > 1:
            log(f"  {p['lastname']} {p['firstname']} {year}: bazada {len(cands)} ta mos bemor — yangi yaratiladi")
        elif len(rows) >= 30:
            log(f"  {p['lastname']} {p['firstname']}: qidiruv natijasi to'liq emas (30+) — yangi yaratiladi")
    body = {
        "firstname": p["firstname"],
        "lastname": p["lastname"],
        "surename": p.get("surename") or None,
        "birthdate": p.get("birthdate") or None,
        "gender": {"male": True, "female": False}.get(p.get("gender")),
    }
    r = api.call("POST", "patcient/save-patient-data", json=body)
    if not r.ok:
        raise RuntimeError(f"bemor yaratilmadi: {r.status_code} {r.text[:200]}")
    return r.json()["id"], "yangi"


def upload_meta(p, u):
    """AI uchun yosh va jins (ma'lum bo'lsa) — fayldan olingan."""
    data = {}
    if u.get("age") is not None and 0 <= u["age"] <= 120:
        data["age"] = str(u["age"])
    gender = {"male": "erkak", "female": "ayol"}.get(p.get("gender"))
    if gender:
        data["gender"] = gender
    return data


# ── Navbat va AI holati ──────────────────────────────────────────────────────
def status_of(api, kind, analysis_id):
    r = api.call("GET", KINDS[kind]["get"].format(analysis_id))
    if not r.ok:
        return None
    j = r.json()
    return j.get("status", j.get("Status"))


def own_pending(api, state, path):
    """Shu import yuborgan va hali AI kutayotgan tahlillar soni (holat yangilanadi)."""
    n = 0
    for u in state["uploads"].values():
        if u.get("id") and u.get("status") in (0, 1, None):
            st = status_of(api, u["type"], u["id"])
            if st is not None:
                u["status"] = st
            if u.get("status") in (0, 1, None):
                n += 1
    save_state(path, state)
    return n


def wait_for_queue(api, state, path, limit):
    """Navbat `limit` dan kichik bo'lguncha kutadi (serverda — umumiy, aks holda o'zimizniki)."""
    if not limit:
        return
    waited = 0
    while True:
        q = server_queue()
        if q is None:
            mine = sum(1 for u in state["uploads"].values() if u.get("id") and u.get("status") in (0, 1, None))
            q = own_pending(api, state, path) if mine >= limit else mine
        if q < limit:
            if waited:
                log(f"  navbat {q} — davom etiladi ({waited} s kutildi)")
            return
        if waited == 0:
            log(f"  {q} ta tahlil AI kutmoqda — navbat kamayguncha kutiladi")
        time.sleep(15)
        waited += 15


GUARD_EVERY = 10   # shuncha yuklashdan keyin AI holati tekshiriladi
GUARD_SAMPLE = 5   # oxirgi shuncha (4+ daqiqa oldin yuborilgan) tahlil


def ai_failing(api, recent):
    """Oxirgi tahlillarning HAMMASI AI xatosi (-1) bilan tugaganmi (masalan OpenAI balansi tugagan)."""
    old = [(k, i) for k, i, t in recent if time.time() - t > 240][-GUARD_SAMPLE:]
    if len(old) < GUARD_SAMPLE:
        return False
    statuses = [status_of(api, k, i) for k, i in old]
    return all(s == -1 for s in statuses)


# ── Buyruqlar ────────────────────────────────────────────────────────────────
def ukey(u):
    """Holat faylidagi kalit — fayl MAZMUNI (sha256): reja qayta yig'ilib, fayl nomlari
    o'zgarsa ham yuklangan fayl qayta yuborilmaydi."""
    return u.get("sha256") or u["file"]


def todo_list(plan, state, only):
    return [(p, u) for p in plan for u in p["uploads"]
            if ukey(u) not in state["uploads"] and (not only or u["type"] in only)]


LATIN_NAME = re.compile(r"^[A-Z'\-. ]+$")  # server qoidasi: Helpers/PatientInput.NameRegex


def cmd_dry_run(a, plan, root):
    """Reja va fayllar tekshiruvi — hech narsa yuborilmaydi."""
    problems, by_type, total = [], {}, 0
    seen = {}
    held = load_held(a.plan)
    for p in plan + [{"key": "ushlab turilgan", "lastname": "X", "firstname": "X", "uploads": held, "held": True}]:
        if not p.get("lastname") or not p.get("firstname"):
            problems.append(f"{p.get('key')}: familiya yoki ism bo'sh")
        # Server kirill harflarini rad etadi (400) — bemor F.I.O. faqat lotincha bo'lishi shart
        for field in ("lastname", "firstname", "surename"):
            if p.get(field) and not LATIN_NAME.match(p[field]):
                problems.append(f"{p.get('key')}: {field} lotin harflarida emas — «{p[field]}»")
        for u in p["uploads"]:
            path = os.path.join(root, u["file"])
            ext = os.path.splitext(u["file"])[1].lower()
            if not p.get("held"):
                by_type[u["type"]] = by_type.get(u["type"], 0) + 1
            if u["type"] not in KINDS:
                problems.append(f"{u['file']}: noma'lum tur {u['type']!r}")
            if ext not in ALLOWED_EXT:
                problems.append(f"{u['file']}: {ext} qabul qilinmaydi")
            if not os.path.isfile(path):
                problems.append(f"{u['file']}: fayl topilmadi ({u['original']})")
                continue
            with open(path, "rb") as fh:
                content = fh.read()
            total += len(content)
            if len(content) > MAX_BYTES:
                problems.append(f"{u['file']}: 25 MB dan katta")
            digest = hashlib.sha256(content).hexdigest()
            if u.get("sha256") and digest != u["sha256"]:
                problems.append(f"{u['file']}: mazmuni rejadagidan farq qiladi (yuklashda buzilgan?)")
            if digest in seen:
                problems.append(f"{u['file']}: {seen[digest]} bilan bir xil mazmun")
            seen[digest] = u["file"]
    state = load_state(a.state)
    todo = todo_list(plan, state, a.only)
    log(f"bemorlar: {len(plan)}, tahlillar: {sum(by_type.values())} — "
        + ", ".join(f"{KINDS[k]['name']} {v}" for k, v in sorted(by_type.items()) if k in KINDS)
        + f"; hajm {total / 1024 / 1024:.0f} MB")
    log(f"yuklanmagan: {len(todo)} ta; --rate {a.rate} bilan yuborishga ≈ {len(todo) / a.rate:.0f} daqiqa")
    log(f"bemor F.I.O. lotin harflarida: {len(plan)} tadan {len(plan)} tasi tekshirildi")
    if held:
        log(f"ushlab turilgan EKG (mavjud bemorga biriktiriladi): {len(held)} ta — `match`, so'ng `run --assign`")
    for p in plan[:5]:
        log(f"  masalan: {p['lastname']} {p['firstname']} · {p.get('birthdate') or 'tug‘ilgan sana yo‘q'} · "
            f"{p.get('gender') or 'jins yo‘q'} — " + ", ".join(f"{u['type']} {u.get('date') or 'sanasiz'}" for u in p["uploads"]))
    if problems:
        for x in problems:
            log(f"  MUAMMO: {x}")
        sys.exit(f"{len(problems)} ta muammo — yuklashdan oldin tuzating.")
    log("reja va fayllar joyida — yuklashga tayyor (hech narsa yuborilmadi).")


def cmd_run(a):
    plan = load_plan(a.plan)
    root = a.root or os.path.dirname(os.path.abspath(a.plan))
    if a.dry_run:
        return cmd_dry_run(a, plan, root)
    api = Api(a.api, a.token_file)
    state = load_state(a.state)
    if a.assign:
        # Ismsiz EKG lar — biriktirish.csv da ko'rsatilgan MAVJUD bemorlarga (yangi bemor yaratilmaydi)
        extra = assigned_patients(api, load_held(a.plan), a.assign)
        log(f"{a.assign}: {sum(len(p['uploads']) for p in extra)} ta EKG {len(extra)} ta mavjud bemorga biriktirilgan")
        plan = plan + extra
    _, role = token_user(api)
    if role and role != 4:
        log("DIQQAT: token shifokorniki emas — bu xodim yuklagan tahlillar bo'yicha vipiska chiqarib bo'lmaydi "
            "(vipiskani faqat tahlilni O'ZI yuklagan shifokor chiqaradi).")
    if a.retry_errors:
        # Yuklashning o'zi rad etilgan fayllar (400/413/5xx) qayta yuboriladi; takrorlar emas
        failed = [f for f, u in state["uploads"].items() if u.get("error")]
        for f in failed:
            del state["uploads"][f]
        log(f"yuklash xatosi bo'lgan {len(failed)} ta fayl qayta yuboriladi")
    todo = todo_list(plan, state, a.only)
    if not todo:
        log("yuklanmagan tahlil qolmadi.")
        return summary(state)
    # Holter/SMAD «hisobot muallifi» — token egasi (shifokor). Davolovchi shifokorlar yuklashda
    # BIRIKTIRILMAYDI: ularni importdan keyin alohida skript taqsimlaydi (`--attach-doctor` — istisno).
    need_main = any(KINDS[u["type"]]["main_doctor"] for _, u in todo[:a.limit or None])
    main_doctor = resolve_main_doctor(api, a.main_doctor, required=need_main) if (need_main or a.attach_doctor) else None
    log(f"yuklanmagan: {len(todo)} ta" + (f", shu safar {a.limit} tasi" if a.limit else ""))
    interval = 60.0 / a.rate
    sent, last_post, recent = 0, 0.0, []
    for p, u in todo:
        if a.limit and sent >= a.limit:
            break
        kind = KINDS[u["type"]]
        pid = p.get("patient_id") or state["patients"].get(p["key"])
        if p.get("patient_id") and p["key"] not in state["patients"]:
            state["patients"][p["key"]] = pid
            save_state(a.state, state)
            log(f"bemor mavjud (biriktirildi): {p['lastname']} {p['firstname']} {(p.get('birthdate') or '')[:4]} → id {pid}")
        if not pid:
            pid, how = find_or_create_patient(api, p, set(state["patients"].values()))
            state["patients"][p["key"]] = pid
            save_state(a.state, state)
            log(f"bemor {how}: {p['lastname']} {p['firstname']} {(p.get('birthdate') or '')[:4]} → id {pid}")
        # Mazmun xotiraga o'qiladi: qayta urinishda fayl obyekti oxirigacha o'qilgan bo'lardi
        path = os.path.join(root, u["file"])
        with open(path, "rb") as fh:
            content = fh.read()
        name = os.path.basename(u["file"])
        files = [("file", (name, content, mimetypes.guess_type(name)[0] or "application/octet-stream"))]
        # Asl nom (kirillcha) alohida maydonda: proksi multipart nomini ASCII ga tozalaydi
        data = {"patcient_id": str(pid), "lang": a.lang, "original_filename": u["original"][:255],
                **upload_meta(p, u)}
        if u.get("date"):
            data["analysis_date"] = f"{u['date']}T12:00:00+05:00"
        if main_doctor and a.attach_doctor:
            data["doctor_id"] = str(main_doctor)   # → *_analyse_doctors: shifokorga biriktirish
        if kind["main_doctor"]:
            data["main_doctor_id"] = str(main_doctor)
        wait_for_queue(api, state, a.state, a.max_queue)
        wait = last_post + interval - time.time()
        if wait > 0:
            time.sleep(wait)
        last_post = time.time()
        r = api.call("POST", kind["post"], files=files, data=data)
        entry = {"type": u["type"], "patient_id": pid, "patient": f"{p['lastname']} {p['firstname']}",
                 "original": u["original"], "date": u.get("date"), "meta": upload_meta(p, u)}
        if u.get("history_no"):
            entry["history_no"] = u["history_no"]
        if main_doctor and a.attach_doctor:
            entry["doctor_id"] = main_doctor
        if r.ok:
            analysis_id = r.json().get(kind["id"])
            entry.update(id=analysis_id, status=0)
            log(f"  {kind['name']} {analysis_id}: {u['original']} ({u.get('date') or 'sanasiz'})")
            recent = (recent + [(u["type"], analysis_id, time.time())])[-40:]
        elif r.status_code == 409:
            entry["duplicate"] = True
            log(f"  takror — shu bemorga avval yuklangan: {u['original']}")
        elif r.status_code == 402:
            sys.exit(f"402 — klinikaning tarif limiti/balansi tugagan: {r.text[:200]}\n"
                     "Tarifni yoqing yoki balansni to'ldiring; so'ng xuddi shu buyruq joyidan davom etadi.")
        elif r.status_code == 403:
            sys.exit(f"403 — {r.text[:200]}\nToken egasida klinika yoki shifokor/hamshira profili yo'q. "
                     "Boshqa xodim uchun token yarating.")
        else:
            entry["error"] = f"{r.status_code} {r.text[:300]}"
            log(f"  XATO {r.status_code}: {u['original']} — {r.text[:200]}")
        state["uploads"][ukey(u)] = entry
        save_state(a.state, state)
        sent += 1
        if sent % GUARD_EVERY == 0 and ai_failing(api, recent):
            log("TO'XTATILDI: oxirgi tahlillarning hammasi AI xatosi bilan tugadi.")
            log("OpenAI balansini va AI xizmati logini tekshiring. Keyin: check → retry → run (joyidan davom etadi).")
            summary(state)
            sys.exit(2)
    log(f"yuborildi: {sent}")
    summary(state)


def cmd_check(a):
    api = Api(a.api, a.token_file)
    state = load_state(a.state)
    for u in state["uploads"].values():
        if u.get("id") and u.get("status") in (0, 1, None):
            st = status_of(api, u["type"], u["id"])
            if st is not None:
                u["status"] = st
    save_state(a.state, state)
    for u in state["uploads"].values():
        if u.get("duplicate") or u.get("error") or u.get("status") != 2:
            what = ("takror" if u.get("duplicate") else f"yuklash xatosi: {u['error']}" if u.get("error")
                    else STATUS_NAMES.get(u.get("status"), "noma'lum"))
            log(f"  {KINDS[u['type']]['name']} {u.get('id') or '—'} · {u.get('patient')} · {u.get('original')} — {what}")
    summary(state)


def cmd_retry(a):
    api = Api(a.api, a.token_file)
    state = load_state(a.state)
    meta = {}
    if os.path.exists(a.plan):
        for p in load_plan(a.plan):
            for u in p["uploads"]:
                meta[ukey(u)] = upload_meta(p, u)
    jobs = [(f, u) for f, u in state["uploads"].items() if u.get("id") and u.get("status") == -1]
    log(f"qayta yuboriladi: {len(jobs)} ta")
    interval = 60.0 / a.rate
    for f, u in jobs:
        wait_for_queue(api, state, a.state, a.max_queue)
        # Brauzerdagi FormData kabi multipart yuboriladi (proksi formani shu ko'rinishda kutadi)
        form = {"id": str(u["id"]), "lang": a.lang, **(u.get("meta") or meta.get(f, {}))}
        r = api.call("POST", KINDS[u["type"]]["retry"], files=[(k, (None, v)) for k, v in form.items()])
        log(f"retry {KINDS[u['type']]['name']} {u['id']}: {r.status_code}{'' if r.ok else ' ' + r.text[:150]}")
        if r.ok:
            u["status"] = 0
        save_state(a.state, state)
        time.sleep(interval)
    summary(state)


def cmd_doctors(a):
    api = Api(a.api, a.token_file)
    user_id, _ = token_user(api)
    docs = clinic_doctors(user_id)
    if docs is None:
        sys.exit("Baza ochilmadi — bu buyruq faqat serverda (Python papkasi ichida) ishlaydi.")
    roles = {2: "admin", 3: "direktor", 4: "shifokor", 5: "hamshira"}
    for doc_id, name, role, me in docs:
        print(f"  doctors.id {doc_id:>5}  {roles.get(role, role):9} {name}{'   ← token egasi' if me else ''}")


def cmd_match(a):
    """Ushlab turilgan (ismsiz) EKG lar uchun MAVJUD bemorlardan nomzodlar → biriktirish.csv.

    Faqat serverda (baza kerak). Yangi bemor yaratilmaydi: `bemor_id` ustuni to'ldirilgan
    qatorlargina `run --assign` bilan yuklanadi. Avtomatik faqat familiya qismi (+ ism bosh
    harfi, + tug'ilgan yil) bo'yicha YAGONA mos bemor qo'yiladi; qolganini odam hal qiladi.
    """
    if not db():
        sys.exit("Baza ochilmadi — `match` faqat serverda (Python papkasi ichida) ishlaydi.")
    clinic = a.clinic
    if not clinic:
        if not a.token_file:
            sys.exit("--clinic ID yoki --token-file kerak")
        clinic = user_clinic(token_user(Api(a.api, a.token_file))[0])
    if not clinic:
        sys.exit("Klinika aniqlanmadi — --clinic ID bering")
    out = a.out or "biriktirish.csv"
    if os.path.exists(out) and not a.force:
        sys.exit(f"{out} allaqachon bor (to'ldirganingiz o'chib ketmasin). Qayta yaratish uchun --force.")
    held = load_held(a.plan)
    patients = clinic_patients(clinic)
    log(f"klinika {clinic}: tahlili bor bemorlar {len(patients)} ta; ushlab turilgan EKG {len(held)} ta")
    write_csv(os.path.join(os.path.dirname(os.path.abspath(out)), "klinika_bemorlari.csv"),
              ["bemor_id", "familiya", "ism", "tugilgan", "jins", "ekg", "holter", "smad", "lab"],
              [[p["id"], p["lastname"], p["firstname"], p["birthdate"], {"male": "E", "female": "A"}.get(p["gender"], ""),
                p["ecg"], p["holter"], p["smad"], p["lab"]] for p in patients])
    rows, auto, used = [], 0, set()
    for h in held:
        cands = match_held(h, patients)
        pid, who, note = "", "", h.get("reason") or ""
        if len(cands) == 1:
            pid, who = cands[0]["id"], patient_label(cands[0])
            used.add(pid)
            auto += 1
            note = "familiya qismi/yil bo'yicha yagona mos bemor — TEKSHIRING. " + note
        elif len(cands) > 1:
            note = f"{len(cands)} ta nomzod — birini tanlang. " + note
        rows.append([h["original"], h.get("seen") or "", h.get("date") or "", pid, who,
                     " | ".join(patient_label(c) for c in cands[:10]), note])
    if a.spread:
        # FAQAT so'ralganda: bo'sh qolgan EKG lar klinikaning EKG si yo'q bemorlariga bittadan
        pool = [p for p in sorted(patients, key=lambda p: (-(p["holter"] + p["smad"] + p["lab"]), p["id"]))
                if p["ecg"] == 0 and p["id"] not in used]
        for row in rows:
            if not row[3] and pool:
                p = pool.pop(0)
                row[3], row[4] = p["id"], patient_label(p)
                row[6] = "--spread: EKG si yo'q bemorga IXTIYORIY biriktirildi (lentadagi odam emas!). " + row[6]
    write_csv(out, ["fayl", "lentada_korinadi", "ekg_sanasi", "bemor_id", "bemor", "nomzodlar", "izoh"], rows)
    filled = sum(1 for r in rows if r[3])
    log(f"{out}: {len(rows)} qator, bemor_id qo'yilgan {filled} ta (avtomatik yagona mos: {auto}), bo'sh {len(rows) - filled} ta")
    log("bo'sh qatorlarga bemor_id ni `klinika_bemorlari.csv` dan topib yozing; so'ng: run --assign " + out)


# ── Shifokorlar va ularning tokenlari (vipiska: har bemorning O'Z shifokori nomidan) ──
DOCTOR_LINKS = {"ecg": ("ecg_analyse_doctors", "ecg_analyse_id"), "holter": ("holter_analyse_doctors", "holter_analyse_id"),
                "smad": ("smad_analyse_doctors", "smad_analyse_id"), "lab": ("lab_analyse_doctors", "lab_analyse_id")}
ROLE_NAMES = {1: "SuperAdmin", 2: "Admin", 3: "Director", 4: "Doctor", 5: "Nurse"}


def primary_doctors(patient_ids, clinic=None, imported=None):
    """Har bemorning vipiska chiqaradigan (asosiy davolovchi) shifokori: {patient_id: doctors.id}.

    Qoida: bemorning tahlillariga ENG KO'P biriktirilgan shifokor (rol 4). `imported`
    ({tur: {id, …}} — shu importda yuklanganlar) berilsa, avval SHU tahlillarga biriktirilganlar
    orasidan tanlanadi — vipiskaga aynan ular kiradi va shifokor ularni ko'ra olishi shart;
    tenglikda bemor bo'yicha umumiy son, so'ng kichik id (natija har safar bir xil).
    Hech kim biriktirilmagan bemor natijada bo'lmaydi.
    """
    SessionLocal, text = db()
    total, own = {}, {}
    with SessionLocal() as s:
        for kind, (link, col) in DOCTOR_LINKS.items():
            rows = s.execute(text(
                f"SELECT a.patient_id, a.id, l.doctor_id FROM {link} l "
                f"JOIN {ANALYSIS_TABLES[kind]} a ON a.id = l.{col} "
                "JOIN doctors d ON d.id = l.doctor_id JOIN users u ON u.id = d.user_id "
                "WHERE a.patient_id = ANY(:pids) AND a.deleted_at IS NULL AND u.role_id = 4 "
                "AND (CAST(:c AS integer) IS NULL OR a.clinic_id = :c)"),
                {"pids": list(patient_ids), "c": clinic}).fetchall()
            mine = (imported or {}).get(kind, ())
            for pid, aid, doc in rows:
                total.setdefault(pid, collections.Counter())[doc] += 1
                if aid in mine:
                    own.setdefault(pid, collections.Counter())[doc] += 1
    out = {}
    for pid, votes in total.items():
        pool = own.get(pid) or votes
        out[pid] = sorted(pool, key=lambda d: (-pool[d], -votes[d], d))[0]
    return out


def imported_ids(state):
    """Shu importda yaratilgan tahlil id lari: {tur: {id, …}}."""
    out = {}
    for u in state["uploads"].values():
        if u.get("id"):
            out.setdefault(u["type"], set()).add(int(u["id"]))
    return out


def doctor_users(doctor_ids):
    """doctors.id → {user_id, role, clinic, name, login} (token yaratish uchun)."""
    SessionLocal, text = db()
    with SessionLocal() as s:
        rows = s.execute(text(
            "SELECT d.id, u.id, u.role_id, u.clinic_id, COALESCE(d.lastname, '') || ' ' || COALESCE(d.firstname, ''), "
            "COALESCE(d.phone, u.email, u.id::text) FROM doctors d JOIN users u ON u.id = d.user_id "
            "WHERE d.id = ANY(:ids)"), {"ids": list(doctor_ids)}).fetchall()
    return {r[0]: {"user_id": r[1], "role": r[2], "clinic": r[3], "name": r[4].strip(), "login": r[5]} for r in rows}


class Minter:
    """Qisqa muddatli tokenlar — SERVERNING O'ZIDA, API kaliti (`Jwt:Key`) bilan.

    Kalit serverdan chiqmaydi; tokenlar faqat xotirada turadi (faylga yozilmaydi, ekranga
    chiqarilmaydi) va 2 soatdan keyin o'z-o'zidan bekor bo'ladi.
    """

    def __init__(self, folder):
        import jwt  # PyJWT — serverdagi venv da bor
        self._jwt = jwt
        merged = {}
        for name in ("appsettings.json", "appsettings.Production.json"):
            p = os.path.join(folder, name)
            if os.path.exists(p):
                with open(p, encoding="utf-8-sig") as fh:
                    merged.update(json.load(fh).get("Jwt", {}))
        if not merged.get("Key"):
            sys.exit(f"Jwt:Key topilmadi ({folder}/appsettings*.json) — --appsettings bilan API papkasini ko'rsating")
        self._s, self._cache = merged, {}

    def token(self, user):
        hit = self._cache.get(user["user_id"])
        if hit and hit[1] - time.time() > 600:
            return hit[0]
        exp = int(time.time() + 2 * 3600)
        tok = self._jwt.encode({
            NS + "nameidentifier": str(user["user_id"]),
            "roleId": str(user["role"]),
            NS + "name": str(user["login"]),
            "http://schemas.microsoft.com/ws/2008/06/identity/claims/role": ROLE_NAMES.get(user["role"], "Doctor"),
            "iss": self._s.get("Issuer"), "aud": self._s.get("Audience"), "exp": exp,
        }, self._s["Key"], algorithm="HS256")
        self._cache[user["user_id"]] = (tok, exp)
        return tok


# ── Vipiska ──────────────────────────────────────────────────────────────────
VIPISKA_HEADER = ["bemor_id", "bemor", "tahlillar", "tayyor", "ib_raqami", "vipiska_sanasi", "yotqizilgan",
                  "chiqarilgan", "asosiy_tashxis", "yoldosh_tashxis", "asoratlar", "shifokor_id", "shifokor", "izoh"]


def imported_by_patient(state):
    """Shu importda yuklangan tahlillar bemor bo'yicha: {patient_id: [holat yozuvi, ...]}."""
    out = {}
    for u in state["uploads"].values():
        if u.get("id"):
            out.setdefault(int(u["patient_id"]), []).append(u)
    return out


def cmd_vipiska_template(a):
    """Tahlili yuklangan har bir bemor uchun bitta qator → vipiska.csv (to'ldirish uchun).

    ИБ raqami, yotqizilgan/chiqarilgan sana va tashxis fayllarda YO'Q — ularni shifokor
    beradi. Sanalar tahlil sanalaridan TAKLIF sifatida qo'yiladi (eng birinchi → eng oxirgi).
    """
    out = a.vipiska
    if os.path.exists(out) and not a.force:
        sys.exit(f"{out} allaqachon bor (to'ldirganingiz o'chib ketmasin). Qayta yaratish uchun --force.")
    state = load_state(a.state)
    today = datetime.date.today().isoformat()
    rows, n_auto = [], 0
    by_patient = imported_by_patient(state)
    # Vipiska muallifi — bemorning asosiy davolovchi shifokori (bazadan; taqsimlash skriptidan KEYIN)
    primary, names = {}, {}
    if db():
        primary = primary_doctors(by_patient.keys(), a.clinic, imported_ids(state))
        names = doctor_users(set(primary.values()))
    else:
        log("baza ochilmadi — shifokor_id ustuni bo'sh qoladi (vipiska-create serverda o'zi aniqlaydi)")
    for pid, ups in sorted(by_patient.items(), key=lambda kv: kv[1][0].get("patient") or ""):
        ups = sorted(ups, key=lambda u: (u.get("date") or "9999", u["type"]))
        dates = sorted(u["date"] for u in ups if u.get("date"))
        ready = sum(1 for u in ups if u.get("status") == 2)
        ib = next((u["history_no"] for u in ups if u.get("history_no")), "")
        note = []
        if ib:
            note.append("ИБ raqami Holter faylidan")
        elif a.ib_prefix:
            n_auto += 1
            ib = f"{a.ib_prefix}{n_auto:03d}"
            note.append("ИБ raqami avtomatik (--ib-prefix)")
        if dates:
            note.append("sanalar tahlil sanalaridan TAKLIF — haqiqiysiga almashtiring")
        else:
            note.append("tahlillarda sana yo'q — yotqizilgan/chiqarilgan sanani kiriting")
        if ready < len(ups):
            note.append(f"{len(ups) - ready} ta tahlil hali tayyor emas (check/retry)")
        doc = primary.get(pid)
        if db() and not doc:
            note.append("davolovchi shifokor biriktirilmagan — avval taqsimlash skriptini ishga tushiring")
        rows.append([pid, ups[0].get("patient") or "",
                     ", ".join(f"{KINDS[u['type']]['name']} {u.get('date') or 'sanasiz'}" for u in ups),
                     f"{ready}/{len(ups)}", ib, today, dates[0] if dates else "", dates[-1] if dates else "",
                     "", "", "", doc or "", (names.get(doc) or {}).get("name", ""), "; ".join(note)])
    write_csv(out, VIPISKA_HEADER, rows)
    log(f"{out}: {len(rows)} bemor, {len(set(primary.values()))} xil shifokor. "
        "To'ldiring (ib_raqami, sanalar majburiy; tashxis ixtiyoriy), so'ng: vipiska-create")


def cmd_vipiska_create(a):
    """vipiska.csv bo'yicha vipiskalarni yaratadi (API orqali).

    Tokensiz (serverda): har bemorniki O'SHA bemorning asosiy davolovchi shifokori nomidan —
    `shifokor_id` ustuni yoki bazadagi eng ko'p biriktirilgan shifokor; tokenlar xotirada.
    `--token-file` bilan: bitta shifokor nomidan (faqat unga biriktirilgan bemorlar).

    Vipiskaga shu importda yuklangan TAYYOR tahlillar va (agar `--only-imported` berilmasa)
    yotish davriga to'g'ri kelgan boshqa tayyor tahlillar kiradi. Yaratilgan vipiska saytda
    tahrirlanadi (`/discharges/{id}/edit`), PDF — `--pdf PAPKA` bilan yuklab olinadi.
    """
    api = Api(a.api, a.token_file)
    state = load_state(a.state)
    minter = primary = users = None
    if a.token_file:
        # Bitta shifokor tokeni: faqat SHU shifokorga biriktirilgan bemorlarniki yaratiladi
        _, role = token_user(api)
        if role and role != 4:
            sys.exit("Vipiskani faqat shifokor (rol 4) chiqaradi — shifokor tokeni bilan ishga tushiring.")
    else:
        # Har bemorniki o'z davolovchi shifokori nomidan: tokenlar shu yerda, xotirada yaratiladi
        if not db():
            sys.exit("Baza ochilmadi — tokensiz `vipiska-create` faqat serverda ishlaydi (yoki --token-file bering).")
        minter = Minter(a.appsettings)
        primary = primary_doctors(imported_by_patient(state).keys(), a.clinic, imported_ids(state))
    done = state.setdefault("discharges", {})
    mine = {pid: {(u["type"], int(u["id"])) for u in ups if u.get("status") == 2}
            for pid, ups in imported_by_patient(state).items()}
    if a.pdf:
        os.makedirs(a.pdf, exist_ok=True)
    made = skipped = 0
    for row in read_csv(a.vipiska):
        raw_pid = (row.get("bemor_id") or "").strip()
        if not raw_pid.isdigit():
            continue
        pid, who = int(raw_pid), (row.get("bemor") or "").strip()
        if raw_pid in done:
            continue
        ib = (row.get("ib_raqami") or "").strip()
        doc, adm, dis = (parse_day(row.get(k)) for k in ("vipiska_sanasi", "yotqizilgan", "chiqarilgan"))
        if not ib or not adm or not dis:
            log(f"  O'TKAZILDI {who}: ib_raqami / yotqizilgan / chiqarilgan to'ldirilmagan")
            skipped += 1
            continue
        if adm > dis:
            log(f"  O'TKAZILDI {who}: yotqizilgan sana chiqarilgan sanadan keyin")
            skipped += 1
            continue
        tok, doc_id, doc_name = None, None, ""
        if minter:
            raw_doc = (row.get("shifokor_id") or "").strip()
            doc_id = int(raw_doc) if raw_doc.isdigit() else primary.get(pid)
            if not doc_id:
                log(f"  O'TKAZILDI {who}: davolovchi shifokor biriktirilmagan (avval taqsimlash skripti)")
                skipped += 1
                continue
            if users is None or doc_id not in users:
                users = {**(users or {}), **doctor_users([doc_id])}
            user = users.get(doc_id)
            if not user or user["role"] != 4:
                log(f"  O'TKAZILDI {who}: doctors.id {doc_id} shifokor (rol 4) emas")
                skipped += 1
                continue
            tok, doc_name = minter.token(user), user["name"]
        r = api.call("GET", "discharge-summaries/candidates", token=tok,
                     params={"patientId": pid, "admissionDate": adm.isoformat(), "dischargeDate": dis.isoformat()})
        if not r.ok:
            log(f"  O'TKAZILDI {who}: {r.status_code} {r.text[:160]}")
            skipped += 1
            continue
        items = [{"type": c["type"], "id": c["id"]} for c in (r.json().get("analyses") or [])
                 if (c["type"], c["id"]) in mine.get(pid, set()) or (not a.only_imported and c.get("inPeriod"))]
        if not items:
            log(f"  O'TKAZILDI {who}: vipiskaga kiradigan tayyor tahlil yo'q (avval check/retry)")
            skipped += 1
            continue
        body = {
            "patientId": pid, "historyNumber": ib[:50],
            "documentDate": (doc or datetime.date.today()).isoformat(),
            "admissionDate": adm.isoformat(), "dischargeDate": dis.isoformat(),
            "diagnosisMain": (row.get("asosiy_tashxis") or "").strip() or None,
            "diagnosisConcomitant": (row.get("yoldosh_tashxis") or "").strip() or None,
            "diagnosisComplications": (row.get("asoratlar") or "").strip() or None,
            "items": items, "complaintIds": [], "consultationIds": [], "prescriptions": [],
            "includePatientCopy": True,
        }
        r = api.call("POST", "discharge-summaries", token=tok, json=body)
        if not r.ok:
            log(f"  XATO {who}: {r.status_code} {r.text[:200]}")
            skipped += 1
            continue
        did = r.json().get("id")
        done[raw_pid] = {"id": did, "history": ib, **({"doctor_id": doc_id} if doc_id else {})}
        save_state(a.state, state)
        made += 1
        log(f"  vipiska {did}: {who} · ИБ {ib} · {adm}…{dis} · {len(items)} ta tahlil"
            + (f" · shifokor {doc_name}" if doc_name else ""))
        if a.pdf:
            r = api.call("GET", f"report/discharge/{did}", token=tok, params={"lang": a.lang})
            if r.ok:
                name = re.sub(r"[^A-Za-z0-9_\-]+", "_", f"{who}_{ib}").strip("_") or str(did)
                with open(os.path.join(a.pdf, f"vipiska_{name}_{did}.pdf"), "wb") as fh:
                    fh.write(r.content)
            else:
                log(f"    PDF yuklanmadi: {r.status_code}")
        time.sleep(1.5)  # umumiy API chegarasi: 100 so'rov / daqiqa
    by_doc = collections.Counter(v.get("doctor_id") for v in done.values() if v.get("doctor_id"))
    log(f"vipiska yaratildi: {made}, o'tkazildi: {skipped}, avval yaratilgan: {len(done) - made}"
        + (f"; shifokorlar: {len(by_doc)} xil" if by_doc else ""))


def summary(state):
    st = {}
    for u in state["uploads"].values():
        k = ("takror" if u.get("duplicate") else "yuklash xatosi" if u.get("error")
             else STATUS_NAMES.get(u.get("status"), "noma'lum"))
        st[k] = st.get(k, 0) + 1
    log(f"bemorlar: {len(state['patients'])}, tahlillar: {len(state['uploads'])} — {st}")


def main():
    ap = argparse.ArgumentParser(description="EKG / Holter / SMAD fayllarini platformaga yuklash")
    ap.add_argument("command", choices=["run", "check", "retry", "doctors", "match",
                                        "vipiska-template", "vipiska-create"])
    ap.add_argument("--plan", default="plan.json")
    ap.add_argument("--root", help="fayllar ildizi (standart: plan.json turgan papka)")
    ap.add_argument("--state", default="state.json")
    ap.add_argument("--token-file")
    ap.add_argument("--api", default="https://api.nmed.uz/api")
    ap.add_argument("--lang", default="uz", help="AI xulosasi tili: uz | ru | en")
    ap.add_argument("--rate", type=float, default=6, help="AI so'rovlari / daqiqa (API chegarasi 10, umumiy)")
    ap.add_argument("--limit", type=int, default=0, help="shuncha tahlildan keyin to'xtash (sinov)")
    ap.add_argument("--only", help="faqat shu turlar, vergul bilan: ecg,holter,smad")
    ap.add_argument("--main-doctor", type=int,
                    help="Holter/SMAD hisobot muallifi — doctors.id (standart: token egasi, shifokor bo'lsa)")
    ap.add_argument("--max-queue", type=int, default=8,
                    help="AI kutayotgan tahlillar shundan ko'p bo'lsa kutiladi (0 — o'chiq)")
    ap.add_argument("--dry-run", action="store_true", help="run: faqat reja va fayllarni tekshirish")
    ap.add_argument("--retry-errors", action="store_true",
                    help="run: yuklashda rad etilgan (yuklash xatosi) fayllarni ham qayta yuborish")
    ap.add_argument("--assign", help="run: biriktirish.csv — ismsiz EKG larni MAVJUD bemorlarga yuklash")
    ap.add_argument("--out", help="match: natija fayli (standart biriktirish.csv)")
    ap.add_argument("--clinic", type=int, help="match: klinika id (standart — token egasining klinikasi)")
    ap.add_argument("--spread", action="store_true",
                    help="match: bo'sh qolgan EKG larni EKG si yo'q bemorlarga ixtiyoriy taqsimlash")
    ap.add_argument("--force", action="store_true", help="match / vipiska-template: mavjud CSV ni qayta yozish")
    ap.add_argument("--vipiska", default="vipiska.csv", help="vipiska jadvali")
    ap.add_argument("--ib-prefix", help="vipiska-template: bo'sh ИБ raqamlarini PREFIKS001… bilan to'ldirish")
    ap.add_argument("--only-imported", action="store_true",
                    help="vipiska-create: faqat shu importdagi tahlillar (yotish davridagi boshqalarisiz)")
    ap.add_argument("--pdf", help="vipiska-create: PDF larni shu papkaga yuklab olish")
    ap.add_argument("--attach-doctor", action="store_true",
                    help="run: tahlilga shifokorni (--main-doctor yoki token egasi) biriktirish; standart — yo'q")
    ap.add_argument("--appsettings", default="/projects/nmed/api.nmed.uz",
                    help="vipiska-create (tokensiz): API papkasi — Jwt:Key shu yerdagi appsettings*.json dan")
    a = ap.parse_args()
    a.only = {x.strip() for x in a.only.split(",")} if a.only else None
    if a.only and a.only - set(KINDS):
        sys.exit(f"--only: noma'lum tur {sorted(a.only - set(KINDS))}")
    no_token_ok = (a.command == "run" and a.dry_run) or a.command in ("vipiska-template", "vipiska-create") \
        or (a.command == "match" and a.clinic)
    if not a.token_file and not no_token_ok:
        sys.exit("--token-file kerak")
    {"run": cmd_run, "check": cmd_check, "retry": cmd_retry, "doctors": cmd_doctors, "match": cmd_match,
     "vipiska-template": cmd_vipiska_template, "vipiska-create": cmd_vipiska_create}[a.command](a)


if __name__ == "__main__":
    main()
