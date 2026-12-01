-- NMED video-demo seed, 1b-bosqich: tumanlarni tabiiy taqsimlash.
--
-- Klinikadagi barcha faol tahlillarga bog'langan bemorlar hamda 1-bosqichda
-- yaratilgan NMED-DEMO-2026 bemorlar qamraladi. 80% Toshkent shahri
-- tumanlariga, 20% esa qolgan hududlarga deterministik pseudo-random tarzda
-- biriktiriladi. Shu bois qayta ishga tushirish natijani o'zgartirmaydi.

BEGIN;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM districts d
        JOIN regions r ON r.id = d.region_id
        WHERE r.name_uz ILIKE 'Toshkent sh%'
           OR r.name_en ILIKE 'Tashkent City%'
           OR r.name_ru ILIKE 'г. Ташкент%'
    ) THEN
        RAISE EXCEPTION
            'Toshkent shahri regioni topilmadi. regions jadvalidagi name_uz/name_en/name_ru qiymatini tekshiring.';
    END IF;
END $$;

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
    UNION
    SELECT id FROM patients
    WHERE address LIKE '%[NMED-DEMO-2026]%'
),
tashkent_city_districts AS MATERIALIZED (
    SELECT d.id
    FROM districts d
    JOIN regions r ON r.id = d.region_id
    WHERE r.name_uz ILIKE 'Toshkent sh%'
       OR r.name_en ILIKE 'Tashkent City%'
       OR r.name_ru ILIKE 'г. Ташкент%'
),
other_districts AS MATERIALIZED (
    SELECT d.id
    FROM districts d
    WHERE NOT EXISTS (
        SELECT 1
        FROM tashkent_city_districts tc
        WHERE tc.id = d.id
    )
),
assignments AS (
    SELECT
        p.id AS patient_id,
        CASE
            -- 0xCC... / 0xFF... = 80%; Toshkent shahar ustun.
            WHEN md5(p.id::text || ':nmed-demo-tashkent-share')
                < 'cccccccccccccccccccccccccccccccc'
            THEN (
                SELECT id
                FROM tashkent_city_districts
                ORDER BY md5(p.id::text || id::text || ':district')
                LIMIT 1
            )
            ELSE COALESCE(
                (
                    SELECT id
                    FROM other_districts
                    ORDER BY md5(p.id::text || id::text || ':district')
                    LIMIT 1
                ),
                (
                    SELECT id
                    FROM tashkent_city_districts
                    ORDER BY md5(p.id::text || id::text || ':district-fallback')
                    LIMIT 1
                )
            )
        END AS district_id
    FROM patients p
    JOIN clinic_patients cp ON cp.patient_id = p.id
)
UPDATE patients p
SET
    district_id = a.district_id,
    updated_at = CURRENT_TIMESTAMP
FROM assignments a
WHERE p.id = a.patient_id;

-- Natija: Toshkent shahri tumanlari ko'pchilikni tashkil etishi kerak.
SELECT
    r.name_uz AS region,
    d.name_uz AS tuman,
    COUNT(*) AS bemorlar_soni
FROM patients p
JOIN districts d ON d.id = p.district_id
JOIN regions r ON r.id = d.region_id
WHERE p.address LIKE '%[NMED-DEMO-2026]%'
GROUP BY r.name_uz, d.name_uz
ORDER BY bemorlar_soni DESC, region, tuman;

COMMIT;
