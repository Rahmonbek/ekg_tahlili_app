-- NMED video-demo seed, 1-bosqich: klinika 6 bemorlarini tayyorlash.
--
-- Bu script faqat demo maqsadida ishlatiladi. Ishga tushirishdan AVVAL
-- PostgreSQL backup oling. Passport qiymatiga ataylab tegilmaydi: mavjud
-- qiymat saqlanadi, yangi demo bemorlarda bo'sh satr bo'ladi.
--
-- Qayta ishga tushirish xavfsiz: 1,916 ta yangi bemor `NMED-DEMO-2026`
-- manzil belgisi orqali aniqlanadi va faqat yetishmayotgani yaratiladi.

BEGIN;

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM clinics WHERE id = 6) THEN
        RAISE EXCEPTION 'Klinika #6 topilmadi; script to''xtatildi.';
    END IF;

    IF NOT EXISTS (SELECT 1 FROM districts) THEN
        RAISE EXCEPTION 'districts jadvali bo''sh; bemorlarga tuman biriktirib bo''lmaydi.';
    END IF;
END $$;

-- Klinikadagi mavjud tahlillarda qatnashgan bemorlarning BO'SH demo
-- maydonlarini to'ldiradi. To'ldirilgan real qiymatlar hech qachon
-- almashtirilmaydi.
WITH clinic_patients AS (
    SELECT patient_id FROM ecg_analyses
    WHERE clinic_id = 6 AND deleted_at IS NULL
    UNION
    SELECT patient_id FROM holter_analyses
    WHERE clinic_id = 6 AND deleted_at IS NULL
    UNION
    SELECT patient_id FROM smad_analyses
    WHERE clinic_id = 6 AND deleted_at IS NULL
    UNION
    SELECT patient_id FROM lab_analyses
    WHERE clinic_id = 6 AND deleted_at IS NULL
),
prepared AS (
    SELECT
        p.id,
        CASE WHEN p.gender IS NULL THEN MOD(p.id, 2) = 0 ELSE p.gender END AS demo_gender,
        d.id AS demo_district_id
    FROM patients p
    JOIN clinic_patients cp ON cp.patient_id = p.id
    CROSS JOIN LATERAL (
        SELECT id
        FROM districts
        ORDER BY md5(p.id::text || ':nmed-demo-district')
        LIMIT 1
    ) d
)
UPDATE patients p
SET
    firstname = COALESCE(
        NULLIF(BTRIM(p.firstname), ''),
        CASE WHEN x.demo_gender
            THEN (ARRAY['Jasur','Akmal','Sardor','Bekzod','Diyor','Kamron','Temur','Abror'])[(p.id % 8) + 1]
            ELSE (ARRAY['Dilnoza','Madina','Malika','Sevara','Zarina','Mohira','Nilufar','Shahnoza'])[(p.id % 8) + 1]
        END
    ),
    lastname = COALESCE(
        NULLIF(BTRIM(p.lastname), ''),
        (ARRAY['Karimov','Rahimov','Yusupov','Ismoilov','Qodirov','Tursunov','Saidov','Nazarov'])[(p.id % 8) + 1]
    ),
    sure_name = COALESCE(
        NULLIF(BTRIM(p.sure_name), ''),
        CASE WHEN x.demo_gender
            THEN (ARRAY['Anvarovich','Jasurovich','Kamolovich','Bahodirovich','Azizovich','Otabekovich','Sardorovich','Rustamovich'])[(p.id % 8) + 1]
            ELSE (ARRAY['Anvarovna','Jasurovna','Kamolovna','Bahodirovna','Azizovna','Otabekovna','Sardorovna','Rustamovna'])[(p.id % 8) + 1]
        END
    ),
    gender = x.demo_gender,
    birthdate = COALESCE(
        p.birthdate,
        (DATE '2026-12-01' - ((18 + MOD(p.id * 7, 68)) * INTERVAL '1 year'))::date
    ),
    phone = COALESCE(
        NULLIF(BTRIM(p.phone), ''),
        '99895' || LPAD(MOD(p.id, 10000000)::text, 7, '0')
    ),
    address = COALESCE(
        NULLIF(BTRIM(p.address), ''),
        'Toshkent sh., Navbahor ko''chasi ' || ((p.id % 180) + 1)::text
    ),
    district_id = COALESCE(p.district_id, x.demo_district_id),
    updated_at = CURRENT_TIMESTAMP
FROM prepared x
WHERE p.id = x.id;

-- EKG maqsad soniga yetish uchun zarur bo'lgan 1,916 ta yangi demo bemor.
-- `passport` bo'sh qoladi: loyihada u AES bilan shifrlangan maydon va video
-- maqsadida uning sintetik qiymati kerak emas.
WITH existing_demo AS (
    SELECT COUNT(*)::int AS count
    FROM patients
    WHERE address LIKE '%[NMED-DEMO-2026]%'
),
needed AS (
    SELECT GREATEST(1916 - count, 0)::int AS count
    FROM existing_demo
),
district_pool AS (
    SELECT array_agg(id ORDER BY id) AS ids
    FROM districts
)
INSERT INTO patients (
    passport,
    birthdate,
    firstname,
    lastname,
    sure_name,
    gender,
    phone,
    address,
    district_id,
    created_at,
    updated_at
)
SELECT
    '',
    (DATE '2026-12-01' - ((18 + MOD(n * 11, 68)) * INTERVAL '1 year'))::date,
    CASE WHEN MOD(n, 2) = 0
        THEN (ARRAY['Jasur','Akmal','Sardor','Bekzod','Diyor','Kamron','Temur','Abror'])[(n % 8) + 1]
        ELSE (ARRAY['Dilnoza','Madina','Malika','Sevara','Zarina','Mohira','Nilufar','Shahnoza'])[(n % 8) + 1]
    END,
    (ARRAY['Karimov','Rahimov','Yusupov','Ismoilov','Qodirov','Tursunov','Saidov','Nazarov'])[(n % 8) + 1],
    CASE WHEN MOD(n, 2) = 0
        THEN (ARRAY['Anvarovich','Jasurovich','Kamolovich','Bahodirovich','Azizovich','Otabekovich','Sardorovich','Rustamovich'])[(n % 8) + 1]
        ELSE (ARRAY['Anvarovna','Jasurovna','Kamolovna','Bahodirovna','Azizovna','Otabekovna','Sardorovna','Rustamovna'])[(n % 8) + 1]
    END,
    MOD(n, 2) = 0,
    '99899' || LPAD((9800000 + n)::text, 7, '0'),
    'Toshkent sh., Navbahor ko''chasi ' || ((n % 180) + 1)::text || ' [NMED-DEMO-2026]',
    dp.ids[((n - 1) % cardinality(dp.ids)) + 1],
    CURRENT_TIMESTAMP,
    CURRENT_TIMESTAMP
FROM needed need
CROSS JOIN generate_series(1, need.count) AS n
CROSS JOIN district_pool dp;

-- Script tugagach tekshiruv uchun xavfsiz aggregate natija.
SELECT
    COUNT(*) FILTER (WHERE address LIKE '%[NMED-DEMO-2026]%') AS demo_bemorlar,
    COUNT(*) FILTER (WHERE passport IS NULL OR BTRIM(passport) = '') AS passportsiz_bemorlar,
    COUNT(*) FILTER (WHERE firstname IS NULL OR BTRIM(firstname) = '') AS ismsiz_bemorlar,
    COUNT(*) FILTER (WHERE birthdate IS NULL) AS tugilgan_sanasiz_bemorlar,
    COUNT(*) FILTER (WHERE gender IS NULL) AS jinsisiz_bemorlar,
    COUNT(*) FILTER (WHERE phone IS NULL OR BTRIM(phone) = '') AS telefonsiz_bemorlar,
    COUNT(*) FILTER (WHERE district_id IS NULL) AS tumansiz_bemorlar
FROM patients;

COMMIT;
