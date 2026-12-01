-- NMED video-demo seed, 1c-bosqich: `X`, `N`, `A.` kabi bosh harfli
-- bemor ismlarini to'liq sun'iy ism bilan almashtirish.
-- Familiya, passport va boshqa to'liq maydonlar o'zgartirilmaydi.

BEGIN;

WITH clinic_patients AS (
    SELECT patient_id FROM ecg_analyses WHERE clinic_id = 6 AND deleted_at IS NULL
    UNION
    SELECT patient_id FROM holter_analyses WHERE clinic_id = 6 AND deleted_at IS NULL
    UNION
    SELECT patient_id FROM smad_analyses WHERE clinic_id = 6 AND deleted_at IS NULL
    UNION
    SELECT patient_id FROM lab_analyses WHERE clinic_id = 6 AND deleted_at IS NULL
    UNION
    SELECT id FROM patients WHERE address LIKE '%[NMED-DEMO-2026]%'
),
targets AS (
    SELECT p.id, COALESCE(p.gender, MOD(p.id, 2) = 0) AS demo_gender
    FROM patients p
    JOIN clinic_patients cp ON cp.patient_id = p.id
    -- Harflardan boshqa belgilarni olib tashlaganda 0 yoki 1 belgi qolsa:
    -- bo'sh, `X`, `A.` va shunga o'xshash qisqa nomlar.
    WHERE LENGTH(regexp_replace(COALESCE(p.firstname, ''), '[^[:alpha:]]', '', 'g')) <= 1
)
UPDATE patients p
SET
    firstname = CASE WHEN t.demo_gender
        THEN (ARRAY['Jasur','Akmal','Sardor','Bekzod','Diyor','Kamron','Temur','Abror','Javohir','Ulugbek','Sherzod','Bobur'])[(p.id % 12) + 1]
        ELSE (ARRAY['Dilnoza','Madina','Malika','Sevara','Zarina','Mohira','Nilufar','Shahnoza','Munisa','Feruza','Lola','Diyora'])[(p.id % 12) + 1]
    END,
    updated_at = CURRENT_TIMESTAMP
FROM targets t
WHERE p.id = t.id;

-- Tekshiruv: klinika/demo cohortida bosh harfli ism qolmasligi kerak.
WITH clinic_patients AS (
    SELECT patient_id FROM ecg_analyses WHERE clinic_id = 6 AND deleted_at IS NULL
    UNION
    SELECT patient_id FROM holter_analyses WHERE clinic_id = 6 AND deleted_at IS NULL
    UNION
    SELECT patient_id FROM smad_analyses WHERE clinic_id = 6 AND deleted_at IS NULL
    UNION
    SELECT patient_id FROM lab_analyses WHERE clinic_id = 6 AND deleted_at IS NULL
    UNION
    SELECT id FROM patients WHERE address LIKE '%[NMED-DEMO-2026]%'
)
SELECT
    COUNT(*) AS jami_bemorlar,
    COUNT(*) FILTER (
        WHERE LENGTH(regexp_replace(COALESCE(p.firstname, ''), '[^[:alpha:]]', '', 'g')) <= 1
    ) AS bosh_harfli_yoki_bosh_ism,
    COUNT(*) FILTER (WHERE LENGTH(BTRIM(COALESCE(p.firstname, ''))) >= 3) AS toliq_ismli
FROM patients p
JOIN clinic_patients cp ON cp.patient_id = p.id;

COMMIT;
