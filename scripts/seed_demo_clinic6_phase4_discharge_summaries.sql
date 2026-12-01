-- NMED video-demo seed, 4-bosqich: 4 yoki undan ortiq tayyor tahlilli
-- bemorlar uchun [DEMO] vipiska yaratish.
--
-- Vipiskaga bemorning klinika 6 dagi barcha tayyor EKG, Lab, Holter va SMAD
-- tahlillari item sifatida kiritiladi. Matn maydonlarida faqat mavjud AI
-- xulosasidan qisqa jamlanma va aniq DEMO belgisi bo'ladi; dori retsepti yoki
-- haqiqiy klinik qaror uydirib yozilmaydi.
-- Qayta ishga tushirish bir bemor uchun ikkinchi DEMO vipiska yaratmaydi.

BEGIN;

CREATE TEMP TABLE nmed_demo_discharge_plan ON COMMIT DROP AS
WITH analysis_rows AS MATERIALIZED (
    SELECT
        'ecg'::text AS analysis_type,
        a.id AS analysis_id,
        a.patient_id,
        COALESCE(a.analysis_date, a.created_at) AS snapshot_date,
        a.ai_answer_data
    FROM ecg_analyses a
    WHERE a.clinic_id = 6 AND a.deleted_at IS NULL AND a.status = 2

    UNION ALL

    SELECT
        'lab', a.id, a.patient_id,
        COALESCE(a.analysis_date, a.created_at), a.ai_answer_data
    FROM lab_analyses a
    WHERE a.clinic_id = 6 AND a.deleted_at IS NULL AND a.status = 2

    UNION ALL

    SELECT
        'holter', a.id, a.patient_id,
        COALESCE(a.analysis_date, a.created_at), a.ai_answer_data
    FROM holter_analyses a
    WHERE a.clinic_id = 6 AND a.deleted_at IS NULL AND a.status = 2

    UNION ALL

    SELECT
        'smad', a.id, a.patient_id,
        COALESCE(a.analysis_date, a.created_at), a.ai_answer_data
    FROM smad_analyses a
    WHERE a.clinic_id = 6 AND a.deleted_at IS NULL AND a.status = 2
),
patient_stats AS (
    SELECT
        patient_id,
        COUNT(*)::int AS analysis_count,
        MIN(snapshot_date)::date AS admission_date,
        MAX(snapshot_date)::date AS discharge_date,
        string_agg(DISTINCT UPPER(analysis_type), ', ' ORDER BY UPPER(analysis_type)) AS analysis_types,
        LEFT(
            string_agg(
                '[' || UPPER(analysis_type) || '] ' || COALESCE(
                    NULLIF(ai_answer_data ->> 'final_summary', ''),
                    NULLIF(ai_answer_data ->> 'automatic_analysis', ''),
                    'AI xulosasi mavjud'
                ),
                E'\n\n' ORDER BY snapshot_date DESC, analysis_id DESC
            ),
            12000
        ) AS ai_summary
    FROM analysis_rows
    GROUP BY patient_id
    HAVING COUNT(*) >= 4
),
assigned_doctors AS MATERIALIZED (
    SELECT a.patient_id, j.doctor_id
    FROM ecg_analyses a
    JOIN ecg_analyse_doctors j ON j.ecg_analyse_id = a.id
    WHERE a.clinic_id = 6 AND a.deleted_at IS NULL

    UNION ALL

    SELECT a.patient_id, j.doctor_id
    FROM holter_analyses a
    JOIN holter_analyse_doctors j ON j.holter_analyse_id = a.id
    WHERE a.clinic_id = 6 AND a.deleted_at IS NULL

    UNION ALL

    SELECT a.patient_id, j.doctor_id
    FROM smad_analyses a
    JOIN smad_analyse_doctors j ON j.smad_analyse_id = a.id
    WHERE a.clinic_id = 6 AND a.deleted_at IS NULL

    UNION ALL

    SELECT a.patient_id, j.doctor_id
    FROM lab_analyses a
    JOIN lab_analyse_doctors j ON j.lab_analyse_id = a.id
    WHERE a.clinic_id = 6 AND a.deleted_at IS NULL
),
demo_doctors AS MATERIALIZED (
    SELECT DISTINCT d.id
    FROM doctors d
    JOIN users u ON u.id = d.user_id
    WHERE u.clinic_id = 6
      AND u.role_id = 4
      AND u.status = true
      AND EXISTS (SELECT 1 FROM doctor_position dp WHERE dp.doctor_id = d.id)
)
SELECT
    ps.patient_id,
    doctor.id AS doctor_id,
    'IB-DEMO-2026-' || LPAD(ps.patient_id::text, 8, '0') AS history_number,
    GREATEST(DATE '2026-08-01', ps.admission_date - 2) AS admission_date,
    ps.discharge_date,
    LEAST(DATE '2026-11-30', ps.discharge_date + 1) AS document_date,
    ps.analysis_count,
    ps.analysis_types,
    ps.ai_summary
FROM patient_stats ps
CROSS JOIN LATERAL (
    SELECT doctor_id
    FROM assigned_doctors ad
    WHERE ad.patient_id = ps.patient_id
    GROUP BY doctor_id
    ORDER BY COUNT(*) DESC, md5(ps.patient_id::text || ':' || doctor_id::text || ':vipiska-doctor')
    LIMIT 1
) assigned_doctor
CROSS JOIN LATERAL (
    SELECT COALESCE(
        assigned_doctor.doctor_id,
        (SELECT d.id FROM demo_doctors d
         ORDER BY md5(ps.patient_id::text || ':' || d.id::text || ':vipiska-fallback')
         LIMIT 1)
    ) AS id
) doctor
WHERE NOT EXISTS (
    SELECT 1
    FROM discharge_summaries ds
    WHERE ds.clinic_id = 6
      AND ds.history_number = 'IB-DEMO-2026-' || LPAD(ps.patient_id::text, 8, '0')
);

-- Agar birorta 4+ tahlilli bemor bo'lmasa yoki doctor linklar bo'lmasa,
-- sukut bo'yicha bo'sh insert bilan tugaydi; noto'g'ri ma'lumot yozilmaydi.
CREATE TEMP TABLE nmed_demo_discharge_created (
    discharge_id integer PRIMARY KEY,
    patient_id integer NOT NULL
) ON COMMIT DROP;

WITH inserted AS (
    INSERT INTO discharge_summaries (
        patient_id, clinic_id, doctor_id, history_number,
        document_date, admission_date, discharge_date,
        diagnosis_main, diagnosis_concomitant, diagnosis_complications,
        complaints_text, anamnesis, objective_status, treatment,
        discharge_condition, recommendations_text, include_patient_copy,
        created_at, updated_at
    )
    SELECT
        plan.patient_id,
        6,
        plan.doctor_id,
        plan.history_number,
        plan.document_date,
        plan.admission_date,
        plan.discharge_date,
        '[DEMO] Tahlillar bo''yicha klinik baholash',
        '[DEMO] Kiritilgan tahlil turlari: ' || plan.analysis_types,
        NULL,
        NULL,
        '[DEMO] Bemor bo''yicha ' || plan.analysis_count || ' ta tayyor tahlil jamlandi.',
        LEFT('[DEMO] Mavjud AI xulosalari jamlanmasi:' || E'\n' || COALESCE(plan.ai_summary, 'AI matni topilmadi.'), 18000),
        NULL,
        '[DEMO] Chiqish vaqtida tahlil natijalari ko''rib chiqildi.',
        '[DEMO] Ushbu hujjat video namoyishi uchun yaratilgan. Yakuniy klinik qarorni davolovchi shifokor qabul qiladi.',
        true,
        ((plan.document_date::timestamp + TIME '15:00') AT TIME ZONE 'Asia/Tashkent'),
        ((plan.document_date::timestamp + TIME '15:15') AT TIME ZONE 'Asia/Tashkent')
    FROM nmed_demo_discharge_plan plan
    RETURNING id, history_number, patient_id
)
INSERT INTO nmed_demo_discharge_created (discharge_id, patient_id)
SELECT id, patient_id FROM inserted;

WITH analysis_rows AS (
    SELECT 'ecg'::text AS analysis_type, a.id AS analysis_id, a.patient_id,
           COALESCE(a.analysis_date, a.created_at) AS snapshot_date
    FROM ecg_analyses a WHERE a.clinic_id = 6 AND a.deleted_at IS NULL AND a.status = 2
    UNION ALL
    SELECT 'lab', a.id, a.patient_id, COALESCE(a.analysis_date, a.created_at)
    FROM lab_analyses a WHERE a.clinic_id = 6 AND a.deleted_at IS NULL AND a.status = 2
    UNION ALL
    SELECT 'holter', a.id, a.patient_id, COALESCE(a.analysis_date, a.created_at)
    FROM holter_analyses a WHERE a.clinic_id = 6 AND a.deleted_at IS NULL AND a.status = 2
    UNION ALL
    SELECT 'smad', a.id, a.patient_id, COALESCE(a.analysis_date, a.created_at)
    FROM smad_analyses a WHERE a.clinic_id = 6 AND a.deleted_at IS NULL AND a.status = 2
)
INSERT INTO discharge_summary_items (
    discharge_summary_id, analysis_type, analysis_id, snapshot_date
)
SELECT
    created.discharge_id,
    a.analysis_type,
    a.analysis_id,
    a.snapshot_date
FROM nmed_demo_discharge_created created
JOIN analysis_rows a ON a.patient_id = created.patient_id
ON CONFLICT (discharge_summary_id, analysis_type, analysis_id) DO NOTHING;

SELECT
    COUNT(*) AS yaratilgan_demo_vipiskalar,
    COALESCE(SUM(item_count), 0) AS vipiskaga_kiritilgan_tahlillar,
    COALESCE(MAX(item_count), 0) AS_bir_vipiskadagi_eng_kop_tahlil
FROM (
    SELECT
        c.discharge_id,
        COUNT(i.id)::int AS item_count
    FROM nmed_demo_discharge_created c
    LEFT JOIN discharge_summary_items i ON i.discharge_summary_id = c.discharge_id
    GROUP BY c.discharge_id
) x;

COMMIT;
