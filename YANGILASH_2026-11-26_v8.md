# NMED — tariflar va to'lov (v8)

Bu paket `9d3fdca` gacha bo'lgan barcha o'zgarishlarni o'rnatadi. `v6` dan
keyingi SuperAdmin kabineti (`9d98519`) ham shu yerda — u hali yuklanmagan
bo'lsa alohida yuklash shart emas.

**Nima yangi:**
- **Tariflar**: Starter 1 000 / Standard 3 000 / Pro 7 000 / Business 15 000 /
  Unlimited — oylik AI tahlillar limiti. Limit tugasa har bir tahlil uchun
  kredit balansidan 1 500 so'm.
- Klinika admini/direktori: yangi **«Tarif va to'lovlar»** sahifasi.
- SuperAdmin: **«Tariflar va to'lovlar»** — tarifni qo'lda yoqish (bank
  o'tkazmasi), balansni tuzatish, klinikani to'lovdan ozod qilish, narxlar.
- Landing sahifada **«Tariflar»** bo'limi.
- Click orqali to'lov (alohida sozlanadi — 7-qadam).
- Xavfsizlik: `api/Med/analyze` tokensiz ochiq edi — yopildi.

**Bu paketni yuklashning o'zi klinikalar uchun HECH NARSANI bloklamaydi**:
to'lov majburiyligi o'chiq (`Billing:Enforced = false`). Limit faqat
8-qadamda, siz yoqqaningizda ishlay boshlaydi.

**Baza:** yangi migratsiya `20261126000000_Billing` (7 ta yangi jadval,
mavjudlariga tegmaydi). `v6` dan keyin API yangilanmagan bo'lsa
`20261106000000_SeedSuperAdmin` ham shu safar qo'llanadi — u SuperAdmin
hisobini yaratadi: telefon `998900000000`, parol `1q2w3e`. **Kirib, parolni
darhol almashtiring** (5-qadam). Migratsiyalar API ishga tushganda o'zi qo'llanadi.

---

## Fayllar — `D:\git\ekg_tahlili_app\deploy_2026-11-26_v8\`

| Papka | Ichida | Serverda qayerga |
|---|---|---|
| `frontend\` | `index.html`, `asset-manifest.json`, `static\`, rasmlar | `/projects/nmed/nmed.uz` |
| `api\` | `EkgAnalyzerApi.dll`, `.pdb`, `.deps.json`, `.runtimeconfig.json` | `/projects/nmed/api.nmed.uz` |
| `python\` | `auth_middleware.py`, `config.py` | `/projects/nmed/analyse.nmed.uz` |

Boshqa hech narsaga TEGILMAYDI: `appsettings*.json`, `.env`, `venv`,
`uploads`, `wwwroot`, boshqa `.dll` va `.py` fayllar o'z joyida qoladi.

---

## Qadamlar

### 0. Zaxira
```bash
cd /projects/nmed && tar czf ~/nmed-code-$(date +%F-%H%M).tar.gz --exclude=venv --exclude=uploads --exclude=wwwroot/uploads analyse.nmed.uz api.nmed.uz nmed.uz && ls -lh ~/nmed-code-*.tar.gz | tail -1
```

### 1. Importni to'xtatish va navbat bo'shashini kutish
Python qayta ishga tushganda AI ishlayotgan tahlillar uzilib qoladi:
```bash
pkill -f import_labs.py; sleep 2; pgrep -af import_labs.py || echo "import to'xtadi"
```
```bash
cd /projects/nmed/analyse.nmed.uz && venv/bin/python -c "from database import SessionLocal; from sqlalchemy import text; print('navbatda:', SessionLocal().execute(text('select count(*) from lab_analyses where status in (0,1)')).scalar())"
```
`navbatda: 0` bo'lgach davom eting.

### 2. Frontend va Python (WinSCP, Binary)
- `frontend` papkasi **ichidagilarni** `/projects/nmed/nmed.uz` ga torting (ustidan yozish).
- `python` ichidagi 2 faylni `/projects/nmed/analyse.nmed.uz` ga torting.

### 3. API
```bash
systemctl stop api.nmed.uz
```
WinSCP da `api` ichidagi 4 faylni `/projects/nmed/api.nmed.uz` ga torting, keyin:
```bash
chown -R --reference=/projects/nmed/nmed.uz /projects/nmed/nmed.uz; chown -R --reference=/projects/nmed/api.nmed.uz /projects/nmed/api.nmed.uz; chown -R --reference=/projects/nmed/analyse.nmed.uz /projects/nmed/analyse.nmed.uz; systemctl start api.nmed.uz; sleep 15; systemctl restart analyse.nmed.uz
```

### 4. Tekshirish
```bash
systemctl status api.nmed.uz analyse.nmed.uz --no-pager | grep -E "●|Active"; sleep 20; curl -s http://127.0.0.1:1111/api/health; echo
```
Ikkalasi `active (running)`, health `"status":"healthy"`.

Migratsiya va tariflar:
```bash
cd /projects/nmed/analyse.nmed.uz && venv/bin/python -c "from database import SessionLocal; from sqlalchemy import text; db=SessionLocal(); print(db.execute(text('select max(\"MigrationId\") from \"__EFMigrationsHistory\"')).scalar()); print(db.execute(text('select code, analysis_limit, price, overage_price from billing_plans order by sort_order')).fetchall())"
```
Kutiladi: `20261126000000_Billing` va 5 ta tarif (`overage_price` = 1500).

```bash
curl -s http://127.0.0.1:5000/api/billing/plans | head -c 200; echo; curl -s -o /dev/null -w "Med/analyze (401 kutiladi): %{http_code}\n" -X POST http://127.0.0.1:5000/api/Med/analyze
```

### 5. Brauzerda sinov (`Ctrl+F5`)
1. `nmed.uz` — landing sahifada «Tariflar» bo'limi ko'rinadi.
2. SuperAdmin bilan kiring (`998900000000`; parol hali almashtirilmagan
   bo'lsa `1q2w3e` — **profil sahifasida darhol almashtiring**).
   Menyu → «Tariflar va to'lovlar»: klinikalar ro'yxati va «Tariflar» yorlig'i.
3. Klinika admini bilan kiring → «Tarif va to'lovlar». «Hozircha to'lov
   majburiy emas» va «Click ulanmagan» yozuvlari chiqadi — bu to'g'ri.
4. Bitta tahlilni odatdagidek yuklang — avvalgidek ishlashi kerak.

Shu yerda to'xtasangiz bo'ladi: tizim avvalgidek ishlaydi, tariflar faqat ko'rinadi.

### 6. Importni davom ettirish (agar to'xtatilgan bo'lsa)
`v6` yo'riqnomasining 6-qadamidagi buyruq o'zgarmagan.

---

## Pullik rejimga o'tish (alohida, tayyor bo'lganda)

Sozlamalar ikki joyda:
- .NET: `/projects/nmed/api.nmed.uz/appsettings.Production.json` (bo'lmasa
  `appsettings.json`) — qaysi biri ishlatilayotganini ko'ring:
  ```bash
  ls -la /projects/nmed/api.nmed.uz/appsettings*.json; grep -n -A3 '"PythonApi"' /projects/nmed/api.nmed.uz/appsettings*.json
  ```
- Python: `/projects/nmed/analyse.nmed.uz/.env`

Har tahrirdan keyin JSON buzilmaganini tekshiring (buzilgan bo'lsa API
ishga tushmaydi):
```bash
python3 -c "import json,sys; json.load(open(sys.argv[1])); print('JSON yaroqli')" /projects/nmed/api.nmed.uz/appsettings.Production.json
```

### 7a. Umumiy kalit — Python ni chetlab o'tishni yopish (SHART)
Python xizmati tashqaridan ochiq (`analyse.nmed.uz`) va xodim tokenini
qabul qiladi. Bu kalitsiz tokeni bor xodim limitni chetlab unga bevosita
tahlil yubora oladi.

Kalit yarating:
```bash
openssl rand -hex 32
```
**Tartib muhim — avval .NET, keyin Python** (teskarisida tahlillar 403 beradi):

1. .NET sozlamasidagi mavjud `"PythonApi"` bo'limiga `ProxyKey` qatorini
   qo'shing (`BaseUrl` qanday bo'lsa shunday qoladi; undan keyin vergul):
   ```json
   "PythonApi": {
     "BaseUrl": "http://127.0.0.1:1111",
     "ProxyKey": "SHU_YERGA_KALIT"
   }
   ```
   ```bash
   systemctl restart api.nmed.uz
   ```
2. Python `.env` ga AYNAN SHU qiymatni qo'shing:
   ```
   PROXY_SHARED_KEY=SHU_YERGA_KALIT
   ```
   ```bash
   systemctl restart analyse.nmed.uz
   ```
3. Tekshirish — tashqaridan bevosita murojaat endi rad etiladi:
   ```bash
   curl -s -o /dev/null -w "bevosita Python (403 kutiladi): %{http_code}\n" -X POST https://analyse.nmed.uz/holter/retry -H "Authorization: Bearer x"
   ```
   Keyin brauzerda bitta tahlil yuklang — ishlashi kerak.

### 7b. Click
1. Click merchant kabinetida BU loyiha uchun **alohida servis** oching
   («Advanced Shop» — `nmed_consultation` dagi bilan bir xil sxema).
   Konsultatsiya servisini qayta ishlatib bo'lmaydi: Click har servisni o'z
   manziliga chaqiradi. Manzillar:
   - Getinfo: `https://api.nmed.uz/api/payments/click/getinfo`
   - Prepare: `https://api.nmed.uz/api/payments/click/prepare`
   - Complete: `https://api.nmed.uz/api/payments/click/complete`

   Hisob maydoni — **buyurtma raqami** (maydon nomi `order_id`; boshqacha
   nomlansa `AccountParam` ga o'sha nomni yozing).
2. .NET sozlamasiga yangi bo'lim (eng tashqi `{ }` ichiga, oldingi
   bo'limdan keyin vergul bilan):
   ```json
   "Click": {
     "ServiceId": "…",
     "MerchantId": "…",
     "MerchantUserId": "…",
     "SecretKey": "…",
     "AccountParam": "order_id",
     "ReturnUrl": "https://nmed.uz/billing",
     "VerifySignature": true,
     "AllowedIps": []
   }
   ```
   **Himoya — kamida bittasi SHART**, aks holda to'lovlar qabul qilinmaydi
   va to'lov tugmasi o'chiq turadi:
   - `VerifySignature: true` — Click `sign_string` yuborsa;
   - yubormasa (konsultatsiya loyihasida shunday kelishilgan) —
     `VerifySignature: false` va `AllowedIps` ga Click serverlari
     manzillari: `"AllowedIps": ["x.x.x.x", "y.y.y.0/24"]` (konsultatsiya
     serveridagi `Click:AllowedIps` bilan bir xil).
   ```bash
   systemctl restart api.nmed.uz; sleep 15; journalctl -u api.nmed.uz --since "1 min ago" --no-pager | grep -i click
   ```
   Logda `himoyasiz` degan ogohlantirish chiqmasligi kerak.
3. Sinov: klinika admini → «Tarif va to'lovlar» → balansni 10 000 so'mga
   to'ldiring (haqiqiy karta). To'lovdan keyin sahifaga qaytadi va balans
   bir necha soniyada yangilanadi. Kelmasa:
   ```bash
   journalctl -u api.nmed.uz --since "10 min ago" --no-pager | grep -i "click"
   ```
   `rad etildi: kod=-1` — imzo yoki IP mos emas; `kod=-5` — hisob maydoni
   nomi (`AccountParam`) kabinetdagidan farq qiladi; `kod=-2` — summa.

### 8. To'lovni majburiy qilish
Yoqishdan OLDIN SuperAdmin → «Tariflar va to'lovlar» da:
- bank orqali to'lagan klinikalarga tarifni qo'lda yoqing;
- pilot/hamkor klinikalarni va arxiv importi ketayotgan klinikani «Ozod» qiling.

Qolgan klinikalarga yoqilgan zahoti avtomatik **sinov davri** ochiladi:
14 kun / 50 ta tahlil (o'zgartirish yoki o'chirish — `TrialDays` /
`TrialAnalyses`, 0 = sinovsiz).

.NET sozlamasiga:
```json
"Billing": {
  "Enforced": true,
  "TrialDays": 14,
  "TrialAnalyses": 50
}
```
```bash
systemctl restart api.nmed.uz
```
Shundan keyin tarifsiz yoki limiti va krediti tugagan klinika yangi AI
tahlil yubora olmaydi (sababi oynada chiqadi); eski natijalar ochiq qoladi.
Qaytarish: `"Enforced": false` → `systemctl restart api.nmed.uz`.

---

## Sozlamalar ro'yxati

| Sozlama (.NET) | Standart | Ma'nosi |
|---|---|---|
| `Billing:Enforced` | `false` | `true` — limit majburiy |
| `Billing:TrialDays` / `TrialAnalyses` | `14` / `50` | Sinov davri; 0 — yo'q |
| `Billing:MinTopUp` / `MaxTopUp` | `10000` / `50000000` | Balans to'ldirish chegaralari (so'm) |
| `PythonApi:ProxyKey` | — | Python `PROXY_SHARED_KEY` bilan bir xil |
| `Click:ServiceId`, `MerchantId`, `MerchantUserId`, `SecretKey` | — | Click kabinetidan |
| `Click:AccountParam` | `order_id` | `params` dagi buyurtma raqami maydoni |
| `Click:VerifySignature` | `false` | Imzoni tekshirish |
| `Click:AllowedIps` | `[]` | Click serverlari IP/CIDR |
| `Click:ReturnUrl` | — | To'lovdan keyin qaytish sahifasi |
| `Click:AllowUnsecured` | `false` | Faqat ulanishni sinashda vaqtincha `true` |

Tarif narxi, limiti va limitdan keyingi narx sozlamada EMAS — SuperAdmin →
«Tariflar va to'lovlar» → «Tariflar» da o'zgartiriladi.

## Orqaga qaytarish
- Limitni o'chirish: `"Enforced": false` → `systemctl restart api.nmed.uz`.
- To'liq: **avval** Python `.env` dan `PROXY_SHARED_KEY` qatorini olib
  tashlang (eski API bu kalitni yubormaydi — qolib ketsa barcha tahlillar
  403 beradi), keyin 0-qadamdagi `~/nmed-code-*.tar.gz` dan uchala papkani
  tiklab ikkala servisni qayta ishga tushiring. Yangi jadvallar eski kodga
  xalaqit bermaydi.
