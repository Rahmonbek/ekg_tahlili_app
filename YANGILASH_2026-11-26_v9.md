# NMED — 2026-11-02 dan keyingi BARCHA o'zgarishlarni serverga chiqarish (v9, yig'ma)

Serverda oxirgi yuklangan paket — `deploy_2026-11-02_v2`, commit `9d4ff46`
(laboratoriya xavf signallari, lab audit tuzatishlari). Bu paket undan keyingi
**hamma narsani** bitta safarda o'rnatadi: `v3`…`v8` paketlari yuklangan
bo'lsa ham, bo'lmasa ham to'g'ri ishlaydi. Ularni alohida yuklash KERAK EMAS.

| Commit | Sana | Nima |
|---|---|---|
| `679de4f` … `8e42a4d` | 2026-11-02 | Laboratoriya statistikasi — yangi dizayn, halqa diagrammalar, «patologiyali/patologiyasiz», **PDF hisobot** |
| `fe73908` | 2026-11-03 | Lab AI xarajati ~40% arzon (kesh, `medium`, tasniflashsiz); `ai_usage` — har bir AI so'rovi narxi |
| `204a4bc`, `22858cb` | 2026-11-03 | Arxiv importi skriptlari (`tools/lab_import`) |
| `9d98519` | 2026-11-04 | **SuperAdmin kabineti** — butun platformani kuzatish va boshqarish |
| `9d3fdca` | 2026-11-26 | **Tariflar va to'lov** — oylik AI limit, kredit balansi, Click; landingda «Tariflar» |
| `3b2f084` | 2026-11-26 | **Online do'kon** `/shop` — NMED Adapter buyurtmasi, SuperAdminda «Do'kon buyurtmalari» |

**Bu paketni yuklashning o'zi klinikalar ishini HECH NARSA bilan
bloklamaydi**: to'lov majburiyligi o'chiq (`Billing:Enforced = false`).
Pullik rejim — alohida, tayyor bo'lganda (pastda, 7–8-qadamlar).

**Kutubxonalar o'zgarmagan**: Python `requirements.txt` va .NET paketlari
`9d4ff46` dagidek — `pip install` va yangi `.dll` KERAK EMAS.

**Baza — 4 ta yangi migratsiya** (API ishga tushganda o'zi qo'llaydi;
faqat YANGI jadvallar, mavjudlariga tegilmaydi):

| Migratsiya | Nima qiladi |
|---|---|
| `20261105000000_AiUsageAndLabAliases` | `ai_usage`, `lab_value_aliases` jadvallari |
| `20261106000000_SeedSuperAdmin` | SuperAdmin hisobi: `998900000000` / `1q2w3e` — **parolni darhol almashtiring (5-qadam)** |
| `20261126000000_Billing` | 7 ta jadval (tariflar, obunalar, balans, buyurtmalar, Click) + 5 ta tarif |
| `20261126100000_ShopOrders` | `shop_orders` — do'kon buyurtmalari |

**Downtime:** ~1–2 daqiqa (API qayta ishga tushishi).

---

## Fayllar — `D:\git\ekg_tahlili_app\deploy_2026-11-26_v9\`

| Papka | Ichida | Serverda qayerga |
|---|---|---|
| `frontend\` | `index.html`, `asset-manifest.json`, `static\` (`main.c277ac34.js`), rasmlar | `/projects/nmed/nmed.uz` |
| `api\` | `EkgAnalyzerApi.dll`, `.pdb`, `.deps.json`, `.runtimeconfig.json` | `/projects/nmed/api.nmed.uz` |
| `python\` | 16 ta `.py` + `tools\lab_import\` (6 fayl) | `/projects/nmed/analyse.nmed.uz` |

`python\` ichida `9d4ff46` dan keyin o'zgargan yoki qo'shilgan BARCHA fayllar:
`ai_config.py`, `ai_schema.py`, `ai_translate.py`, `ai_usage.py` (yangi),
`auth_middleware.py`, `combined_analyses_api.py`, `config.py`,
`document_classifier.py`, `holter_analyses_api.py`, `lab_aliases.py` (yangi),
`lab_analyses_api.py`, `lab_catalog.py`, `lab_split.py` (yangi), `main.py`,
`parasitology_api.py`, `smad_analyses_api.py`.

Boshqa hech narsaga TEGILMAYDI: `appsettings*.json`, `.env`, `venv`,
`uploads`, `wwwroot`, boshqa `.dll` va `.py` fayllar o'z joyida qoladi.

---

## Qadamlar

### 0. Zaxira — kod va baza
Kod:
```bash
cd /projects/nmed && tar czf ~/nmed-code-$(date +%F-%H%M).tar.gz --exclude=venv --exclude=uploads --exclude=wwwroot/uploads analyse.nmed.uz api.nmed.uz nmed.uz && ls -lh ~/nmed-code-*.tar.gz | tail -1
```
Baza (migratsiyalar faqat jadval qo'shadi, lekin zaxirasiz yangilamang):
```bash
runuser -u postgres -- pg_dump -Fc med_helper_data > ~/med_helper_data-$(date +%F-%H%M).dump && ls -lh ~/med_helper_data-*.dump | tail -1
```

### 1. Ishlayotgan tahlillar tugashini kutish
Python qayta ishga tushganda AI ishlayotgan tahlillar uzilib qoladi. Arxiv
importi ishlab turgan bo'lsa — to'xtating (bo'lmasa buyruq zararsiz):
```bash
pkill -f import_labs.py; sleep 2; pgrep -af import_labs.py || echo "import ishlamayapti"
```
Navbatni tekshiring (har 1–2 daqiqada qayta bering):
```bash
cd /projects/nmed/analyse.nmed.uz && venv/bin/python -c "from database import SessionLocal; from sqlalchemy import text; db=SessionLocal(); print('navbatda:', sum(db.execute(text(f'select count(*) from {t} where status in (0,1)')).scalar() for t in ['ecg_analyses','holter_analyses','smad_analyses','lab_analyses']))"
```
`navbatda: 0` bo'lgach davom eting.

### 2. Frontend va Python (WinSCP, Binary rejim)
- `frontend` papkasi **ichidagilarni** `/projects/nmed/nmed.uz` ga torting (ustidan yozish).
- `python` papkasi **ichidagilarni** `/projects/nmed/analyse.nmed.uz` ga torting
  (ustidan yozish; `tools/lab_import` ham o'z joyiga tushadi).

OpenAI kutubxonasi prompt keshini qo'llashini tekshiring:
```bash
cd /projects/nmed/analyse.nmed.uz && venv/bin/python -c "import openai, inspect, openai.resources.responses as r; print('openai', openai.__version__, 'cache_key:', 'prompt_cache_key' in inspect.signature(r.Responses.create).parameters)"
```
`cache_key: True` bo'lishi kerak. `False` bo'lsa ham ishlaydi (faqat
laboratoriyada kesh tejovi kamroq) — natijani menga yuboring.

### 3. API
```bash
systemctl stop api.nmed.uz
```
WinSCP da `api` ichidagi 4 faylni `/projects/nmed/api.nmed.uz` ga torting, keyin:
```bash
chown -R --reference=/projects/nmed/nmed.uz /projects/nmed/nmed.uz; chown -R --reference=/projects/nmed/api.nmed.uz /projects/nmed/api.nmed.uz; chown -R --reference=/projects/nmed/analyse.nmed.uz /projects/nmed/analyse.nmed.uz; systemctl start api.nmed.uz; sleep 20; systemctl restart analyse.nmed.uz
```

### 4. Tekshirish
```bash
systemctl status api.nmed.uz analyse.nmed.uz --no-pager | grep -E "●|Active"; sleep 20; curl -s http://127.0.0.1:1111/api/health; echo
```
Ikkalasi `active (running)`, health `"status":"healthy"`. API ishga
tushmasa: `journalctl -u api.nmed.uz -n 80 --no-pager` natijasini yuboring.

Migratsiyalar va yangi jadvallar:
```bash
cd /projects/nmed/analyse.nmed.uz && venv/bin/python -c "
from database import SessionLocal; from sqlalchemy import text; db=SessionLocal()
print(db.execute(text('select \"MigrationId\" from \"__EFMigrationsHistory\" order by 1 desc limit 4')).scalars().all())
print(db.execute(text(\"select to_regclass('ai_usage'), to_regclass('billing_plans'), to_regclass('shop_orders')\")).fetchone())
print(db.execute(text('select code, analysis_limit, price, overage_price from billing_plans order by sort_order')).fetchall())"
```
Kutiladi: eng yuqorida `20261126100000_ShopOrders`, uchala jadval nomi va
5 ta tarif (`overage_price` = 1500).

Ochiq endpointlar va yopilgan eski endpoint:
```bash
curl -s http://127.0.0.1:5000/api/shop/products | head -c 160; echo; curl -s http://127.0.0.1:5000/api/billing/plans | head -c 160; echo; curl -s -o /dev/null -w "Med/analyze (401 kutiladi): %{http_code}\n" -X POST http://127.0.0.1:5000/api/Med/analyze
```

### 5. Brauzerda sinov (`Ctrl+F5`)
1. `nmed.uz` — landingda «Tariflar» bo'limi va NMED Adapter e'loni, menyuda «Do'kon».
2. `nmed.uz/shop` — adapter (439 999 so'm, «Sotuvda»), EKG/Holter/SMAD «Tez kunda».
3. **SuperAdmin** bilan kiring: `998900000000`, parol `1q2w3e` →
   **profil sahifasida parolni DARHOL almashtiring** (bu parol hamma uchun ma'lum).
   Menyuda: Klinikalar, Xodimlar, Bemorlar, Tahlillar, AI xarajati, «Tariflar va
   to'lovlar», «Do'kon buyurtmalari».
4. Do'kon sahifasidan bitta sinov buyurtma yuboring → SuperAdmin «Do'kon
   buyurtmalari» da ko'rinishi kerak; keyin uni o'chiring (savat belgisi).
5. Klinika admini bilan kiring → «Statistika» (yangi dizayn, «PDF yuklab olish»)
   va «Tarif va to'lovlar» («Hozircha to'lov majburiy emas», «Click ulanmagan» — to'g'ri).
6. Bitta EKG va bitta laboratoriya tahlilini odatdagidek yuklang — avvalgidek ishlashi kerak.
   AI xarajati yozilganini SuperAdmin → «AI xarajati» da ko'rasiz.

Shu yerda to'xtasangiz bo'ladi: tizim avvalgidek ishlaydi, tariflar faqat ko'rinadi.

### 6. Arxiv importi (faqat 1-qadamda to'xtatilgan bo'lsa)
`YANGILASH_2026-11-03_v6.md` ning 6-qadamidagi buyruq o'zgarmagan.

---

## Pullik rejimga o'tish (keyinroq, tayyor bo'lganda)

To'liq tavsif — `YANGILASH_2026-11-26_v8.md`, 7a / 7b / 8-qadamlar. Qisqasi:

- **7a. Umumiy kalit (SHART)** — Python tashqaridan ochiq va xodim tokenini
  qabul qiladi; kalitsiz limitni chetlab o'tish mumkin. `openssl rand -hex 32`
  → **avval** .NET `"PythonApi": { …, "ProxyKey": "KALIT" }` + `systemctl restart api.nmed.uz`,
  **keyin** Python `.env` ga `PROXY_SHARED_KEY=KALIT` + `systemctl restart analyse.nmed.uz`.
  Teskari tartibda barcha tahlillar 403 beradi.
- **7b. Click** — kabinetda shu loyiha uchun ALOHIDA servis; manzillar
  `https://api.nmed.uz/api/payments/click/{getinfo|prepare|complete}`;
  .NET sozlamasida `"Click"` bo'limi, `VerifySignature: true` yoki `AllowedIps` — kamida bittasi.
- **8. Majburiy qilish** — oldin SuperAdminda bank orqali to'laganlarga tarif
  yoqing va pilot klinikalarni «Ozod» qiling; keyin `"Billing": { "Enforced": true }`.

## Orqaga qaytarish
- **Avval** Python `.env` da `PROXY_SHARED_KEY` qo'shilgan bo'lsa — olib
  tashlang (eski API kalitni yubormaydi, qolsa barcha tahlillar 403).
- 0-qadamdagi `~/nmed-code-*.tar.gz` dan uchala papkani tiklang, ikkala
  servisni qayta ishga tushiring. Yangi jadvallar eski kodga xalaqit
  bermaydi — bazani tiklash shart emas.
