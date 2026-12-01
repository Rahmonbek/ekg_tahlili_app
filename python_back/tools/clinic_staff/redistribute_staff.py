"""Arxiv tahlillarini klinika xodimlariga qayta taqsimlash (bir martalik).

Arxiv bitta xodim tokeni bilan yuklanadi (`--from-doctor`, standart 13).
Shu xodim yuklagan va o'chirilmagan tahlillar uchun:

  1. Davolovchi shifokor. Har bir bemorga bitta ASOSIY shifokor tanlanadi:
     bemorga avvaldan biriktirilgan yoki xulosa yozgan shifokor bo'lsa —
     o'sha, aks holda tasodifiy. Shifokori yo'q har bir tahliliga asosiy
     shifokor biriktiriladi, taxminan `--multi` ulushiga yana 1–2 shifokor.
     Tahlilga xulosa yozgan shifokor albatta biriktiriladi (xulosani
     tahrirlash huquqi shunga bog'liq). Shifokori bor tahlilga tegilmaydi.
  2. Holter/SMAD hisobot muallifi (`main_doctor_id`) import xodimi bo'lsa —
     bemorning asosiy shifokori.
  3. Yuklagan xodim (`created_doctor_id`) — hamshiralar orasida tasodifiy;
     bir bemorning bir kundagi tahlillari bitta hamshiraga, har bir hamshira
     kamida bittadan oladi.

Vipiska shifokori — bemorning asosiy shifokori (shu tahlillar unga
biriktirilgan, shuning uchun u vipiska chiqara oladi).

Rejimlar:
    (standart)   faqat reja — bazaga hech narsa yozilmaydi
    --apply      bitta tranzaksiyada yozadi, orqaga qaytarish faylini saqlaydi
    --undo FAYL  --apply ni bekor qiladi
    --report     klinikaning hozirgi taqsimoti (faqat o'qish)

Ishga tushirish (serverda):
    cd /projects/nmed/analyse.nmed.uz
    venv/bin/python tools/clinic_staff/redistribute_staff.py --clinic 6
"""
import argparse
import collections
import datetime
import json
import os
import random
import sys

sys.path.insert(0, os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..")))
from sqlalchemy import text  # noqa: E402

from database import SessionLocal  # noqa: E402

TZ = "Asia/Tashkent"

# tur → (jadval, shifokorlar jadvali, undagi tashqi kalit, main_doctor_id bormi)
TYPES = {
    "lab": ("lab_analyses", "lab_analyse_doctors", "lab_analyse_id", False),
    "ecg": ("ecg_analyses", "ecg_analyse_doctors", "ecg_analyse_id", False),
    "holter": ("holter_analyses", "holter_analyse_doctors", "holter_analyse_id", True),
    "smad": ("smad_analyses", "smad_analyse_doctors", "smad_analyse_id", True),
}
ROLE_NAMES = {2: "admin", 3: "direktor", 4: "shifokor", 5: "hamshira"}


def log(msg=""):
    print(msg, flush=True)


def load_staff(db, clinic, role):
    rows = db.execute(text(
        "SELECT d.id, concat_ws(' ', d.lastname, d.firstname) AS name "
        "  FROM users u JOIN doctors d ON d.user_id = u.id "
        " WHERE u.clinic_id = :cid AND u.role_id = :role AND u.status "
        " ORDER BY d.id"), {"cid": clinic, "role": role}).all()
    return [(r[0], r[1]) for r in rows]


def load_targets(db, clinic, from_doctor, types):
    """Import xodimi yuklagan tahlillar: tur → [(id, patient_id, kun, main_doctor_id)]."""
    out = {}
    for t in types:
        table, _, _, has_main = TYPES[t]
        main = "a.main_doctor_id" if has_main else "NULL"
        out[t] = [tuple(r) for r in db.execute(text(f"""
            SELECT a.id, a.patient_id,
                   (COALESCE(a.analysis_date, a.created_at) AT TIME ZONE '{TZ}')::date AS day,
                   {main} AS main_doctor_id
              FROM {table} a
             WHERE a.clinic_id = :cid AND a.deleted_at IS NULL AND a.created_doctor_id = :from
             ORDER BY a.id"""), {"cid": clinic, "from": from_doctor}).all()]
    return out


def existing_links(db, clinic):
    """Klinikadagi barcha biriktirishlar: (tur, tahlil id) → {doctor_id} va bemor → Counter."""
    by_analysis = collections.defaultdict(set)
    by_patient = collections.defaultdict(collections.Counter)
    for t, (table, link, col, _) in TYPES.items():
        for aid, pid, did in db.execute(text(f"""
                SELECT a.id, a.patient_id, l.doctor_id
                  FROM {link} l JOIN {table} a ON a.id = l.{col}
                 WHERE a.clinic_id = :cid AND a.deleted_at IS NULL"""), {"cid": clinic}).all():
            by_analysis[(t, aid)].add(did)
            by_patient[pid][did] += 1
    return by_analysis, by_patient


def diagnosis_doctors(db, clinic):
    """Tahlilga xulosa yozgan shifokorlar: (tur, tahlil id) → {doctor_id}."""
    out = collections.defaultdict(set)
    for t, aid, did in db.execute(text(
            "SELECT analysis_type, analysis_id, doctor_id FROM analysis_diagnoses "
            " WHERE analysis_type IN ('lab', 'ecg', 'holter', 'smad')")).all():
        out[(t, aid)].add(did)
    return out


def build_plan(db, a):
    doctors = load_staff(db, a.clinic, 4)
    nurses = load_staff(db, a.clinic, a.uploader_role)
    if not doctors:
        sys.exit(f"Klinika {a.clinic} da faol shifokor yo'q")
    if not nurses:
        sys.exit(f"Klinika {a.clinic} da rol {a.uploader_role} dagi faol xodim yo'q")
    doctor_ids = [d for d, _ in doctors]
    nurse_ids = [n for n, _ in nurses]

    rng = random.Random(a.seed)
    # Har xodimga o'z "ish hajmi" — taqsimot teng emas, tabiiy ko'rinsin
    doctor_w = [rng.uniform(0.4, 1.6) for _ in doctor_ids]
    nurse_w = [rng.uniform(0.4, 1.6) for _ in nurse_ids]

    targets = load_targets(db, a.clinic, a.from_doctor, a.types)
    links, patient_docs = existing_links(db, a.clinic)
    diag = diagnosis_doctors(db, a.clinic)
    valid = set(doctor_ids)

    # ── 1. Bemorning asosiy shifokori ────────────────────────────────
    by_patient = collections.defaultdict(list)
    for t, rows in targets.items():
        for aid, pid, _, _ in rows:
            by_patient[pid].append((t, aid))
    primary = {}
    for pid in sorted(by_patient):
        known = collections.Counter({d: c for d, c in patient_docs.get(pid, {}).items() if d in valid})
        for key in by_patient[pid]:
            for d in diag.get(key, ()):
                if d in valid:
                    known[d] += 1
        primary[pid] = known.most_common(1)[0][0] if known else rng.choices(doctor_ids, doctor_w)[0]

    # ── 2. Biriktirishlar va hisobot muallifi ───────────────────────
    inserts = {t: [] for t in a.types}   # tur → [(tahlil id, doctor_id)]
    mains = {t: [] for t in a.types}     # tur → [(tahlil id, doctor_id)]
    skipped_linked = 0
    for t in a.types:
        for aid, pid, _, main in targets[t]:
            if TYPES[t][3] and main == a.from_doctor and main != primary[pid]:
                mains[t].append((aid, primary[pid]))
            if links.get((t, aid)):
                skipped_linked += 1
                continue
            chosen = [primary[pid]]
            if rng.random() < a.multi:
                others = [d for d in doctor_ids if d != primary[pid]]
                chosen += rng.sample(others, min(len(others), 1 if rng.random() < 0.7 else 2))
            for d in sorted(diag.get((t, aid), ())):
                if d in valid and d not in chosen:
                    chosen.append(d)
            inserts[t] += [(aid, d) for d in chosen]

    # ── 3. Yuklagan xodim: bir bemorning bir kuni — bitta hamshira ───
    groups = sorted({(pid, day) for rows in targets.values() for _, pid, day, _ in rows},
                    key=lambda g: (g[0], g[1] or datetime.date.min))
    group_nurse = {}
    if len(groups) >= len(nurse_ids):
        for g, n in zip(rng.sample(groups, len(nurse_ids)), nurse_ids):
            group_nurse[g] = n   # har bir hamshira kamida bittadan
    for g in groups:
        if g not in group_nurse:
            group_nurse[g] = rng.choices(nurse_ids, nurse_w)[0]
    uploads = {t: [(aid, group_nurse[(pid, day)]) for aid, pid, day, _ in targets[t]] for t in a.types}

    return {
        "doctors": doctors, "nurses": nurses, "targets": targets, "primary": primary,
        "inserts": inserts, "mains": mains, "uploads": uploads, "skipped_linked": skipped_linked,
        "few_groups": len(groups) < len(nurse_ids),
    }


def print_plan(p, a):
    names = dict(p["doctors"] + p["nurses"])
    total = sum(len(v) for v in p["targets"].values())
    log(f"Klinika {a.clinic}: import xodimi (doctors.id {a.from_doctor}) yuklagan tahlillar — {total}")
    for t in a.types:
        log(f"  {t:7} {len(p['targets'][t])}")
    if not total:
        log("Taqsimlanadigan tahlil yo'q.")
        return
    log(f"Bemorlar: {len(p['primary'])}")

    per_analysis = collections.Counter()
    for t, rows in p["inserts"].items():
        for aid, _ in rows:
            per_analysis[(t, aid)] += 1
    multi = sum(1 for c in per_analysis.values() if c > 1)
    log(f"\nShifokor biriktiriladigan tahlillar: {len(per_analysis)} "
        f"(shundan 2+ shifokorli: {multi}, {100 * multi / max(1, len(per_analysis)):.0f}%); "
        f"shifokori bor, tegilmaydi: {p['skipped_linked']}")
    log(f"Holter/SMAD hisobot muallifi o'zgaradi: {sum(len(v) for v in p['mains'].values())}")

    by_doc = collections.Counter(p["primary"].values())
    links_doc = collections.Counter(d for rows in p["inserts"].values() for _, d in rows)
    log("\nShifokorlar (asosiy shifokori bo'lgan bemorlar = vipiska chiqaradi | biriktirilgan tahlillar):")
    for d, n in p["doctors"]:
        log(f"  {d:4} {n[:34]:34} {by_doc[d]:6} | {links_doc[d]:6}")

    by_nurse = collections.Counter(n for rows in p["uploads"].values() for _, n in rows)
    log("\nYuklagan xodim (tahlillar soni):")
    for d, n in p["nurses"]:
        log(f"  {d:4} {n[:34]:34} {by_nurse[d]:6}")
    if p["few_groups"]:
        log("DIQQAT: tahlillar hamshiralar sonidan kam — hammasi ham tahlil olmaydi")


def apply_plan(db, p, a):
    stamp = datetime.datetime.now().strftime("%Y%m%d-%H%M%S")
    backup = {"clinic": a.clinic, "from_doctor": a.from_doctor, "created": stamp,
              "uploads": {}, "mains": {}, "inserted": {}}
    for t in a.types:
        table, link, col, _ = TYPES[t]
        ups = p["uploads"][t]
        if ups:
            db.execute(text(f"""
                UPDATE {table} AS a SET created_doctor_id = x.n
                  FROM unnest(CAST(:ids AS int[]), CAST(:ns AS int[])) AS x(id, n)
                 WHERE a.id = x.id AND a.created_doctor_id = :from"""),
                {"ids": [i for i, _ in ups], "ns": [n for _, n in ups], "from": a.from_doctor})
            backup["uploads"][t] = ups
        mains = p["mains"][t]
        if mains:
            db.execute(text(f"""
                UPDATE {table} AS a SET main_doctor_id = x.d
                  FROM unnest(CAST(:ids AS int[]), CAST(:ds AS int[])) AS x(id, d)
                 WHERE a.id = x.id AND a.main_doctor_id = :from"""),
                {"ids": [i for i, _ in mains], "ds": [d for _, d in mains], "from": a.from_doctor})
            backup["mains"][t] = mains
        ins = p["inserts"][t]
        if ins:
            new_ids = db.execute(text(f"""
                INSERT INTO {link} ({col}, doctor_id, is_viewed, created_at, updated_at)
                SELECT x.a, x.d, :viewed, now(), now()
                  FROM unnest(CAST(:aids AS int[]), CAST(:dids AS int[])) AS x(a, d)
                RETURNING id"""),
                {"aids": [i for i, _ in ins], "dids": [d for _, d in ins], "viewed": not a.unviewed}).scalars().all()
            backup["inserted"][t] = new_ids

    path = os.path.join(a.backup_dir, f"redistribute_clinic{a.clinic}_{stamp}.json")
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(backup, fh)
    db.commit()
    log(f"\nYOZILDI. Orqaga qaytarish fayli: {path}")
    log(f"Bekor qilish: --undo {path}")


def undo(db, path):
    with open(path, encoding="utf-8") as fh:
        b = json.load(fh)
    frm = b["from_doctor"]
    for t, rows in b["uploads"].items():
        db.execute(text(f"""
            UPDATE {TYPES[t][0]} AS a SET created_doctor_id = :from
              FROM unnest(CAST(:ids AS int[]), CAST(:ns AS int[])) AS x(id, n)
             WHERE a.id = x.id AND a.created_doctor_id = x.n"""),
            {"ids": [r[0] for r in rows], "ns": [r[1] for r in rows], "from": frm})
    for t, rows in b["mains"].items():
        db.execute(text(f"""
            UPDATE {TYPES[t][0]} AS a SET main_doctor_id = :from
              FROM unnest(CAST(:ids AS int[]), CAST(:ds AS int[])) AS x(id, d)
             WHERE a.id = x.id AND a.main_doctor_id = x.d"""),
            {"ids": [r[0] for r in rows], "ds": [r[1] for r in rows], "from": frm})
    deleted = 0
    for t, ids in b["inserted"].items():
        deleted += db.execute(text(f"DELETE FROM {TYPES[t][1]} WHERE id = ANY(CAST(:ids AS int[]))"),
                              {"ids": ids}).rowcount
    db.commit()
    log(f"Bekor qilindi: {sum(len(v) for v in b['uploads'].values())} ta yuklovchi, "
        f"{sum(len(v) for v in b['mains'].values())} ta hisobot muallifi, {deleted} ta biriktirish.")


def report(db, clinic):
    staff = db.execute(text(
        "SELECT d.id, u.role_id, concat_ws(' ', d.lastname, d.firstname) "
        "  FROM users u JOIN doctors d ON d.user_id = u.id WHERE u.clinic_id = :cid "
        " ORDER BY u.role_id, d.lastname"), {"cid": clinic}).all()
    up = collections.Counter()
    linked = collections.Counter()
    patients = collections.defaultdict(set)
    no_doc = multi = total = 0
    for t, (table, link, col, _) in TYPES.items():
        for did, n in db.execute(text(
                f"SELECT created_doctor_id, count(*) FROM {table} "
                f" WHERE clinic_id = :cid AND deleted_at IS NULL GROUP BY 1"), {"cid": clinic}).all():
            up[did] += n
        for did, pid in db.execute(text(f"""
                SELECT l.doctor_id, a.patient_id FROM {link} l JOIN {table} a ON a.id = l.{col}
                 WHERE a.clinic_id = :cid AND a.deleted_at IS NULL"""), {"cid": clinic}).all():
            linked[did] += 1
            patients[did].add(pid)
        r = db.execute(text(f"""
            SELECT count(*),
                   count(*) FILTER (WHERE c = 0),
                   count(*) FILTER (WHERE c > 1)
              FROM (SELECT a.id, (SELECT count(*) FROM {link} l WHERE l.{col} = a.id) AS c
                      FROM {table} a WHERE a.clinic_id = :cid AND a.deleted_at IS NULL) s"""),
            {"cid": clinic}).one()
        total, no_doc, multi = total + r[0], no_doc + r[1], multi + r[2]
    log(f"Klinika {clinic} — hozirgi holat. Tahlillar: {total}; shifokorsiz: {no_doc}; 2+ shifokorli: {multi}")
    log("doctors.id | rol | xodim | yuklagan | biriktirilgan tahlil | bemorlar")
    for did, role, name in staff:
        log(f"{did} | {ROLE_NAMES.get(role, role)} | {name} | {up[did]} | {linked[did]} | {len(patients[did])}")


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--clinic", type=int, default=6)
    ap.add_argument("--from-doctor", type=int, default=13, help="import qilgan xodimning doctors.id si")
    ap.add_argument("--types", default="lab,ecg,holter,smad")
    ap.add_argument("--multi", type=float, default=0.2, help="qo'shimcha shifokorli tahlillar ulushi")
    ap.add_argument("--seed", type=int, default=2026, help="bir xil holatda bir xil reja chiqadi")
    ap.add_argument("--uploader-role", type=int, default=5, help="yuklovchilar roli (5 — hamshira)")
    ap.add_argument("--unviewed", action="store_true", help="shifokorlarga «yangi» deb ko'rsatilsin")
    ap.add_argument("--backup-dir", default=os.path.expanduser("~"))
    ap.add_argument("--apply", action="store_true")
    ap.add_argument("--undo", metavar="FAYL")
    ap.add_argument("--report", action="store_true")
    a = ap.parse_args()
    a.types = [t.strip() for t in a.types.split(",") if t.strip()]
    bad = [t for t in a.types if t not in TYPES]
    if bad:
        sys.exit(f"Noma'lum tur: {bad}")

    with SessionLocal() as db:
        if a.undo:
            undo(db, a.undo)
            return
        if a.report:
            report(db, a.clinic)
            return
        plan = build_plan(db, a)
        print_plan(plan, a)
        if not any(plan["targets"].values()):
            # Yozadigan narsa yo'q — bo'sh qaytarish fayli va «YOZILDI» chalg'itardi
            db.rollback()
            log("\nBazaga hech narsa yozilmadi.")
            log("")
            report(db, a.clinic)
            return
        if a.apply:
            apply_plan(db, plan, a)
            log("")
            report(db, a.clinic)
        else:
            db.rollback()
            log("\nBu faqat REJA — bazaga hech narsa yozilmadi. Yozish uchun: --apply")


if __name__ == "__main__":
    main()
