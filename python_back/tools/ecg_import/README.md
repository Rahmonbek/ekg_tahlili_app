# EKG, Holter va SMAD fayllarini serverga yuklash + vipiska (`Downloads\ecg`)

Hammasi oddiy yuklash bilan AYNAN bir xil yo'ldan o'tadi (API → fayl
tekshiruvi → hujjat turi tasnifi → AI). Skript faqat bemorni topadi/yaratadi
va fayllarni navbat bilan yuboradi. Bemor ma'lumoti FAYLNING O'ZIDAN olingan
va LOTIN harflariga o'girilgan (server kirillni qabul qilmaydi).

**Tartib (muhim):**

1. Yuklash — klinika 6, BITTA xodim: shifokor (tanlangan shifokor) (`doctors.id 13`)
   tokeni bilan. Yuklashda davolovchi shifokor BIRIKTIRILMAYDI.
2. `check` / `retry` — hamma tahlil tayyor bo'lguncha.
3. Xodimlarni taqsimlash — alohida skript
   `tools/clinic_staff/redistribute_staff.py` (8-qadam): har bemorga
   davolovchi shifokor(lar), «yuklagan xodim» esa hamshiralarga.
4. Vipiska — taqsimlashdan KEYIN: har bemorniki o'sha bemorning asosiy
   davolovchi shifokori nomidan (har xil shifokorlar).

## Nima tayyorlandi (lokal, AI siz)

| | |
|---|---|
| Papkadagi fayllar | 151 (57 PDF, 93 rasm, 1 docx) |
| Bemori aniq tahlillar | **98** — EKG 43, Holter 32, SMAD 23 → 79 bemor |
| Bemor ma'lumoti ko'rinmaydigan EKG | **32** — MAVJUD bemorga biriktiriladi (6-qadam), yangi bemor yaratilmaydi |
| Yuklanmaydi | 21 — nusxa/takror 19, laboratoriya PDF 1, docx 1 (`skipped.csv`) |
| `files/` | 130 fayl, ≈ 92 MB |

**Qoidalar**

* Ism-familiya lotincha KATTA harflarda (laboratoriya importidagi `translit`).
* Holter — «ФИО пациента / Пол / Возраст / Начало»; SMAD — sarlavha ostidagi
  F.I.O., «Мужчина/Женщина», «Возраст», test sanasi; EKG — lentaga qo'lda
  yozilgan familiya + yil va bosma sana (`ekg_rasmlar.csv`).
* Tug'ilgan yil faqat faylda ANIQ yozilgan bo'lsa → `YYYY-01-01`; aks holda
  tug'ilgan sana bo'sh, yosh AI ga alohida yuboriladi.
* Jins fayldan; familiya (-ova/-eva) unga zid bo'lsa — familiya bo'yicha
  (apparatda «Мужской» standart qolib ketgan 5 ta fayl, `report.txt` da).
* Apparat soati sozlanmagan fayllarda (2000-yil, 2017-yil) sana yuborilmaydi.
* Bemori aniq fayl: bazada familiya + ism bosh harfi + tug'ilgan yili mos
  YAGONA bemor bo'lsa o'shanga, bo'lmasa yangi bemor. Yili noma'lum bemor
  mavjudlariga ULANMAYDI (boshqa odamga qo'shilib ketmasin).
* Bemori ko'rinmaydigan fayl: faqat siz ko'rsatgan MAVJUD bemorga.

Tekshirib olish kerak bo'lgan joylar (qo'lyozmadan o'qilgan 13 ta EKG,
farazlar, to'liq bemorlar ro'yxati) — `report.txt`.

## Papka — `D:\git\ekg_tahlili_app\import_ecg_2026-12-01\`

| | |
|---|---|
| `files/` | 130 fayl, nomlari ASCII (`ecg_001.jpg`, `holter_001.pdf`, `hold_001.jpg`…); asl nom rejada va platformada saqlanadi |
| `plan.json` | bemor → tahlillar, va `held` — bemori ko'rinmaydigan EKG lar |
| `ekg_rasmlar.csv` | har bir EKG surati: o'qilgan familiya, ism, yil, sana, holat (Excel da ochiladi) |
| `skipped.csv`, `report.txt` | rejaga kirmaganlar va hisobot |
| `tools/import_ecg.py` | `run` / `check` / `retry` / `doctors` / `match` / `vipiska-template` / `vipiska-create` |
| `tools/make_import_token.py` | yuklash uchun vaqtinchalik token (parol kerak emas) |
| `tools/build_plan.py` | rejani qayta yig'ish (lokal) |

---

## Qadamlar (SSH, root)

Har blok boshida yo'llar qayta beriladi — yangi SSH oynasida ham ishlaydi.

### 1. Joy va sozlamalar — 2026-12-01 da tekshirilgan
Bo'sh joy 20 GB (yetarli). `AutoCombined:Enabled = false` — avtomatik kompleks
AI xulosa yaratilmaydi. `Billing:Enforced = false` — klinikada faol tarif
bo'lmasa ham yuklash bloklanmaydi. PyJWT o'rnatilgan, `Jwt:Key` appsettings da.

### 2. Fayllarni yuklash (WinSCP, Binary)
`import_ecg_2026-12-01` papkasini `/root/import_ecg` nomi bilan yuklang
(`files/`, `plan.json`, `tools/` — ≈ 92 MB). So'ng:
```bash
mkdir -p /projects/nmed/analyse.nmed.uz/tools/ecg_import
cp /root/import_ecg/tools/*.py /projects/nmed/analyse.nmed.uz/tools/ecg_import/
cd /root/import_ecg
PY=/projects/nmed/analyse.nmed.uz/venv/bin/python; T=/projects/nmed/analyse.nmed.uz/tools/ecg_import/import_ecg.py
$PY $T run --dry-run --plan plan.json
```
`--dry-run` hech narsa yubormaydi: 130 fayl joyidami, yuklashda buzilmaganmi
(sha256) va 79 bemorning F.I.O. si lotin harflaridami — shuni tekshiradi.
Oxirida «yuklashga tayyor» chiqishi kerak.

### 3. Yuklash tokeni (parol kerak emas)
```bash
cd /projects/nmed/analyse.nmed.uz
venv/bin/python tools/ecg_import/make_import_token.py --who 998XXXXXXXXX --days 2 > /root/import_ecg/token.txt
```
Ekranda «FAMILIYA ISM · rol 4 · klinika 6 · 2 kun» chiqishi kerak.
Token faqat serverda turadi; import tugagach o'chiriladi (10-qadam).

### 4. Sinov — 5 ta tahlil
```bash
cd /root/import_ecg
PY=/projects/nmed/analyse.nmed.uz/venv/bin/python; T=/projects/nmed/analyse.nmed.uz/tools/ecg_import/import_ecg.py
$PY $T run --plan plan.json --token-file token.txt --main-doctor 13 --limit 5
```
3–5 daqiqadan keyin (shu oynada):
```bash
$PY $T check --plan plan.json --token-file token.txt
```
Saytda tekshiring: bemorlar, tahlil sanasi, AI xulosasi to'g'rimi.

`--main-doctor 13` — faqat Holter/SMAD dagi «hisobot muallifi» (keyin
taqsimlash skripti uni bemorning asosiy shifokoriga almashtiradi). Davolovchi
shifokor yuklashda biriktirilmaydi.

### 5. Bemori aniq 98 ta tahlil (fon rejimida, ≈ 20–40 daqiqa)
```bash
cd /root/import_ecg
PY=/projects/nmed/analyse.nmed.uz/venv/bin/python; T=/projects/nmed/analyse.nmed.uz/tools/ecg_import/import_ecg.py
nohup $PY $T run --plan plan.json --token-file token.txt --main-doctor 13 --rate 6 > import.log 2>&1 &
tail -f import.log
```
`Ctrl+C` faqat ko'rishni to'xtatadi, import davom etadi. To'xtab qolsa — xuddi
shu buyruqni qayta bering: `state.json` dan davom etadi, hech narsa takror
yuklanmaydi.

AI so'rovlari chegarasi (daqiqasiga 10) BUTUN sayt uchun umumiy: `--rate 6`
da klinika xodimlari ham yuklay oladi. Serverda AI kutayotgan tahlillar 8
tadan oshsa skript o'zi kutib turadi.

### 6. Bemori ko'rinmaydigan 32 ta EKG → MAVJUD bemorlarga

Bu fayllar uchun yangi bemor yaratilmaydi. Avval nomzodlar ro'yxati
(faqat o'qiydi, hech narsa yubormaydi):
```bash
cd /root/import_ecg
PY=/projects/nmed/analyse.nmed.uz/venv/bin/python; T=/projects/nmed/analyse.nmed.uz/tools/ecg_import/import_ecg.py
$PY $T match --plan plan.json --clinic 6
```
Ikki fayl paydo bo'ladi:

* `biriktirish.csv` — har bir EKG uchun qator: lentada ko'ringani, sana,
  `bemor_id`, nomzodlar. Familiya qismi + ism bosh harfi + tug'ilgan yil
  bo'yicha klinikada YAGONA mos bemor topilsa `bemor_id` oldindan qo'yiladi
  («TEKSHIRING» belgisi bilan); bir nechta bo'lsa — nomzodlar sanab o'tiladi;
  lentada umuman ism bo'lmasa — bo'sh.
* `klinika_bemorlari.csv` — klinikada tahlili bor barcha bemorlar (id, F.I.O.,
  tug'ilgan sana, jins, tahlillar soni) — bo'sh qatorlarga `bemor_id` ni
  shundan topasiz.

`biriktirish.csv` ni WinSCP bilan olib, Excel da `bemor_id` ustunini
to'ldiring (yoki tuzating), CSV qilib saqlab, qaytarib yuklang. `bemor_id`
bo'sh qatorlar YUBORILMAYDI. So'ng:
```bash
cd /root/import_ecg
PY=/projects/nmed/analyse.nmed.uz/venv/bin/python; T=/projects/nmed/analyse.nmed.uz/tools/ecg_import/import_ecg.py
$PY $T run --plan plan.json --token-file token.txt --main-doctor 13 --assign biriktirish.csv
```
Bazada yo'q `bemor_id` yozilgan bo'lsa skript hech narsa yubormay to'xtaydi.

> `match --spread` — bo'sh qolgan EKG larni klinikaning EKG si yo'q
> bemorlariga IXTIYORIY bittadan taqsimlaydi. Bu lentadagi odam emas —
> faqat shuni ataylab xohlasangiz ishlating.

### 7. Hamma tahlil tayyor bo'lguncha
```bash
cd /root/import_ecg
PY=/projects/nmed/analyse.nmed.uz/venv/bin/python; T=/projects/nmed/analyse.nmed.uz/tools/ecg_import/import_ecg.py
$PY $T check --plan plan.json --token-file token.txt
$PY $T retry --plan plan.json --token-file token.txt
```
`retry` AI xatosi (−1) bo'lganlarni qayta yuboradi; bir necha daqiqadan keyin
yana `check`. Vipiskaga faqat TAYYOR tahlil kiradi.

### 8. Xodimlarni taqsimlash — `tools/clinic_staff/redistribute_staff.py`
Alohida skript (bu paketga kirmaydi; serverda
`/projects/nmed/analyse.nmed.uz/tools/clinic_staff/`). Klinika 6 da
tanlangan shifokor (13) nomidan yuklangan barcha tahlillar uchun: har bemorga
asosiy davolovchi shifokor (bemorda avvaldan bo'lsa — o'sha), ayrim tahlillarga
qo'shimcha 1–2 shifokor, Holter/SMAD hisobot muallifi → asosiy shifokor,
«yuklagan xodim» → hamshiralar. Avval REJANI ko'ring (hech narsa o'zgarmaydi):
```bash
cd /projects/nmed/analyse.nmed.uz && venv/bin/python tools/clinic_staff/redistribute_staff.py --clinic 6
```
Ma'qul bo'lsa:
```bash
cd /projects/nmed/analyse.nmed.uz && venv/bin/python tools/clinic_staff/redistribute_staff.py --clinic 6 --apply
```
`--apply` qaytarish faylini `~/redistribute_clinic6_*.json` ga saqlaydi
(`--undo FAYL`); `--report` — hozirgi holat.

* Bu qadam 5- va 6-qadamdagi yuklashlar TUGAGANDAN keyin bajariladi. Keyin
  yana tahlil yuklasangiz, shu buyruqni qayta bering — faqat yangi
  yuklanganlari (hali 13 nomida turganlari) taqsimlanadi.
* Laboratoriya uchun bu skript importdan OLDIN ham bir marta ishga
  tushirilgan bo'lishi mumkin — zarari yo'q, ikkinchi safar faqat yangi
  EKG/Holter/SMAD topiladi.
* `state.json` ga tegmaydi. Audit jurnali va `billing_usage` da asl yuklovchi qoladi.

### 9. Vipiska — har bemorniki O'Z davolovchi shifokori nomidan

8-qadamdan KEYIN. Jadval shabloni (har bemorga bitta qator):
```bash
cd /root/import_ecg
PY=/projects/nmed/analyse.nmed.uz/venv/bin/python; T=/projects/nmed/analyse.nmed.uz/tools/ecg_import/import_ecg.py
$PY $T vipiska-template --state state.json --vipiska vipiska.csv --clinic 6
```
`vipiska.csv` ustunlari:

| ustun | |
|---|---|
| `ib_raqami` | **majburiy** — kasallik tarixi (ИБ) raqami. 8 ta Holter faylida bor, o'shalar oldindan qo'yiladi; qolganini siz yozasiz yoki shablonni `--ib-prefix NM-` bilan yarating (NM-001, NM-002…) |
| `yotqizilgan`, `chiqarilgan` | **majburiy** — fayllarda YO'Q. Taklif sifatida bemorning eng birinchi va eng oxirgi tahlil sanasi qo'yiladi; haqiqiysiga almashtiring. Tahlilida sana yo'q bemorlarda bo'sh — kiriting |
| `vipiska_sanasi` | bugungi kun (o'zgartirish mumkin) |
| `asosiy_tashxis`, `yoldosh_tashxis`, `asoratlar` | ixtiyoriy — bo'sh qolsa vipiska tashxissiz yaratiladi, shifokor saytda to'ldiradi |
| `shifokor_id`, `shifokor` | vipiska muallifi — bemorning asosiy davolovchi shifokori (uning tahlillariga eng ko'p biriktirilgan shifokor, bazadan). Boshqa shifokor kerak bo'lsa `shifokor_id` ni o'zgartiring; bo'sh qoldirsangiz yaratish paytida bazadan olinadi |

Sana `2025-10-02` yoki `02.10.2025` ko'rinishida bo'lishi mumkin (Excel o'zi
o'zgartirsa ham o'qiladi). To'ldirilgan faylni qaytarib yuklab:
```bash
cd /root/import_ecg
PY=/projects/nmed/analyse.nmed.uz/venv/bin/python; T=/projects/nmed/analyse.nmed.uz/tools/ecg_import/import_ecg.py
$PY $T vipiska-create --state state.json --vipiska vipiska.csv --clinic 6 --pdf vipiska_pdf
```
* **Token fayli berilmaydi.** Skript har bir shifokor uchun 2 soatlik tokenni
  serverning o'zida `Jwt:Key` bilan (`/projects/nmed/api.nmed.uz/appsettings*.json`)
  yaratadi — faqat xotirada: faylga yozilmaydi, ekranga chiqmaydi.
* Har vipiskaga shu importda yuklangan tayyor tahlillar va yotish davriga
  to'g'ri kelgan boshqa tayyor tahlillar (masalan laboratoriya) kiradi.
  Faqat importdagilar kerak bo'lsa — `--only-imported`.
* `--pdf vipiska_pdf` — PDF lar shu papkaga tushadi (WinSCP bilan olasiz).
* Majburiy ustuni bo'sh yoki shifokori yo'q qatorlar o'tkazib yuboriladi;
  to'ldirib, o'sha buyruqni qayta bersangiz faqat qolganlari yaratiladi
  (takror yaratilmaydi).
* Yaratilgan vipiskani o'sha shifokor saytda ochib tahrirlaydi (shikoyatlar,
  anamnez, davolash, tavsiyalar) — bemor kartasi → «Vipiskalar».

### 10. Tozalash
`token.txt` va `files/` ni o'chiring (`state.json`, `import.log`, CSV larni saqlang):
```bash
rm -rf /root/import_ecg/token.txt /root/import_ecg/files
```

---

## Javoblar nimani anglatadi

| Xabar | Ma'nosi | Nima qilish |
|---|---|---|
| `tayyor` | AI xulosasi tayyor (status 2) | — |
| `kutmoqda` | AI hali ishlayapti (0/1) | bir necha daqiqadan keyin `check` |
| `AI xatosi` | status −1 | `retry` |
| `fayl turi mos emas` | AI tasniflagich suratni EKG (yoki PDF ni Holter/SMAD) deb tanimadi (status 3) | saytda tahlilni ochib, faylni almashtiring yoki «AI orqali tekshirish» |
| `takror` | shu fayl shu bemorga oxirgi 30 kunda yuklangan (409) | hech narsa — avvalgisi turibdi |
| `yuklash xatosi: 400 …` | server faylni qabul qilmadi (sababi yozilgan) | tuzatib, `run --retry-errors` |
| `401` | token muddati tugagan | 3-qadamni takrorlang |
| `402` | tarif limiti/balans tugagan | tarifni yoqing, so'ng o'sha `run` |
| `403` (yuklashda) | token egasida shifokor/hamshira profili yo'q | boshqa xodim uchun token |
| vipiska: «davolovchi shifokor biriktirilmagan» | bemor tahlillariga shifokor biriktirilmagan | avval 8-qadam |
| vipiska: `403 Bu bemor sizga yo'naltirilmagan` | `shifokor_id` dagi shifokor bu bemor tahlillariga biriktirilmagan | `shifokor_id` ni bo'shating yoki to'g'rilang |

## Qo'lyozmadan o'qilgan familiyani tuzatish

`report.txt` → «TEKSHIRING» dagi 13 ta EKG da familiya xato bo'lsa, YUKLASHDAN
OLDIN: `ekg_rasmlar.csv` da tuzating va rejani qayta yig'ing (lokal, PowerShell):
```powershell
D:\git\ekg_tahlili_app\python_back\venv\Scripts\python.exe -X utf8 D:\git\ekg_tahlili_app\import_ecg_2026-12-01\tools\build_plan.py --src C:\Users\lolil\Downloads\ecg --out D:\git\ekg_tahlili_app\import_ecg_2026-12-01
```
Shu yo'l bilan ushlab turilgan EKG ga to'liq familiya + ism yozib, `holat` ni
`ok` qilsangiz, u «bemori aniq» ro'yxatga o'tadi (bazada topilmasa yangi
bemor yaratiladi — mavjud bemorga biriktirish uchun esa 6-qadamdan foydalaning).
`state.json` fayl MAZMUNI bo'yicha yuritiladi — avval yuklangani qayta yuborilmaydi.

## Eslatma: suratlar sifati

EKG suratlarining ko'pi Telegram orqali siqilgan (960×1280), uzun lenta
kadrning kichik qismini egallaydi va yonida boshqa bemorlarning kartalari
ko'rinadi. Server ularni qabul qiladi, lekin AI mayda tishlarni aniq
o'lchay olmasligi mumkin. Asl (siqilmagan) suratlar bo'lsa, o'shalarni
yuklash aniqroq natija beradi.
