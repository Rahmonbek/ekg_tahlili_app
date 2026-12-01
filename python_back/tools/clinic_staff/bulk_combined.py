"""Klinika bemorlari uchun ommaviy kompleks AI xulosa (bir martalik).

Tanlash qoidasi (loyiha egasi bilan kelishilgan, 2026-12-01):
  * Klinikaning tayyor (status 2, AI jiddiyligi 1..3), o'chirilmagan va hali
    HECH BIR kompleks xulosaga kirmagan tahlillari olinadi.
  * Har bemorga — eng yangi `--max-items` (10) tagacha tahlil, faqat bemorning
    eng oxirgi tahlilidan `--window-days` (365) kun ichidagilari; kamida 2 ta.
  * Tartib: avval yurak tahlili (EKG/Holter/SMAD) VA laboratoriyasi bor
    bemorlar, keyin tahlili ko'plari; `--count` (200) ta.
  * Xulosa bemorning DAVOLOVCHI shifokori nomidan yaratiladi (bemor
    tahlillariga eng ko'p biriktirilgan faol shifokor) — xulosa uning
    ro'yxatida ko'rinadi va «shifokor xulosasi»ni u yozadi. Shifokori yo'q
    bemor o'tkazib yuboriladi.

Oddiy yaratish bilan AYNAN bir xil yo'l: `POST api/combined-analyses/create`
(tekshiruv, takror himoyasi, tarif, AI). Shifokor tokenlari SERVERNING O'ZIDA
`Jwt:Key` bilan yaratiladi — faqat xotirada, faylga va ekranga chiqmaydi.

Buyruqlar (serverda, `/projects/nmed/analyse.nmed.uz` dan):
    plan   — nomzodlarni tanlab `--state` fayliga MUZLATADI (hech narsa yubormaydi).
             Qayta tanlash: --force
    run    — rejadagi bemorlarga xulosa yaratadi (avval `--limit 5`)
    check  — holat (bazadan)
    retry  — xato bilan tugagan / yuborilmay qolganlarni qayta yuboradi

Holat fayli to'xtab qolganda joyidan davom etishga imkon beradi; reja muzlatilgan,
chunki yaratilgan xulosaga kirgan tahlillar keyingi tanlashda chiqib ketadi.
"""
import argparse
import collections
import datetime
import json
import os
import sys
import time

sys.path.insert(0, os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..")))
from sqlalchemy import text  # noqa: E402

from database import SessionLocal  # noqa: E402

TYPES = {
    "ecg": ("ecg_analyses", "ecg_analyse_doctors", "ecg_analyse_id"),
    "holter": ("holter_analyses", "holter_analyse_doctors", "holter_analyse_id"),
    "smad": ("smad_analyses", "smad_analyse_doctors", "smad_analyse_id"),
    "lab": ("lab_analyses", "lab_analyse_doctors", "lab_analyse_id"),
}
NS = "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/"
STATUS = {0: "navbatda", 1: "AI ishlamoqda", 2: "tayyor", -1: "AI xatosi"}


def log(msg=""):
    print(f"{datetime.datetime.now():%H:%M:%S} {msg}" if msg else "", flush=True)


def q(sql, params=None):
    with SessionLocal() as db:
        return db.execute(text(sql), params or {}).all()


# ── Holat ────────────────────────────────────────────────────────────────────
def load_state(path):
    if os.path.exists(path):
        # utf-8-sig: Windows da tahrirlangan (BOM li) fayl ham o'qilsin
        with open(path, encoding="utf-8-sig") as fh:
            return json.load(fh)
    return None


def save_state(path, state):
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as fh:
        json.dump(state, fh, ensure_ascii=False, indent=1)
    os.replace(tmp, path)


# ── Tanlash ──────────────────────────────────────────────────────────────────
def clinic_doctors(clinic):
    """Faol shifokorlar: doctors.id → {user_id, role, name, login}."""
    rows = q("SELECT d.id, u.id, u.role_id, concat_ws(' ', d.lastname, d.firstname), "
             "       COALESCE(d.phone, u.email, u.id::text) "
             "  FROM users u JOIN doctors d ON d.user_id = u.id "
             " WHERE u.clinic_id = :c AND u.role_id = 4 AND u.status", {"c": clinic})
    return {r[0]: {"user_id": r[1], "role": r[2], "name": r[3], "login": r[4]} for r in rows}


def select_plan(a):
    union = " UNION ALL ".join(
        f"SELECT '{t}' AS t, x.id, x.patient_id, COALESCE(x.analysis_date, x.created_at) AS d "
        f"  FROM {table} x "
        f" WHERE x.clinic_id = :c AND x.deleted_at IS NULL AND x.status = 2 "
        f"   AND x.ai_severity IN ('1', '2', '3') "
        f"   AND NOT EXISTS (SELECT 1 FROM combined_analysis_items i "
        f"                    WHERE i.analysis_type = '{t}' AND i.analysis_id = x.id)"
        for t, (table, _, _) in TYPES.items())
    rows = q(f"SELECT t, id, patient_id, d FROM ({union}) s WHERE d IS NOT NULL", {"c": a.clinic})

    by_patient = collections.defaultdict(list)
    for t, aid, pid, d in rows:
        by_patient[pid].append((d, t, aid))

    window = datetime.timedelta(days=a.window_days)
    cands = {}
    for pid, items in by_patient.items():
        items.sort(key=lambda x: (x[0], x[2]), reverse=True)
        latest = items[0][0]
        chosen = [x for x in items if x[0] >= latest - window][:a.max_items]
        if len(chosen) >= 2:
            cands[pid] = chosen

    # Davolovchi shifokor — tanlangan tahlillarga eng ko'p biriktirilgani
    doctors = clinic_doctors(a.clinic)
    links = collections.defaultdict(collections.Counter)
    for t, (_, link, col) in TYPES.items():
        ids = [aid for ch in cands.values() for _, tt, aid in ch if tt == t]
        if not ids:
            continue
        owner = {aid: pid for pid, ch in cands.items() for _, tt, aid in ch if tt == t}
        for aid, did in q(f"SELECT {col}, doctor_id FROM {link} WHERE {col} = ANY(:ids)", {"ids": ids}):
            if did in doctors:
                links[owner[aid]][did] += 1

    names = dict(q("SELECT id, concat_ws(' ', lastname, firstname) FROM patients WHERE id = ANY(:ids)",
                   {"ids": list(cands)})) if cands else {}
    ranked, no_doctor = [], 0
    for pid, ch in cands.items():
        if not links[pid]:
            no_doctor += 1
            continue
        doc = sorted(links[pid].items(), key=lambda kv: (-kv[1], kv[0]))[0][0]
        cardio = sum(1 for _, t, _ in ch if t != "lab")
        lab = len(ch) - cardio
        ranked.append({
            "patient_id": pid,
            "patient": names.get(pid, ""),
            "doctor_id": doc,
            "doctor": doctors[doc]["name"],
            "mixed": cardio > 0 and lab > 0,
            "cardio": cardio,
            "lab": lab,
            "latest": ch[0][0].date().isoformat(),
            "items": [[t, aid] for _, t, aid in ch],
        })
    # yurak+lab oldin → tahlili ko'p → oxirgi tahlili yangi
    ranked.sort(key=lambda p: (not p["mixed"], -len(p["items"]), -int(p["latest"].replace("-", "")),
                               p["patient_id"]))
    return ranked, len(cands), no_doctor


def cmd_plan(a):
    state = load_state(a.state)
    if state and state.get("plan") and not a.force:
        log(f"Reja allaqachon bor ({a.state}, {len(state['plan'])} bemor). Qayta tanlash: --force")
        print_plan(state["plan"], None, None)
        return
    if state and state.get("done") and a.force:
        sys.exit("Rejadan xulosalar yaratilgan — --force holatni buzadi. Yangi reja uchun boshqa --state bering.")
    ranked, total, no_doctor = select_plan(a)
    plan = ranked[:a.count]
    save_state(a.state, {"clinic": a.clinic, "created": datetime.datetime.now().isoformat(timespec="seconds"),
                         "rules": {"count": a.count, "window_days": a.window_days, "max_items": a.max_items},
                         "plan": plan, "done": {}})
    print_plan(plan, total, no_doctor, mixed_total=sum(1 for p in ranked if p["mixed"]))
    log(f"Reja saqlandi: {a.state}. Hech narsa yuborilmadi. Sinov: run --limit 5")


def print_plan(plan, total, no_doctor, mixed_total=None):
    if total is not None:
        log(f"Mos bemorlar (2+ tayyor tahlil, bir davrda): {total}; shifokori yo'q — o'tkazildi: {no_doctor}; "
            f"yurak+laboratoriya: {mixed_total}")
    n = len(plan)
    if not n:
        log("Rejada bemor yo'q.")
        return
    mixed = sum(1 for p in plan if p["mixed"])
    sizes = collections.Counter(len(p["items"]) for p in plan)
    types = collections.Counter(t for p in plan for t, _ in p["items"])
    log(f"Rejada: {n} bemor = {n} ta kompleks xulosa (AI so'rovi); yurak+laboratoriya: {mixed}, faqat bir tur: {n - mixed}")
    log("Tahlillar soni bo'yicha: " + ", ".join(f"{k} ta — {v}" for k, v in sorted(sizes.items())))
    log("Kiradigan tahlillar: " + ", ".join(f"{t} {c}" for t, c in types.most_common()))
    by_doc = collections.Counter(p["doctor"] for p in plan)
    log(f"Shifokorlar: {len(by_doc)} xil — " + ", ".join(f"{d} {c}" for d, c in by_doc.most_common()))
    log("Birinchi 10 tasi:")
    for p in plan[:10]:
        kinds = collections.Counter(t for t, _ in p["items"])
        log(f"  {p['patient_id']:6} {p['patient'][:28]:28} {' '.join(f'{t}:{c}' for t, c in kinds.items()):22} "
            f"oxirgisi {p['latest']} · {p['doctor']}")


# ── Yuborish ─────────────────────────────────────────────────────────────────
class Minter:
    """Qisqa muddatli shifokor tokenlari — serverda, faqat xotirada."""

    def __init__(self, folder):
        import jwt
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
            "http://schemas.microsoft.com/ws/2008/06/identity/claims/role": "Doctor",
            "iss": self._s.get("Issuer"), "aud": self._s.get("Audience"), "exp": exp,
        }, self._s["Key"], algorithm="HS256")
        self._cache[user["user_id"]] = (tok, exp)
        return tok


def post_create(session, a, token, body):
    """So'rov; 429/tarmoq/5xx da kutib qayta urinadi. (javob kodi, json | matn)."""
    import requests
    for attempt in range(6):
        try:
            r = session.post(f"{a.api.rstrip('/')}/combined-analyses/create", json=body,
                             headers={"Authorization": f"Bearer {token}"}, timeout=120)
        except requests.RequestException as e:
            wait = min(300, 15 * (attempt + 1))
            log(f"  tarmoq xatosi ({type(e).__name__}), {wait} s kutiladi")
            time.sleep(wait)
            continue
        if r.status_code == 429:
            log("  429 — AI so'rovlari chegarasi, 30 s kutiladi")
            time.sleep(30)
            continue
        if r.status_code >= 500 and attempt < 3:
            log(f"  {r.status_code} — 20 s kutiladi")
            time.sleep(20)
            continue
        try:
            return r.status_code, r.json()
        except ValueError:
            return r.status_code, r.text[:300]
    return 0, "urinishlar tugadi"


def queue_size():
    """Butun saytda AI kutayotgan kompleks xulosalar (xodimlarniki ham)."""
    return q("SELECT count(*) FROM combined_analyses WHERE status IN (0, 1) "
             "AND created_at > now() - interval '2 hours'")[0][0]


def wait_queue(limit):
    waited = 0
    while True:
        n = queue_size()
        if n < limit:
            if waited:
                log(f"  navbat {n} — davom etiladi ({waited} s kutildi)")
            return
        if not waited:
            log(f"  serverda {n} ta kompleks xulosa AI da — kutiladi")
        time.sleep(15)
        waited += 15


def ai_failing(ids):
    """Oxirgi tugagan 5 ta xulosaning HAMMASI xato (-1) — OpenAI balansi/kalit muammosi."""
    if len(ids) < 5:
        return False
    rows = q("SELECT status FROM combined_analyses WHERE id = ANY(:ids) AND status IN (2, -1) "
             "ORDER BY id DESC LIMIT 5", {"ids": ids})
    return len(rows) == 5 and all(r[0] == -1 for r in rows)


def send(a, entries, state, label):
    import requests
    doctors = clinic_doctors(state["clinic"])
    minter = Minter(a.appsettings)
    session = requests.Session()
    interval = 60.0 / a.rate
    last, sent, created = 0.0, 0, []
    for p in entries:
        if a.limit and sent >= a.limit:
            break
        key = str(p["patient_id"])
        user = doctors.get(p["doctor_id"])
        if not user:
            state["done"][key] = {"error": f"shifokor {p['doctor_id']} faol emas yoki klinikada yo'q"}
            save_state(a.state, state)
            log(f"  O'TKAZILDI {p['patient']}: shifokor {p['doctor_id']} topilmadi")
            continue
        wait_queue(a.max_queue)
        pause = last + interval - time.time()
        if pause > 0:
            time.sleep(pause)
        last = time.time()
        body = {"patientId": p["patient_id"], "lang": a.lang,
                "items": [{"type": t, "id": aid} for t, aid in p["items"]]}
        code, resp = post_create(session, a, minter.token(user), body)
        sent += 1
        if code == 200 and isinstance(resp, dict) and resp.get("combined_id"):
            cid = resp["combined_id"]
            state["done"][key] = {"combined_id": cid, "status": resp.get("status"), "reused": bool(resp.get("reused"))}
            created.append(cid)
            log(f"  {label} #{cid}: {p['patient']} · {len(p['items'])} tahlil · {p['doctor']}"
                + (" (avvaldan bor edi)" if resp.get("reused") else ""))
        elif code == 402:
            state["done"][key] = {"error": "402 tarif limiti"}
            save_state(a.state, state)
            sys.exit("402 — klinikaning tarif limiti/balansi tugagan. To'ldirilgach o'sha buyruqni qayta bering.")
        elif code == 401:
            sys.exit("401 — token qabul qilinmadi. --appsettings va serverdagi Jwt sozlamasini tekshiring.")
        else:
            msg = resp.get("message") if isinstance(resp, dict) else resp
            state["done"][key] = {"error": f"{code} {msg}"[:300]}
            log(f"  XATO {code} {p['patient']}: {msg}")
        save_state(a.state, state)
        if sent % 10 == 0 and ai_failing(created):
            log("TO'XTATILDI: oxirgi 5 ta xulosaning hammasi AI xatosi bilan tugadi — OpenAI balansini tekshiring.")
            log("Keyin: check → retry → run (joyidan davom etadi).")
            sys.exit(2)
    log(f"yuborildi: {sent}")
    summary(state)


def cmd_run(a):
    state = load_state(a.state)
    if not state or not state.get("plan"):
        sys.exit(f"Reja yo'q ({a.state}). Avval: plan")
    todo = [p for p in state["plan"] if str(p["patient_id"]) not in state["done"]]
    log(f"Rejada {len(state['plan'])}, yuborilmagan {len(todo)}"
        + (f", shu safar {min(a.limit, len(todo))} tasi" if a.limit else ""))
    send(a, todo, state, "xulosa")


def refresh(state):
    ids = [d["combined_id"] for d in state["done"].values() if d.get("combined_id")]
    if ids:
        for cid, st in q("SELECT id, status FROM combined_analyses WHERE id = ANY(:ids)", {"ids": ids}):
            for d in state["done"].values():
                if d.get("combined_id") == cid:
                    d["status"] = st
        found = {r[0] for r in q("SELECT id FROM combined_analyses WHERE id = ANY(:ids)", {"ids": ids})}
        for d in state["done"].values():
            if d.get("combined_id") and d["combined_id"] not in found:
                d["status"] = "o'chirilgan"


def summary(state):
    c = collections.Counter()
    for d in state["done"].values():
        c["yuborilmadi (xato)" if d.get("error") else STATUS.get(d.get("status"), str(d.get("status")))] += 1
    left = len(state["plan"]) - len(state["done"])
    parts = [f"{k} {v}" for k, v in c.most_common()] + ([f"hali yuborilmagan {left}"] if left else [])
    log(f"rejada {len(state['plan'])}: " + ", ".join(parts))


def cmd_check(a):
    state = load_state(a.state)
    if not state:
        sys.exit(f"Holat fayli yo'q: {a.state}")
    refresh(state)
    save_state(a.state, state)
    names = {str(p["patient_id"]): p["patient"] for p in state["plan"]}
    for key, d in state["done"].items():
        if d.get("error") or d.get("status") in (-1, "o'chirilgan"):
            log(f"  {names.get(key, key)}: {d.get('error') or STATUS.get(d.get('status'), d.get('status'))}")
    summary(state)


def cmd_retry(a):
    state = load_state(a.state)
    if not state:
        sys.exit(f"Holat fayli yo'q: {a.state}")
    refresh(state)
    bad = {k for k, d in state["done"].items()
           if (d.get("error") and not d["error"].startswith("shifokor")) or d.get("status") == -1}
    entries = [p for p in state["plan"] if str(p["patient_id"]) in bad]
    log(f"qayta yuboriladi: {len(entries)}")
    for p in entries:
        state["done"].pop(str(p["patient_id"]), None)
    send(a, entries, state, "qayta")


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("command", choices=["plan", "run", "check", "retry"])
    ap.add_argument("--clinic", type=int, default=6)
    ap.add_argument("--count", type=int, default=200, help="nechta bemor (= nechta kompleks xulosa)")
    ap.add_argument("--window-days", type=int, default=365, help="oxirgi tahlildan shuncha kun ichidagilar")
    ap.add_argument("--max-items", type=int, default=10)
    ap.add_argument("--state", default="combined_state.json")
    ap.add_argument("--force", action="store_true", help="plan: rejani qayta tanlash")
    ap.add_argument("--api", default="https://api.nmed.uz/api")
    ap.add_argument("--appsettings", default="/projects/nmed/api.nmed.uz", help="Jwt sozlamasi turgan API papkasi")
    ap.add_argument("--lang", default="uz")
    ap.add_argument("--rate", type=float, default=4, help="so'rov / daqiqa (sayt chegarasi 10, umumiy)")
    ap.add_argument("--max-queue", type=int, default=4, help="AI da shundan ko'p kompleks xulosa bo'lsa kutiladi")
    ap.add_argument("--limit", type=int, default=0, help="shuncha so'rovdan keyin to'xtash (sinov)")
    a = ap.parse_args()
    if not 2 <= a.max_items <= 10:
        sys.exit("--max-items 2..10 bo'lishi kerak")
    {"plan": cmd_plan, "run": cmd_run, "check": cmd_check, "retry": cmd_retry}[a.command](a)


if __name__ == "__main__":
    main()
