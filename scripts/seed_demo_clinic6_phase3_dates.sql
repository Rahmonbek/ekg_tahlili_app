-- NMED video-demo seed, 3-bosqich: EKG/Lab/Holter/SMAD sanalarini tabiiy tartiblash.
--
-- Har bir bemorga 2026-08-01 .. 2026-11-30 oralig'idan bitta asosiy kun
-- beriladi. Shu bemorning barcha tahlil turlari aynan o'sha KALENDAR kunida,
-- biroq turli vaqtlar bilan saqlanadi. Bu script kompleks AI yozuvlariga
-- tegmaydi: ular keyin alohida ko'paytiriladi.

BEGIN;

CREATE TEMP TABLE nmed_demo_patient_days (
    patient_id integer PRIMARY KEY,
    analysis_day date NOT NULL
) ON COMMIT DROP;

INSERT INTO nmed_demo_patient_days (patient_id, analysis_day)
SELECT DISTINCT
    p.id,
    DATE '2026-08-01' + MOD((p.id * 37) + 17, 122)
FROM patients p
WHERE EXISTS (
    SELECT 1 FROM ecg_analyses a
    WHERE a.patient_id = p.id AND a.clinic_id = 6 AND a.deleted_at IS NULL
)
OR EXISTS (
    SELECT 1 FROM holter_analyses a
    WHERE a.patient_id = p.id AND a.clinic_id = 6 AND a.deleted_at IS NULL
)
OR EXISTS (
    SELECT 1 FROM smad_analyses a
    WHERE a.patient_id = p.id AND a.clinic_id = 6 AND a.deleted_at IS NULL
)
OR EXISTS (
    SELECT 1 FROM lab_analyses a
    WHERE a.patient_id = p.id AND a.clinic_id = 6 AND a.deleted_at IS NULL
);

-- EKG
UPDATE ecg_analyses a
SET
    analysis_date = ((pd.analysis_day::timestamp + TIME '08:00'
        + make_interval(mins => MOD((a.id * 29) + (a.patient_id * 7), 600)))
        AT TIME ZONE 'Asia/Tashkent'),
    created_at = ((pd.analysis_day::timestamp + TIME '08:00'
        + make_interval(mins => MOD((a.id * 29) + (a.patient_id * 7), 600))
        - make_interval(mins => 10 + MOD(a.id * 11, 180)))
        AT TIME ZONE 'Asia/Tashkent'),
    updated_at = ((pd.analysis_day::timestamp + TIME '08:00'
        + make_interval(mins => MOD((a.id * 29) + (a.patient_id * 7), 600))
        + make_interval(mins => 5 + MOD(a.id * 13, 90)))
        AT TIME ZONE 'Asia/Tashkent')
FROM nmed_demo_patient_days pd
WHERE a.patient_id = pd.patient_id
  AND a.clinic_id = 6
  AND a.deleted_at IS NULL;

-- Holter
UPDATE holter_analyses a
SET
    analysis_date = ((pd.analysis_day::timestamp + TIME '08:00'
        + make_interval(mins => MOD((a.id * 31) + (a.patient_id * 11) + 97, 600)))
        AT TIME ZONE 'Asia/Tashkent'),
    created_at = ((pd.analysis_day::timestamp + TIME '08:00'
        + make_interval(mins => MOD((a.id * 31) + (a.patient_id * 11) + 97, 600))
        - make_interval(mins => 10 + MOD(a.id * 17, 180)))
        AT TIME ZONE 'Asia/Tashkent'),
    updated_at = ((pd.analysis_day::timestamp + TIME '08:00'
        + make_interval(mins => MOD((a.id * 31) + (a.patient_id * 11) + 97, 600))
        + make_interval(mins => 5 + MOD(a.id * 19, 90)))
        AT TIME ZONE 'Asia/Tashkent')
FROM nmed_demo_patient_days pd
WHERE a.patient_id = pd.patient_id
  AND a.clinic_id = 6
  AND a.deleted_at IS NULL;

-- SMAD
UPDATE smad_analyses a
SET
    analysis_date = ((pd.analysis_day::timestamp + TIME '08:00'
        + make_interval(mins => MOD((a.id * 23) + (a.patient_id * 13) + 211, 600)))
        AT TIME ZONE 'Asia/Tashkent'),
    created_at = ((pd.analysis_day::timestamp + TIME '08:00'
        + make_interval(mins => MOD((a.id * 23) + (a.patient_id * 13) + 211, 600))
        - make_interval(mins => 10 + MOD(a.id * 7, 180)))
        AT TIME ZONE 'Asia/Tashkent'),
    updated_at = ((pd.analysis_day::timestamp + TIME '08:00'
        + make_interval(mins => MOD((a.id * 23) + (a.patient_id * 13) + 211, 600))
        + make_interval(mins => 5 + MOD(a.id * 5, 90)))
        AT TIME ZONE 'Asia/Tashkent')
FROM nmed_demo_patient_days pd
WHERE a.patient_id = pd.patient_id
  AND a.clinic_id = 6
  AND a.deleted_at IS NULL;

-- Laboratoriya
UPDATE lab_analyses a
SET
    analysis_date = ((pd.analysis_day::timestamp + TIME '08:00'
        + make_interval(mins => MOD((a.id * 17) + (a.patient_id * 19) + 389, 600)))
        AT TIME ZONE 'Asia/Tashkent'),
    created_at = ((pd.analysis_day::timestamp + TIME '08:00'
        + make_interval(mins => MOD((a.id * 17) + (a.patient_id * 19) + 389, 600))
        - make_interval(mins => 10 + MOD(a.id * 23, 180)))
        AT TIME ZONE 'Asia/Tashkent'),
    updated_at = ((pd.analysis_day::timestamp + TIME '08:00'
        + make_interval(mins => MOD((a.id * 17) + (a.patient_id * 19) + 389, 600))
        + make_interval(mins => 5 + MOD(a.id * 29, 90)))
        AT TIME ZONE 'Asia/Tashkent')
FROM nmed_demo_patient_days pd
WHERE a.patient_id = pd.patient_id
  AND a.clinic_id = 6
  AND a.deleted_at IS NULL;

-- Har tur bo'yicha sana oralig'i va yonma-yon bir bemor tekshiruvi.
WITH ordered AS (
    SELECT 'EKG'::text AS tur, id, patient_id, COALESCE(analysis_date, created_at) AS sort_at
    FROM ecg_analyses WHERE clinic_id = 6 AND deleted_at IS NULL
    UNION ALL
    SELECT 'Holter', id, patient_id, COALESCE(analysis_date, created_at)
    FROM holter_analyses WHERE clinic_id = 6 AND deleted_at IS NULL
    UNION ALL
    SELECT 'SMAD', id, patient_id, COALESCE(analysis_date, created_at)
    FROM smad_analyses WHERE clinic_id = 6 AND deleted_at IS NULL
    UNION ALL
    SELECT 'Lab', id, patient_id, COALESCE(analysis_date, created_at)
    FROM lab_analyses WHERE clinic_id = 6 AND deleted_at IS NULL
),
numbered AS (
    SELECT
        tur,
        sort_at,
        patient_id,
        LAG(patient_id) OVER (PARTITION BY tur ORDER BY sort_at DESC, id DESC) AS previous_patient_id
    FROM ordered
)
SELECT
    tur,
    COUNT(*) AS jami,
    MIN(sort_at) AS eng_eski_sana,
    MAX(sort_at) AS eng_yangi_sana,
    COUNT(*) FILTER (WHERE patient_id = previous_patient_id) AS yonma_yon_bir_xil_bemor
FROM numbered
GROUP BY tur
ORDER BY tur;

COMMIT;
