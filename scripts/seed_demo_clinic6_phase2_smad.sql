-- NMED video-demo seed, 2-bosqich: klinika 6 SMAD tahlillarini 2,834 taga yetkazish.
-- Qayta ishlatilsa targetdan ortiq yozuv yaratmaydi.

BEGIN;

DO $$
DECLARE
    needed_count integer;
    eligible_count integer;
    source_count integer;
    nurse_count integer;
    doctor_count integer;
BEGIN
    SELECT GREATEST(2834 - COUNT(*), 0) INTO needed_count
    FROM smad_analyses WHERE clinic_id = 6 AND deleted_at IS NULL;

    SELECT COUNT(*) INTO eligible_count
    FROM patients p
    WHERE (
        p.address LIKE '%[NMED-DEMO-2026]%'
        OR EXISTS (SELECT 1 FROM lab_analyses x WHERE x.patient_id = p.id AND x.clinic_id = 6 AND x.deleted_at IS NULL)
        OR EXISTS (SELECT 1 FROM ecg_analyses x WHERE x.patient_id = p.id AND x.clinic_id = 6 AND x.deleted_at IS NULL)
        OR EXISTS (SELECT 1 FROM holter_analyses x WHERE x.patient_id = p.id AND x.clinic_id = 6 AND x.deleted_at IS NULL)
    )
    AND NOT EXISTS (
        SELECT 1 FROM smad_analyses x
        WHERE x.patient_id = p.id AND x.clinic_id = 6 AND x.deleted_at IS NULL
    );

    SELECT COUNT(*) INTO source_count
    FROM smad_analyses
    WHERE clinic_id = 6 AND deleted_at IS NULL
      AND COALESCE(document_number, '') NOT LIKE 'NMED-SMAD-DEMO-%';

    SELECT COUNT(*) INTO nurse_count
    FROM doctors d JOIN users u ON u.id = d.user_id
    WHERE u.clinic_id = 6 AND u.role_id = 5 AND u.status = true;

    SELECT COUNT(DISTINCT d.id) INTO doctor_count
    FROM doctors d JOIN users u ON u.id = d.user_id
    WHERE u.clinic_id = 6 AND u.role_id = 4 AND u.status = true
      AND EXISTS (SELECT 1 FROM doctor_position dp WHERE dp.doctor_id = d.id);

    IF needed_count = 0 THEN
        RAISE NOTICE 'Klinika 6 SMAD soni allaqachon 2,834 yoki undan ko''p; yangi yozuv qo''shilmadi.';
    ELSIF eligible_count < needed_count THEN
        RAISE EXCEPTION 'SMAD uchun % bemor kerak, ammo faqat % ta mos bemor bor.', needed_count, eligible_count;
    ELSIF source_count = 0 THEN
        RAISE EXCEPTION 'Nusxalash uchun manba SMAD topilmadi.';
    ELSIF nurse_count = 0 OR doctor_count = 0 THEN
        RAISE EXCEPTION 'Faol demo hamshira yoki mutaxassislikli shifokor topilmadi.';
    END IF;
END $$;

CREATE TEMP TABLE nmed_demo_smad_plan ON COMMIT DROP AS
WITH needed AS (
    SELECT GREATEST(2834 - COUNT(*), 0)::integer AS count
    FROM smad_analyses WHERE clinic_id = 6 AND deleted_at IS NULL
),
eligible_patients AS (
    SELECT p.id, p.gender, p.birthdate
    FROM patients p
    WHERE (
        p.address LIKE '%[NMED-DEMO-2026]%'
        OR EXISTS (SELECT 1 FROM lab_analyses x WHERE x.patient_id = p.id AND x.clinic_id = 6 AND x.deleted_at IS NULL)
        OR EXISTS (SELECT 1 FROM ecg_analyses x WHERE x.patient_id = p.id AND x.clinic_id = 6 AND x.deleted_at IS NULL)
        OR EXISTS (SELECT 1 FROM holter_analyses x WHERE x.patient_id = p.id AND x.clinic_id = 6 AND x.deleted_at IS NULL)
    )
    AND NOT EXISTS (
        SELECT 1 FROM smad_analyses x
        WHERE x.patient_id = p.id AND x.clinic_id = 6 AND x.deleted_at IS NULL
    )
),
selected_patients AS (
    SELECT * FROM eligible_patients
    ORDER BY md5(id::text || ':nmed-demo-smad-patient')
    LIMIT (SELECT count FROM needed)
),
sources AS MATERIALIZED (
    SELECT a.id, p.gender, p.birthdate
    FROM smad_analyses a JOIN patients p ON p.id = a.patient_id
    WHERE a.clinic_id = 6 AND a.deleted_at IS NULL
      AND COALESCE(a.document_number, '') NOT LIKE 'NMED-SMAD-DEMO-%'
),
nurses AS MATERIALIZED (
    SELECT d.id FROM doctors d JOIN users u ON u.id = d.user_id
    WHERE u.clinic_id = 6 AND u.role_id = 5 AND u.status = true
),
demo_doctors AS MATERIALIZED (
    SELECT DISTINCT d.id FROM doctors d JOIN users u ON u.id = d.user_id
    WHERE u.clinic_id = 6 AND u.role_id = 4 AND u.status = true
      AND EXISTS (SELECT 1 FROM doctor_position dp WHERE dp.doctor_id = d.id)
)
SELECT
    p.id AS patient_id,
    src.id AS source_smad_id,
    nurse.id AS created_nurse_id,
    primary_doctor.id AS main_doctor_id,
    'NMED-SMAD-DEMO-' || LPAD(p.id::text, 8, '0') AS document_number
FROM selected_patients p
CROSS JOIN LATERAL (
    SELECT s.id
    FROM sources s
    ORDER BY
        CASE WHEN s.gender IS NOT DISTINCT FROM p.gender THEN 0 ELSE 1 END,
        ABS(COALESCE(EXTRACT(YEAR FROM age(DATE '2026-12-01', s.birthdate)), 50)
          - COALESCE(EXTRACT(YEAR FROM age(DATE '2026-12-01', p.birthdate)), 50)),
        md5(p.id::text || ':' || s.id::text || ':nmed-demo-smad-source')
    LIMIT 1
) src
CROSS JOIN LATERAL (
    SELECT n.id FROM nurses n
    ORDER BY md5(p.id::text || ':' || n.id::text || ':nmed-demo-smad-nurse')
    LIMIT 1
) nurse
CROSS JOIN LATERAL (
    SELECT d.id FROM demo_doctors d
    ORDER BY md5(p.id::text || ':' || d.id::text || ':nmed-demo-smad-main-doctor')
    LIMIT 1
) primary_doctor;

CREATE TEMP TABLE nmed_demo_smad_inserted (
    smad_id integer PRIMARY KEY,
    main_doctor_id integer NOT NULL
) ON COMMIT DROP;

WITH inserted AS (
    INSERT INTO smad_analyses (
        clinic_id, created_doctor_id, patient_id, main_doctor_id, status,
        document_number, analyse_file_link, ai_answer_data,
        created_at, analysis_date, updated_at,
        file_hash, original_filename, ai_lang
    )
    SELECT
        6, plan.created_nurse_id, plan.patient_id, plan.main_doctor_id, source.status,
        plan.document_number, source.analyse_file_link, source.ai_answer_data,
        CURRENT_TIMESTAMP, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP,
        NULL, source.original_filename, source.ai_lang
    FROM nmed_demo_smad_plan plan
    JOIN smad_analyses source ON source.id = plan.source_smad_id
    RETURNING id, document_number
)
INSERT INTO nmed_demo_smad_inserted (smad_id, main_doctor_id)
SELECT i.id, plan.main_doctor_id
FROM inserted i
JOIN nmed_demo_smad_plan plan ON plan.document_number = i.document_number;

WITH demo_doctors AS MATERIALIZED (
    SELECT DISTINCT d.id FROM doctors d JOIN users u ON u.id = d.user_id
    WHERE u.clinic_id = 6 AND u.role_id = 4 AND u.status = true
      AND EXISTS (SELECT 1 FROM doctor_position dp WHERE dp.doctor_id = d.id)
),
base AS (
    SELECT
        i.smad_id,
        i.main_doctor_id AS primary_doctor_id,
        secondary_doctor.id AS secondary_doctor_id,
        tertiary_doctor.id AS tertiary_doctor_id
    FROM nmed_demo_smad_inserted i
    LEFT JOIN LATERAL (
        SELECT d.id FROM demo_doctors d
        WHERE d.id <> i.main_doctor_id
          AND md5(i.smad_id::text || ':secondary-flag') < '59999999999999999999999999999999'
        ORDER BY md5(i.smad_id::text || ':' || d.id::text || ':secondary') LIMIT 1
    ) secondary_doctor ON true
    LEFT JOIN LATERAL (
        SELECT d.id FROM demo_doctors d
        WHERE d.id <> i.main_doctor_id AND d.id <> COALESCE(secondary_doctor.id, -1)
          AND md5(i.smad_id::text || ':tertiary-flag') < '19999999999999999999999999999999'
        ORDER BY md5(i.smad_id::text || ':' || d.id::text || ':tertiary') LIMIT 1
    ) tertiary_doctor ON true
)
INSERT INTO smad_analyse_doctors (
    smad_analyse_id, doctor_id, is_viewed, created_at, updated_at
)
SELECT b.smad_id, x.doctor_id, false, CURRENT_TIMESTAMP, CURRENT_TIMESTAMP
FROM base b
CROSS JOIN LATERAL (
    VALUES (b.primary_doctor_id), (b.secondary_doctor_id), (b.tertiary_doctor_id)
) x(doctor_id)
WHERE x.doctor_id IS NOT NULL;

SELECT
    COUNT(*) AS klinika_6_smad_soni,
    COUNT(*) FILTER (WHERE document_number LIKE 'NMED-SMAD-DEMO-%') AS demo_smad_soni
FROM smad_analyses
WHERE clinic_id = 6 AND deleted_at IS NULL;

COMMIT;
