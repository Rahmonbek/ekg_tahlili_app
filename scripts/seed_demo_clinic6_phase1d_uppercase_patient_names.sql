-- NMED video-demo seed, 1d-bosqich: bemor F.I.Sh. ni katta harf formatiga o'tkazish.
-- Faqat klinika 6 tahlillarida qatnashgan yoki NMED-DEMO-2026 belgili bemorlar qamraladi.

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
)
UPDATE patients p
SET
    firstname = UPPER(BTRIM(p.firstname)),
    lastname = UPPER(BTRIM(p.lastname)),
    sure_name = UPPER(BTRIM(p.sure_name)),
    updated_at = CURRENT_TIMESTAMP
FROM clinic_patients cp
WHERE p.id = cp.patient_id;

SELECT
    COUNT(*) AS jami_bemorlar,
    COUNT(*) FILTER (WHERE firstname <> UPPER(firstname)) AS kichik_harfli_ism,
    COUNT(*) FILTER (WHERE lastname <> UPPER(lastname)) AS kichik_harfli_familiya,
    COUNT(*) FILTER (WHERE sure_name <> UPPER(sure_name)) AS kichik_harfli_otasining_ismi
FROM patients p
JOIN clinic_patients cp ON cp.patient_id = p.id;

COMMIT;
