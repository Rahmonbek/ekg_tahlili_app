"""EKG rasmlari + Holter/SMAD PDF lari → yuklash rejasi (tarmoq yo'q, AI yo'q).

Bemor ma'lumoti FAYLNING O'ZIDAN olinadi:
  * Holter PDF  — «ФИО пациента: … Пол: … Возраст: NГод», «Начало: sana»
  * SMAD PDF    — sarlavhadan keyingi qator (F.I.O.), «Имя пациента: Мужчина/Женщина
                  Возраст: N», «Начало Теста» / «Тест закончен»
  * EKG rasmi   — lentaga qo'lda yozilgan familiya/yil va bosma sana. Ular
                  `ekg_rasmlar.csv` da (ko'z bilan o'qilgan); o'qilmaganlari
                  `ushlab_turildi` — familiya/ism to'ldirilib, holat `ok` qilinsa
                  va skript qayta ishga tushirilsa rejaga qo'shiladi.

Qoidalar:
  * Ism-familiya lotincha KATTA harflarda (laboratoriya importidagi `translit`).
  * Tug'ilgan yil faqat faylda ANIQ yozilgan bo'lsa (fayl nomi / F.I.O. / lenta)
    → `YYYY-01-01`; aks holda tug'ilgan sana BO'SH, yosh AI ga `age` bilan boradi.
  * Jins: fayldagi; familiya qo'shimchasi (-ova/-eva ↔ -ov/-ev) unga zid bo'lsa —
    familiya bo'yicha (apparatda «Мужской» standart qolib ketgan holatlar).
  * Bir bemor = familiya + ism bosh harfi + tug'ilgan yil (yil yo'q bo'lsa
    «tekshiruv yili − yosh» ±1 yil).
  * Aynan bir xil mazmunli fayl (sha256) bir marta yuklanadi.

Ishlatish:
    python build_plan.py --src "C:\\Users\\...\\Downloads\\ecg" --out ..
Natija (`--out` papkasida): files/, plan.json, skipped.csv, report.txt
"""
import argparse
import collections
import csv
import datetime
import hashlib
import io
import json
import os
import re
import shutil
import sys

from pypdf import PdfReader

_MAP = {
    "А": "A", "Б": "B", "В": "V", "Г": "G", "Д": "D", "Ё": "YO", "Ж": "J", "З": "Z",
    "И": "I", "Й": "Y", "К": "K", "Л": "L", "М": "M", "Н": "N", "О": "O", "П": "P",
    "Р": "R", "С": "S", "Т": "T", "У": "U", "Ф": "F", "Х": "X", "Ц": "TS", "Ч": "CH",
    "Ш": "SH", "Щ": "SH", "Ъ": "'", "Ы": "I", "Ь": "", "Э": "E", "Ю": "YU", "Я": "YA",
    "Ў": "O'", "Қ": "Q", "Ғ": "G'", "Ҳ": "H", "І": "I", "Ә": "A", "Ө": "O", "Ү": "U",
}
_VOWELS = set("АЕЁИОУЫЭЮЯЎ")
IMAGE_EXT = (".jpg", ".jpeg", ".png")
MAX_BYTES = 25 * 1024 * 1024  # server chegarasi (file_validator.MAX_FILE_SIZE)
TODAY = datetime.date.today()


def translit(text):
    """Kirill → o'zbek lotin (KATTA harflar). «Е» so'z boshida va unlidan keyin — YE."""
    s = (text or "").upper().replace("‘", "'").replace("’", "'").replace("`", "'")
    out, prev = [], ""
    for ch in s:
        if ch == "Е":
            out.append("YE" if (not prev or not prev.isalpha() or prev in _VOWELS or prev in "ЪЬ") else "E")
        elif ch in _MAP:
            out.append(_MAP[ch])
        else:
            out.append(ch)
        prev = ch
    res = "".join(out)
    res = re.sub(r"[^A-Z' \-]", " ", res)
    return re.sub(r"\s{2,}", " ", res).strip(" -'")


def initial(first):
    for dig in ("SH", "CH", "YO", "YU", "YA", "TS", "O'", "G'"):
        if first.startswith(dig):
            return dig
    return first[:1]


def split_name(fio):
    """«Пулатова Муниса 1973» → (PULATOVA, MUNISA). Raqam va tinish belgilari tashlanadi."""
    words = [w for w in re.sub(r"[.,]", " ", fio or "").split() if not w.isdigit()]
    if not words:
        return "", ""
    return translit(words[0]), translit(" ".join(words[1:]))


def year_in(text):
    """Matndagi tug'ilgan yil (1900..hozir) — aniq 4 xonali son."""
    for m in re.finditer(r"(?<!\d)(19\d\d|20[0-2]\d)(?!\d)", text or ""):
        y = int(m.group(1))
        if 1900 <= y <= TODAY.year:
            return y
    return None


def surname_gender(last):
    if re.search(r"(OVA|EVA|YEVA)$", last):
        return "female"
    if re.search(r"(OV|EV|YEV)$", last):
        return "male"
    return None


def parse_date(v):
    m = re.search(r"(\d{4})[.\-/](\d{1,2})[.\-/](\d{1,2})", v or "")
    if not m:
        return None
    try:
        d = datetime.date(int(m.group(1)), int(m.group(2)), int(m.group(3)))
    except ValueError:
        return None
    # 2010 dan oldingi yoki kelajakdagi sana — apparat soati sozlanmagan
    return d if datetime.date(2010, 1, 1) <= d <= TODAY else None


def sex_of(v):
    v = (v or "").strip().lower()
    if v.startswith(("муж", "male", "erk")):
        return "male"
    if v.startswith(("жен", "female", "ayol")):
        return "female"
    return None


def read_pdf(path):
    reader = PdfReader(path)
    texts = []
    for pg in reader.pages[:3]:
        try:
            texts.append(pg.extract_text() or "")
        except Exception:  # noqa: BLE001 — bitta sahifa o'qilmasa qolganlari yetarli
            texts.append("")
    return "\n".join(texts), len(reader.pages)


def parse_pdf(name, text):
    """PDF matnidan: tur, F.I.O., jins, yosh, sana. Tur aniqlanmasa `None`."""
    notes = []
    if "Холтера" in text or "HOLTER" in text.upper():
        kind = "holter"
        m = (re.search(r"ФИО пациента:\s*(.*?)\s*Пол:\s*(\S*)\s*Возраст:\s*(\d*)", text)
             or re.search(r"Name:\s*(.*?)\s*Sex:\s*(\S*)\s*Age:\s*(\d*)", text))
        if not m:
            return None
        fio, sex, age = m.group(1), sex_of(m.group(2)), m.group(3)
        s = re.search(r"(?:Начало|Start):\s*([\d.\-/]+)", text)
        raw_date = s.group(1) if s else ""
        date = parse_date(raw_date)
        # Hisobot chop etilgan vaqt (kompyuter soati) yozuv sanasidan 1 yildan ko'p farq
        # qilsa — registrator soati sozlanmagan (masalan «Начало: 2017», chop etilgan 2024)
        printed = parse_date((re.search(r"Print Time:\s*([\d\-]+)", text) or [None, ""])[1])
        if date and printed and abs((printed - date).days) > 366:
            notes.append(f"yozuv sanasi {date} chop etilgan sanadan ({printed}) juda uzoq — "
                         "registrator soati sozlanmagan, sana yuborilmaydi")
            date, raw_date = None, ""
    elif "Кровяного давления" in text:
        kind = "smad"
        m = re.search(r"Имя пациента:\s*(.*?)\s*Возраст:\s*(\d*)", text)
        n = re.search(r"Отчет Амбулаторного Кровяного давления\s*\n\s*(.+)", text)
        if not m or not n:
            return None
        fio, sex, age = n.group(1), sex_of(m.group(1)), m.group(2)
        # «Начало Теста» va «Тест закончен» matnda o'rni almashib chiqadi — kichigi boshlanish
        ds = [parse_date(x) for x in re.findall(r"\d{4}/\d{1,2}/\d{1,2}", text[:700])]
        raw_date = ", ".join(re.findall(r"\d{4}/\d{1,2}/\d{1,2}", text[:700])[:2])
        ds = [d for d in ds if d]
        date = min(ds) if ds else None
    else:
        return None
    if raw_date and not date:
        notes.append(f"fayldagi sana ({raw_date}) noto'g'ri — apparat soati sozlanmagan, sana yuborilmaydi")
    age = int(age) if age else None
    if age is not None and not 14 <= age <= 110:
        notes.append(f"faylda yosh «{age}» — xato bo'lishi mumkin, AI ga yuborilmaydi")
        age = None
    last, first = split_name(fio)
    # Kasallik tarixi raqami (bo'lsa) — vipiska shablonida ИБ raqami sifatida taklif qilinadi
    hist = re.search(r"№ истории болезни:[ \t]*([0-9A-Za-zА-Яа-я/\-]+)", text)
    history_no = hist.group(1) if hist and re.search(r"\d", hist.group(1)) else None
    year = year_in(fio) or year_in(os.path.splitext(name)[0])
    # fayl nomidagi yil yoshga zid bo'lsa (±2 yildan ko'p) — ishonilmaydi
    if year and age is not None and date and abs((date.year - age) - year) > 2:
        notes.append(f"fayl nomidagi yil {year} yoshga ({age}) mos emas — yil olinmadi")
        year = None
    return {"type": kind, "fio": fio.strip(), "lastname": last, "firstname": first, "gender": sex,
            "age": age, "date": date, "year": year, "notes": notes, "history_no": history_no}


LATIN_NAME = re.compile(r"^[A-Z'\-. ]+$")  # server qoidasi: Helpers/PatientInput.NameRegex


def like_pattern(raw):
    """Lentada ko'ringan familiya qismi → lotincha LIKE naqshi: «…жонова» → %JONOVA,
    «Карим…» → KARIM%, «И?гелдиева» → I%GELDIYEVA. Hech narsa ko'rinmasa — None."""
    raw = (raw or "").strip()
    if not raw:
        return None
    parts = [translit(x) for x in re.split(r"[…?]+", raw)]
    pat = "%".join(parts)
    return pat if pat.strip("%") else None


def read_ecg_csv(path):
    with open(path, encoding="utf-8-sig", newline="") as fh:
        head = fh.readline()
        fh.seek(0)
        delim = ";" if head.count(";") >= head.count(",") else ","
        return list(csv.DictReader(fh, delimiter=delim))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--src", required=True, help="asl fayllar papkasi")
    ap.add_argument("--out", required=True, help="import papkasi (plan.json, files/ shu yerda)")
    ap.add_argument("--csv", help="EKG rasmlari jadvali (standart: <out>/ekg_rasmlar.csv)")
    a = ap.parse_args()
    ecg_csv = a.csv or os.path.join(a.out, "ekg_rasmlar.csv")

    records, skipped, seen_sha, held = [], [], {}, []

    def sha_of(path):
        with open(path, "rb") as fh:
            return hashlib.sha256(fh.read()).hexdigest()

    def take(path, name):
        """Hajm va takror tekshiruvi. Yaroqli bo'lsa (sha, hajm), aks holda None."""
        size = os.path.getsize(path)
        if size > MAX_BYTES:
            skipped.append((name, "fayl 25 MB dan katta", ""))
            return None
        digest = sha_of(path)
        if digest in seen_sha:
            skipped.append((name, f"aynan takror fayl: {seen_sha[digest]}", ""))
            return None
        seen_sha[digest] = name
        return digest, size

    # ── PDF: Holter / SMAD ────────────────────────────────────────────────
    # «Fayl (2).pdf» asl nusxadan KEYIN ko'riladi — takror deb aynan u tashlanadi
    for name in sorted(os.listdir(a.src), key=lambda n: (re.sub(r"\s*\(\d+\)", "", n), len(n))):
        path = os.path.join(a.src, name)
        ext = os.path.splitext(name)[1].lower()
        if not os.path.isfile(path) or ext in IMAGE_EXT:
            continue
        if ext != ".pdf":
            skipped.append((name, "bu import uchun mos format emas (faqat PDF va rasm)", ""))
            continue
        try:
            text, pages = read_pdf(path)
        except Exception as e:  # noqa: BLE001
            skipped.append((name, f"PDF ochilmadi ({type(e).__name__})", ""))
            continue
        info = parse_pdf(name, text)
        if info is None:
            skipped.append((name, "Holter ham, SMAD ham emas (boshqa turdagi hujjat)", text[:80].replace("\n", " ")))
            continue
        if len(text.strip()) < 40:
            skipped.append((name, "PDF da matn qatlami yo'q — server qabul qilmaydi", ""))
            continue
        if not info["lastname"] or not info["firstname"]:
            skipped.append((name, "faylda familiya yoki ism yo'q", info["fio"]))
            continue
        got = take(path, name)
        if not got:
            continue
        stem = re.sub(r"[.,\s]+", " ", os.path.splitext(name)[0]).strip()
        file_last = translit(stem.split()[0]) if stem.split() else ""
        if file_last and file_last != info["lastname"]:
            info["notes"].append(f"fayl nomida «{stem.split()[0]}», fayl ichida «{info['fio']}» — fayl ichidagisi olindi")
        info.update(original=name, sha256=got[0], bytes=got[1], check=False)
        records.append(info)

    # ── EKG rasmlari ──────────────────────────────────────────────────────
    listed = set()
    for row in read_ecg_csv(ecg_csv):
        name = (row.get("fayl") or "").strip()
        if not name:
            continue
        listed.add(name)
        for dup in (row.get("aynan_shu_surat_nusxalari") or "").split("|"):
            if dup.strip():
                listed.add(dup.strip())
                skipped.append((dup.strip(), f"shu suratning nusxasi: {name}", ""))
        status = (row.get("holat") or "").strip().lower()
        note = (row.get("izoh") or "").strip()
        seen_txt = " ".join(x for x in (row.get("familiya"), row.get("ism"), row.get("tugilgan_yil")) if x)
        path = os.path.join(a.src, name)
        if not os.path.isfile(path):
            skipped.append((name, "jadvalda bor, papkada yo'q", ""))
            continue
        if status == "otkazildi":
            skipped.append((name, note or "o'tkazib yuborildi", seen_txt))
            continue
        last, first = translit(row.get("familiya")), translit(row.get("ism"))
        raw = (row.get("familiya") or "") + (row.get("ism") or "")
        if status not in ("ok", "tekshiring") or "…" in raw or "?" in raw or not last or not first:
            # Yangi bemor YARATILMAYDI: fayl serverga boradi va u yerda MAVJUD bemorga
            # biriktiriladi (`import_ecg.py match` → biriktirish.csv → `run --assign`)
            why = note or "familiya yoki ism o'qilmadi"
            skipped.append((name, f"USHLAB TURILDI — {why}", seen_txt))
            got = take(path, name)
            if got:
                d = parse_date(row.get("ekg_sanasi"))
                held.append({
                    "original": name, "sha256": got[0], "bytes": got[1],
                    "seen": seen_txt, "reason": why,
                    "pattern": like_pattern(row.get("familiya")),
                    "initial": initial(translit(row.get("ism"))) or None,
                    "year": year_in(row.get("tugilgan_yil")),
                    "date": d.isoformat() if d else None,
                })
            continue
        got = take(path, name)
        if not got:
            continue
        year = year_in(row.get("tugilgan_yil"))
        date = parse_date(row.get("ekg_sanasi"))
        gender = {"e": "male", "erkak": "male", "a": "female", "ayol": "female"}.get(
            (row.get("jins") or "").strip().lower())
        records.append({
            "type": "ecg", "fio": seen_txt, "lastname": last, "firstname": first, "gender": gender,
            "age": None, "date": date, "year": year, "notes": [note] if note else [],
            "original": name, "sha256": got[0], "bytes": got[1], "check": status == "tekshiring",
        })
    for name in sorted(os.listdir(a.src)):
        if name.lower().endswith(IMAGE_EXT) and name not in listed:
            skipped.append((name, "USHLAB TURILDI — ekg_rasmlar.csv da yo'q (yangi surat)", ""))

    # ── Jins: familiya qo'shimchasi bilan solishtirish ────────────────────
    assumptions = []
    for r in records:
        by_name = surname_gender(r["lastname"])
        if r["firstname"] == "NINA":
            by_name = "female"
        if by_name and r["gender"] and by_name != r["gender"]:
            assumptions.append(f"{r['original']}: faylda jins «{'erkak' if r['gender'] == 'male' else 'ayol'}», "
                               f"familiya ({r['lastname']}) bo'yicha {'erkak' if by_name == 'male' else 'ayol'} deb olindi")
            r["gender"] = by_name
        elif by_name and not r["gender"]:
            r["gender"] = by_name

    # ── Bemorlarga guruhlash ──────────────────────────────────────────────
    for r in records:
        r["est"] = r["year"] or ((r["date"] or TODAY).year - r["age"] if r["age"] is not None else None)
    groups = []  # har biri: {"last", "ini", "recs"}

    def compatible(g, r):
        if g["last"] != r["lastname"] or g["ini"] != initial(r["firstname"]):
            return False
        years = {x["year"] for x in g["recs"] if x["year"]}
        if r["year"] and years:
            return r["year"] in years
        ests = [x["est"] for x in g["recs"] if x["est"]]
        if r["est"] and ests:
            return min(abs(r["est"] - e) for e in ests) <= 1
        return False

    late = []
    for r in sorted(records, key=lambda x: (x["est"] is None, x["original"])):
        if r["est"] is None:
            late.append(r)
            continue
        for g in groups:
            if compatible(g, r):
                g["recs"].append(r)
                break
        else:
            groups.append({"last": r["lastname"], "ini": initial(r["firstname"]), "recs": [r]})
    # Yili ham, yoshi ham yo'q yozuv: familiya + bosh harf bo'yicha YAGONA bemor bo'lsa — o'shanga
    for r in late:
        cands = [g for g in groups if g["last"] == r["lastname"] and g["ini"] == initial(r["firstname"])]
        if len(cands) == 1:
            cands[0]["recs"].append(r)
            if any(x["est"] for x in cands[0]["recs"]):
                assumptions.append(f"{r['original']}: yil/yosh yo'q — familiya va ism bosh harfi bo'yicha "
                                   f"{r['lastname']} {cands[0]['recs'][0]['firstname']} ga qo'shildi")
        else:
            groups.append({"last": r["lastname"], "ini": initial(r["firstname"]), "recs": [r]})

    by_name = collections.Counter((g["last"], g["ini"]) for g in groups)
    for (last, ini), n in by_name.items():
        if n > 1:
            who = "; ".join(
                ", ".join(f"{x['original']} (yosh {x['age']}, yil {x['year']})" for x in g["recs"])
                for g in groups if g["last"] == last and g["ini"] == ini)
            assumptions.append(f"{last} {ini}: {n} ta ALOHIDA bemor deb olindi (yosh/yil mos emas) — {who}")

    # ── Fayllarni ko'chirish va rejani yozish ─────────────────────────────
    files_dir = os.path.join(a.out, "files")
    if os.path.isdir(files_dir):
        shutil.rmtree(files_dir)
    os.makedirs(files_dir)
    counters = collections.Counter()
    plan = []
    for g in sorted(groups, key=lambda g: (g["last"], g["ini"], min(x["est"] or 0 for x in g["recs"]))):
        recs = sorted(g["recs"], key=lambda x: (x["date"] or datetime.date.min, x["original"]))
        years = collections.Counter(x["year"] for x in recs if x["year"])
        year = years.most_common(1)[0][0] if years else None
        sexes = collections.Counter(x["gender"] for x in recs if x["gender"])
        first = max((x["firstname"] for x in recs), key=len)
        est = next((x["est"] for x in recs if x["est"]), None)
        key = f"{g['last']}|{g['ini']}|{year or ('~' + str(est) if est else '')}"
        uploads = []
        for r in recs:
            counters[r["type"]] += 1
            ext = os.path.splitext(r["original"])[1].lower()
            rel = f"files/{r['type']}_{counters[r['type']]:03d}{ext}"
            shutil.copyfile(os.path.join(a.src, r["original"]), os.path.join(a.out, rel))
            age = r["age"]
            if age is None and year:
                age = (r["date"] or TODAY).year - year
            uploads.append({
                "type": r["type"], "file": rel, "original": r["original"],
                "date": r["date"].isoformat() if r["date"] else None,
                "age": age if age is not None and 0 <= age <= 120 else None,
                "sha256": r["sha256"], "bytes": r["bytes"],
                "seen": r["fio"], "check": r["check"], "notes": r["notes"],
                **({"history_no": r["history_no"]} if r.get("history_no") else {}),
            })
        plan.append({
            "key": key, "lastname": g["last"], "firstname": first, "surename": "",
            "birthdate": f"{year}-01-01" if year else None, "birth_year_est": None if year else est,
            "gender": sexes.most_common(1)[0][0] if sexes else None,
            "uploads": uploads,
        })

    # Ushlab turilgan EKG lar ham serverga boradi — u yerda mavjud bemorga biriktiriladi
    for i, h in enumerate(sorted(held, key=lambda x: x["original"]), 1):
        ext = os.path.splitext(h["original"])[1].lower()
        h["file"] = f"files/hold_{i:03d}{ext}"
        h["type"] = "ecg"
        shutil.copyfile(os.path.join(a.src, h["original"]), os.path.join(a.out, h["file"]))
    held.sort(key=lambda x: x["file"])

    # Server kirillni rad etadi (save-patient-data / search-by-name → 400) — faqat lotin
    bad = [f"{p['lastname']} {p['firstname']}" for p in plan
           if not LATIN_NAME.match(p["lastname"]) or not LATIN_NAME.match(p["firstname"])]
    if bad:
        sys.exit("Lotin harflariga o'girilmagan ism-familiya: " + "; ".join(bad))

    with open(os.path.join(a.out, "plan.json"), "w", encoding="utf-8") as fh:
        json.dump({"version": 2, "created": TODAY.isoformat(), "patients": plan, "held": held},
                  fh, ensure_ascii=False, indent=1)
    with open(os.path.join(a.out, "skipped.csv"), "w", encoding="utf-8-sig", newline="") as fh:
        w = csv.writer(fh, delimiter=";")
        w.writerow(["fayl", "sabab", "faylda ko'ringan"])
        w.writerows(sorted(skipped, key=lambda s: (not s[1].startswith("USHLAB"), s[0])))

    n_up = sum(len(p["uploads"]) for p in plan)
    by_type = collections.Counter(u["type"] for p in plan for u in p["uploads"])
    total_src = sum(1 for n in os.listdir(a.src) if os.path.isfile(os.path.join(a.src, n)))
    lines = [
        f"Papkadagi fayllar: {total_src}",
        f"Yuklanadigan tahlillar (AI so'rovlari): {n_up} — EKG {by_type['ecg']}, Holter {by_type['holter']}, SMAD {by_type['smad']}",
        f"Bemorlar: {len(plan)} (tug'ilgan yili ma'lum: {sum(1 for p in plan if p['birthdate'])}, "
        f"jinsi ma'lum: {sum(1 for p in plan if p['gender'])})",
        f"Hajm: {sum(u['bytes'] for p in plan for u in p['uploads']) / 1024 / 1024:.0f} MB",
        f"Ushlab turilgan EKG (bemor ma'lumoti ko'rinmaydi): {len(held)} — serverda MAVJUD bemorga "
        "biriktiriladi (`match` → biriktirish.csv → `run --assign`), yangi bemor yaratilmaydi",
        f"Boshqa rejaga kirmagan fayllar: {len(skipped) - len(held)} (nusxa/takror/boshqa hujjat) — skipped.csv",
        "",
        "TEKSHIRING (rejaga kiritilgan, lekin qo'lyozmadan o'qilgan yoki taxmin bilan biriktirilgan):",
    ]
    for p in plan:
        for u in p["uploads"]:
            if u["check"]:
                lines.append(f"  - {u['original']} → {p['lastname']} {p['firstname']} "
                             f"{(p['birthdate'] or '')[:4]} — {'; '.join(u['notes'])}")
    lines += ["", "FARAZLAR va E'TIBOR BERILADIGAN JOYLAR:"]
    lines += [f"  - {x}" for x in assumptions]
    for p in plan:
        for u in p["uploads"]:
            if not u["check"]:
                lines += [f"  - {u['original']}: {n}" for n in u["notes"] if n and "bosma" not in n]
    lines += ["", "BEMORLAR:"]
    for p in plan:
        ups = ", ".join(f"{u['type']} {u['date'] or 'sanasiz'}" for u in p["uploads"])
        born = (p["birthdate"] or "")[:4] or (f"~{p['birth_year_est']}" if p["birth_year_est"] else "yil yo'q")
        sex = {"male": "E", "female": "A"}.get(p["gender"], "?")
        lines.append(f"  {p['lastname']} {p['firstname']} · {born} · {sex} — {ups}")
    with open(os.path.join(a.out, "report.txt"), "w", encoding="utf-8") as fh:
        fh.write("\n".join(lines) + "\n")
    sys.stdout.write("\n".join(lines[:6]) + "\n")


if __name__ == "__main__":
    main()
