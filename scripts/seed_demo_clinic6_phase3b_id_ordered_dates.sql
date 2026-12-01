-- NMED video-demo seed, 3b-bosqich: ID DESC ro'yxatlarga mos sanalar.
--
-- EKG, Holter va SMAD API ro'yxatlari `Id DESC` bo'yicha saralanadi.
-- Shu sabab ularning eng katta ID si eng yangi, kichik ID si eng eski
-- ko'rinadigan bo'lishi shart. Lab bu scriptga kirmaydi: u analysis_date
-- bo'yicha saralanadi va 3-bosqichdagi tabiiy bemor sanasi saqlanadi.

BEGIN;

-- EKG: 2026-08-01 .. 2026-11-30 oralig'ida ID kamayishi bilan sana ham kamayadi.
WITH ranked AS (
    SELECT
        id,
        ROW_NUMBER() OVER (ORDER BY id DESC) AS row_num,
        COUNT(*) OVER () AS total_rows
    FROM ecg_analyses
    WHERE clinic_id = 6 AND deleted_at IS NULL
),
scheduled AS (
    SELECT
        id,
        TIMESTAMPTZ '2026-11-30 19:30:00+05'
          - ((row_num - 1) * (INTERVAL '122 days' / GREATEST(total_rows, 1)::double precision)) AS analysis_at
    FROM ranked
)
UPDATE ecg_analyses a
SET
    analysis_date = s.analysis_at,
    created_at = s.analysis_at - make_interval(mins => 10 + MOD(a.id * 7, 180)),
    updated_at = s.analysis_at + make_interval(mins => 5 + MOD(a.id * 11, 90))
FROM scheduled s
WHERE a.id = s.id;

-- Holter
WITH ranked AS (
    SELECT
        id,
        ROW_NUMBER() OVER (ORDER BY id DESC) AS row_num,
        COUNT(*) OVER () AS total_rows
    FROM holter_analyses
    WHERE clinic_id = 6 AND deleted_at IS NULL
),
scheduled AS (
    SELECT
        id,
        TIMESTAMPTZ '2026-11-30 19:10:00+05'
          - ((row_num - 1) * (INTERVAL '122 days' / GREATEST(total_rows, 1)::double precision)) AS analysis_at
    FROM ranked
)
UPDATE holter_analyses a
SET
    analysis_date = s.analysis_at,
    created_at = s.analysis_at - make_interval(mins => 10 + MOD(a.id * 13, 180)),
    updated_at = s.analysis_at + make_interval(mins => 5 + MOD(a.id * 17, 90))
FROM scheduled s
WHERE a.id = s.id;

-- SMAD
WITH ranked AS (
    SELECT
        id,
        ROW_NUMBER() OVER (ORDER BY id DESC) AS row_num,
        COUNT(*) OVER () AS total_rows
    FROM smad_analyses
    WHERE clinic_id = 6 AND deleted_at IS NULL
),
scheduled AS (
    SELECT
        id,
        TIMESTAMPTZ '2026-11-30 18:50:00+05'
          - ((row_num - 1) * (INTERVAL '122 days' / GREATEST(total_rows, 1)::double precision)) AS analysis_at
    FROM ranked
)
UPDATE smad_analyses a
SET
    analysis_date = s.analysis_at,
    created_at = s.analysis_at - make_interval(mins => 10 + MOD(a.id * 19, 180)),
    updated_at = s.analysis_at + make_interval(mins => 5 + MOD(a.id * 23, 90))
FROM scheduled s
WHERE a.id = s.id;

-- Tekshiruv: ID DESC oqimida yangi sana yuqorida, eski sana pastda bo'lishi kerak.
WITH all_rows AS (
    SELECT 'EKG'::text AS tur, id, analysis_date FROM ecg_analyses
    WHERE clinic_id = 6 AND deleted_at IS NULL
    UNION ALL
    SELECT 'Holter', id, analysis_date FROM holter_analyses
    WHERE clinic_id = 6 AND deleted_at IS NULL
    UNION ALL
    SELECT 'SMAD', id, analysis_date FROM smad_analyses
    WHERE clinic_id = 6 AND deleted_at IS NULL
),
ordered AS (
    SELECT
        tur,
        id,
        analysis_date,
        LAG(analysis_date) OVER (PARTITION BY tur ORDER BY id DESC) AS previous_date
    FROM all_rows
)
SELECT
    tur,
    COUNT(*) AS jami,
    MAX(analysis_date) AS eng_yangi_sana,
    MIN(analysis_date) AS eng_eski_sana,
    COUNT(*) FILTER (WHERE analysis_date > previous_date) AS id_sana_tartib_buzilishi
FROM ordered
GROUP BY tur
ORDER BY tur;

COMMIT;
