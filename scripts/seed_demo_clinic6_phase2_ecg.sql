-- NMED video-demo seed, 2-bosqich: klinika 6 EKG tahlillarini 4,231 taga yetkazish.
--
-- Shartlar:
--   * faqat klinika 6 hamda NMED-DEMO-2026 bemorlari ishlatiladi;
--   * yangi EKG faqat bu klinikada EKGsi yo'q bemorga beriladi;
--   * manba EKG jinsi va yoshiga eng yaqin bemordan tanlanadi;
--   * hamshira yaratgan, 1-3 ta demo shifokor biriktirilgan ko'rinishda bo'ladi;
--   * qayta ishga tushirish sonni 4,231 dan oshirmaydi.
--
-- Bu script fayllarni diskda ko'paytirmaydi: xavfsiz UUID fayl havolalari va
-- AI natijasi manbadan qayta ishlatiladi. 3-bosqich sanalarni qayta taqsimlaydi.

BEGIN;

DO $$
DECLARE
    needed_count integer;
    eligible_count integer;
    source_count integer;
    nurse_count integer;
    doctor_count integer;
BEGIN
    SELECT GREATEST(4231 - COUNT(*), 0)
    INTO needed_count
    FROM ecg_analyses
    WHERE clinic_id = 6 AND deleted_at IS NULL;

    SELECT COUNT(*)
    INTO eligible_count
    FROM patients p
    WHERE (
        p.address LIKE '%[NMED-DEMO-2026]%'
        OR EXISTS (
            SELECT 1 FROM lab_analyses la
            WHERE la.patient_id = p.id AND la.clinic_id = 6 AND la.deleted_at IS NULL
        )
        OR EXISTS (
            SELECT 1 FROM holter_analyses ha
            WHERE ha.patient_id = p.id AND ha.clinic_id = 6 AND ha.deleted_at IS NULL
        )
        OR EXISTS (
            SELECT 1 FROM smad_analyses sa
            WHERE sa.patient_id = p.id AND sa.clinic_id = 6 AND sa.deleted_at IS NULL
        )
    )
    AND NOT EXISTS (
        SELECT 1 FROM ecg_analyses ea
        WHERE ea.patient_id = p.id AND ea.clinic_id = 6 AND ea.deleted_at IS NULL
    );

    SELECT COUNT(*)
    INTO source_count
    FROM ecg_analyses
    WHERE clinic_id = 6
      AND deleted_at IS NULL
      AND COALESCE(document_number, '') NOT LIKE 'NMED-EKG-DEMO-%';

    SELECT COUNT(*)
    INTO nurse_count
    FROM doctors d
    JOIN users u ON u.id = d.user_id
    WHERE u.clinic_id = 6 AND u.role_id = 5 AND u.status = true;

    SELECT COUNT(DISTINCT d.id)
    INTO doctor_count
    FROM doctors d
    JOIN users u ON u.id = d.user_id
    WHERE u.clinic_id = 6
      AND u.role_id = 4
      AND u.status = true
      AND EXISTS (SELECT 1 FROM doctor_position dp WHERE dp.doctor_id = d.id);

    IF needed_count = 0 THEN
        RAISE NOTICE 'Klinika 6 EKG soni allaqachon 4,231 yoki undan ko''p; yangi yozuv qo''shilmadi.';
    ELSIF eligible_count < needed_count THEN
        RAISE EXCEPTION 'EKG uchun % bemor kerak, ammo faqat % ta mos bemor bor.', needed_count, eligible_count;
    ELSIF source_count = 0 THEN
        RAISE EXCEPTION 'Nusxalash uchun manba EKG topilmadi.';
    ELSIF nurse_count = 0 OR doctor_count = 0 THEN
        RAISE EXCEPTION 'Faol demo hamshira yoki mutaxassislikli shifokor topilmadi.';
    END IF;
END $$;

CREATE TEMP TABLE nmed_demo_ecg_plan ON COMMIT DROP AS
WITH needed AS (
    SELECT GREATEST(4231 - COUNT(*), 0)::integer AS count
    FROM ecg_analyses
    WHERE clinic_id = 6 AND deleted_at IS NULL
),
eligible_patients AS (
    SELECT p.id, p.gender, p.birthdate
    FROM patients p
    WHERE (
        p.address LIKE '%[NMED-DEMO-2026]%'
        OR EXISTS (
            SELECT 1 FROM lab_analyses la
            WHERE la.patient_id = p.id AND la.clinic_id = 6 AND la.deleted_at IS NULL
        )
        OR EXISTS (
            SELECT 1 FROM holter_analyses ha
            WHERE ha.patient_id = p.id AND ha.clinic_id = 6 AND ha.deleted_at IS NULL
        )
        OR EXISTS (
            SELECT 1 FROM smad_analyses sa
            WHERE sa.patient_id = p.id AND sa.clinic_id = 6 AND sa.deleted_at IS NULL
        )
    )
    AND NOT EXISTS (
        SELECT 1 FROM ecg_analyses ea
        WHERE ea.patient_id = p.id AND ea.clinic_id = 6 AND ea.deleted_at IS NULL
    )
),
selected_patients AS (
    SELECT *
    FROM eligible_patients
    ORDER BY md5(id::text || ':nmed-demo-ecg-patient')
    LIMIT (SELECT count FROM needed)
),
source_ecg AS MATERIALIZED (
    SELECT a.id, p.gender, p.birthdate
    FROM ecg_analyses a
    JOIN patients p ON p.id = a.patient_id
    WHERE a.clinic_id = 6
      AND a.deleted_at IS NULL
      AND COALESCE(a.document_number, '') NOT LIKE 'NMED-EKG-DEMO-%'
),
demo_nurses AS MATERIALIZED (
    SELECT d.id
    FROM doctors d
    JOIN users u ON u.id = d.user_id
    WHERE u.clinic_id = 6 AND u.role_id = 5 AND u.status = true
)
SELECT
    p.id AS patient_id,
    source.id AS source_ecg_id,
    nurse.id AS created_nurse_id,
    'NMED-EKG-DEMO-' || LPAD(p.id::text, 8, '0') AS document_number
FROM selected_patients p
CROSS JOIN LATERAL (
    SELECT s.id
    FROM source_ecg s
    ORDER BY
        CASE WHEN s.gender IS NOT DISTINCT FROM p.gender THEN 0 ELSE 1 END,
        ABS(
            COALESCE(EXTRACT(YEAR FROM age(DATE '2026-12-01', s.birthdate)), 50)
            - COALESCE(EXTRACT(YEAR FROM age(DATE '2026-12-01', p.birthdate)), 50)
        ),
        md5(p.id::text || ':' || s.id::text || ':nmed-demo-ecg-source')
    LIMIT 1
) source
CROSS JOIN LATERAL (
    SELECT n.id
    FROM demo_nurses n
    ORDER BY md5(p.id::text || ':' || n.id::text || ':nmed-demo-ecg-nurse')
    LIMIT 1
) nurse;

CREATE TEMP TABLE nmed_demo_ecg_inserted (
    ecg_id integer PRIMARY KEY,
    patient_id integer NOT NULL
) ON COMMIT DROP;

WITH inserted AS (
    INSERT INTO ecg_analyses (
        created_doctor_id,
        clinic_id,
        patient_id,
        status,
        document_number,
        analyse_file_link,
        generated_file_link,
        generated_short_file_link,
        ai_answer_data,
        created_at,
        analysis_date,
        updated_at,
        file_hash,
        original_filename,
        ai_lang
    )
    SELECT
        plan.created_nurse_id,
        6,
        plan.patient_id,
        source.status,
        plan.document_number,
        source.analyse_file_link,
        source.generated_file_link,
        source.generated_short_file_link,
        source.ai_answer_data,
        CURRENT_TIMESTAMP,
        CURRENT_TIMESTAMP,
        CURRENT_TIMESTAMP,
        NULL,
        source.original_filename,
        source.ai_lang
    FROM nmed_demo_ecg_plan plan
    JOIN ecg_analyses source ON source.id = plan.source_ecg_id
    RETURNING id, document_number, patient_id
)
INSERT INTO nmed_demo_ecg_inserted (ecg_id, patient_id)
SELECT i.id, i.patient_id
FROM inserted i;

-- Har bir yangi EKGga kamida bitta, ayrimlariga 2-3 ta davolovchi shifokor.
WITH demo_doctors AS MATERIALIZED (
    SELECT DISTINCT d.id
    FROM doctors d
    JOIN users u ON u.id = d.user_id
    WHERE u.clinic_id = 6
      AND u.role_id = 4
      AND u.status = true
      AND EXISTS (SELECT 1 FROM doctor_position dp WHERE dp.doctor_id = d.id)
),
assignment_plan AS (
    SELECT
        e.ecg_id,
        primary_doctor.id AS primary_doctor_id,
        secondary_doctor.id AS secondary_doctor_id,
        tertiary_doctor.id AS tertiary_doctor_id
    FROM nmed_demo_ecg_inserted e
    CROSS JOIN LATERAL (
        SELECT d.id
        FROM demo_doctors d
        ORDER BY md5(e.ecg_id::text || ':' || d.id::text || ':primary')
        LIMIT 1
    ) primary_doctor
    LEFT JOIN LATERAL (
        SELECT d.id
        FROM demo_doctors d
        WHERE d.id <> primary_doctor.id
          AND md5(e.ecg_id::text || ':secondary-flag') < '59999999999999999999999999999999'
        ORDER BY md5(e.ecg_id::text || ':' || d.id::text || ':secondary')
        LIMIT 1
    ) secondary_doctor ON true
    LEFT JOIN LATERAL (
        SELECT d.id
        FROM demo_doctors d
        WHERE d.id <> primary_doctor.id
          AND d.id <> COALESCE(secondary_doctor.id, -1)
          AND md5(e.ecg_id::text || ':tertiary-flag') < '19999999999999999999999999999999'
        ORDER BY md5(e.ecg_id::text || ':' || d.id::text || ':tertiary')
        LIMIT 1
    ) tertiary_doctor ON true
)
INSERT INTO ecg_analyse_doctors (
    ecg_analyse_id,
    doctor_id,
    is_viewed,
    created_at,
    updated_at
)
SELECT
    ap.ecg_id,
    x.doctor_id,
    false,
    CURRENT_TIMESTAMP,
    CURRENT_TIMESTAMP
FROM assignment_plan ap
CROSS JOIN LATERAL (
    VALUES
        (ap.primary_doctor_id),
        (ap.secondary_doctor_id),
        (ap.tertiary_doctor_id)
) x(doctor_id)
WHERE x.doctor_id IS NOT NULL;

SELECT
    COUNT(*) AS klinika_6_ekg_soni,
    COUNT(*) FILTER (WHERE document_number LIKE 'NMED-EKG-DEMO-%') AS demo_ekg_soni,
    COUNT(*) FILTER (WHERE created_doctor_id IN (
        SELECT d.id FROM doctors d JOIN users u ON u.id = d.user_id
        WHERE u.clinic_id = 6 AND u.role_id = 5
    )) AS hamshira_yuklagan_ekg_soni
FROM ecg_analyses
WHERE clinic_id = 6 AND deleted_at IS NULL;

COMMIT;
