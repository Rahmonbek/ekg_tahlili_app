import { Alert, Button, Col, Form, Row, Select, Tooltip, Upload } from 'antd';
import { InboxOutlined, ReloadOutlined } from '@ant-design/icons';
import React, { useCallback } from 'react';
import { useTranslation } from 'react-i18next';
import { IoAlertCircleSharp } from 'react-icons/io5';
import { MoonLoader } from 'react-spinners';

import { usePatientNameSearch } from '../../../hooks/usePatientNameSearch';
import { useRegionDistrict } from '../../../hooks/useRegionDistrict';
import { useDoctorPositions } from '../../../hooks/useDoctorPositions';
import { getTodayDateInputValue, useAnalyzerState } from '../../../hooks/useAnalyzerState';

import PatientNameSearch from '../../../components/shared/PatientNameSearch';
import PatientInfoForm from '../../../components/shared/PatientInfoForm';
import DoctorSelectSection from '../../../components/shared/DoctorSelectSection';

import { analyzeParasitologyFile, getParasitologyByPatientId } from '../../../host/parasitologyService';
import { useBackgroundAnalysis } from '../../../hooks/useBackgroundAnalysis';
import { useStore } from '../../../store/Store';
import { warningAlert, dangerAlert } from '../../../tools/Alerts';
import { validatedBeforeUpload } from '../../../tools/validatedBeforeUpload';

import ParasitologyResult from './ParasitologyResult';
import ParasitologyOldResult from './ParasitologyOldResult';
import DateField from '../../../components/shared/DateField';
import useDocumentTitle from '../../../tools/useDocumentTitle';
import { ensureCanAnalyze } from '../../../host/requests/BillingRequest';

export default function ParasitologyAnalyzer() {
    const { t } = useTranslation();
    useDocumentTitle(t('parasitology_upload', { defaultValue: "Parazitologik tahlil yuklash" }));
    const [form] = Form.useForm();
    const [form1] = Form.useForm();
    const [form2] = Form.useForm();
    const [gender, setGender] = React.useState(null);
    const [analysisDateValue, setAnalysisDateValue] = React.useState(getTodayDateInputValue());

    const { user } = useStore();
    const { runInBackground } = useBackgroundAnalysis();

    const { regions, districts, fetchDistricts } = useRegionDistrict();
    const {
        doctorDatas, positionDatas, selectedDoctors,
        onChangeDoctors, filterByPosition, resetDoctorSelection,
    } = useDoctorPositions();
    const { state, dispatch, resetAll } = useAnalyzerState();

    React.useEffect(() => {
        form2?.setFieldsValue?.({ lang: state.lang, analysis_date: analysisDateValue });
        if (!state.analysis_date && analysisDateValue) {
            dispatch({
                type: 'SET_FIELD',
                field: 'analysis_date',
                value: new Date(`${analysisDateValue}T00:00:00`).toISOString(),
            });
        }
    }, [analysisDateValue, dispatch, form2, state.analysis_date, state.lang]);

    const getOldAnalyses = useCallback(async (id, type) => {
        dispatch({ type: 'OLD_LOADING' });
        try {
            const res = await getParasitologyByPatientId({ id, page: type === 'first' ? 1 : state.page });
            dispatch({
                type: 'SET_OLD_ANALYSES',
                items: res.items,
                replace: type === 'first',
                nextPage: type === 'first' ? 2 : state.page + 1,
                totalPages: res.totalPages,
            });
        } catch {
            dispatch({ type: 'OLD_LOADED' });
        }
    }, [state.page, dispatch]);

    // Bemor ism/familiya bo'yicha qidiriladi va ro'yxatdan tanlanadi
    const patientSearch = usePatientNameSearch({
        form,
        getDistricts: fetchDistricts,
        onPatientFound: (data) => getOldAnalyses(data.id, 'first'),
    });
    const {
        patcient, loadingSave, checkReady, isCreating, cancelCreate,
        phoneValue, setPhoneValue, savePatcient, resetPatient,
    } = patientSearch;

    const handleUploadFile = useCallback((file) => (
        validatedBeforeUpload(file, {
            t,
            extensions: ['.jpg', '.jpeg', '.png'],
            onValid: () => {
                dispatch({ type: 'SET_FILES', files: [file], fileInput: '' });
                if (patcient?.id) getOldAnalyses(patcient.id, 'first');
            },
        })
    ), [t, patcient, getOldAnalyses, dispatch]);

    const canSubmit = state.files.length > 0 && !!analysisDateValue && selectedDoctors.length > 0;

    // ─── Retry / Reset — handleSubmit DAN OLDIN e'lon qilinishi SHART ───
    const retryAnalyse = useCallback(() => {
        resetPatient();
        resetDoctorSelection();
        setAnalysisDateValue(getTodayDateInputValue());
        resetAll();
        form.resetFields();
        form1.resetFields();
        form2.resetFields();
    }, [resetPatient, resetDoctorSelection, resetAll, form, form1, form2]);

    const handleSubmit = useCallback(async () => {
        if (state.files.length === 0) return dangerAlert(t('select_file_error'));

        let values;
        try {
            values = await form2.validateFields();
        } catch {
            return;
        }

        // Tarif/limit tekshiruvi forma tozalanishidan OLDIN
        if (!(await ensureCanAnalyze())) return;

        const formData = new FormData();
        formData.append('file', state.files[0]);
        selectedDoctors.forEach((d) => formData.append('DoctorIds', d.id));
        formData.append('PatcientId', patcient.id);
        formData.append('CreatedDoctorId', user.doctor.id);
        formData.append('ClinicId', user.clinic.id);
        formData.append('Magnification', values.magnification);
        formData.append('Lang', state.lang);
        if (state.analysis_date) {
            formData.append('AnalysisDate', state.analysis_date);
        }

        runInBackground({
            type: 'parasitology',
            label: t('bg_label_parasitology', { defaultValue: 'Parazitologiya tahlil' }),
            listPath: '/parasitology-analyses',
            analyzePromise: analyzeParasitologyFile(formData),
        });
        retryAnalyse();
    }, [state, patcient, user, selectedDoctors, runInBackground, form2, t, retryAnalyse]);


    return (
        <div>
            {/* Bemor qidirish */}
            <div className="main_card">
                <h1>
                    {t('patcient_info')}{' '}
                    <Tooltip placement="bottomRight" title={t('alert_patcient')}>
                        <span className="alert_icon"><IoAlertCircleSharp /></span>
                    </Tooltip>
                </h1>
                <div className="main_card_content">
                    {checkReady ? (
                        <div style={{ display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: 8 }}>
                            <strong>{[patcient?.lastName, patcient?.firstName, patcient?.sureName].filter(Boolean).join(' ')}</strong>
                            <Button type="link" icon={<ReloadOutlined />} onClick={retryAnalyse}>
                                {t('analyzer_other_patient', { defaultValue: 'Boshqa bemor' })}
                            </Button>
                        </div>
                    ) : (
                        <PatientNameSearch form={form1} search={patientSearch} />
                    )}
                    {isCreating && (
                        <Alert
                            type="info"
                            showIcon
                            style={{ margin: '8px 0' }}
                            message={t('patient_new_title', { defaultValue: 'Yangi bemor' })}
                            description={t('patient_new_hint', { defaultValue: "Faqat familiya va ism majburiy, qolganlari ixtiyoriy. Barcha ma'lumotlarni lotin harflarida kiriting." })}
                        />
                    )}
                    <PatientInfoForm
                        form={form}
                        patcient={patcient}
                        visible={isCreating || checkReady}
                        showIdentity
                        alwaysShowSave={isCreating}
                        onFinish={savePatcient}
                        loading={loadingSave}
                        phoneValue={phoneValue}
                        setPhoneValue={setPhoneValue}
                        gender={gender}
                        setGender={setGender}
                        regions={regions}
                        districts={districts}
                        fetchDistricts={fetchDistricts}
                    />
                    {isCreating && (
                        <Button type="link" onClick={cancelCreate}>
                            {t('cancel', { defaultValue: 'Bekor qilish' })}
                        </Button>
                    )}
                </div>
            </div>

            {/* Rasm yuklash */}
            {checkReady && (
                <div className="main_card">
                    <h1>
                        {t('parasitology_analyse')}{' '}
                        <Tooltip placement="bottomRight" title={t('alert_parasitology')}>
                            <span className="alert_icon"><IoAlertCircleSharp /></span>
                        </Tooltip>
                    </h1>
                    <div className="main_card_content">
                        <Form form={form2} name="parasitologyUpload" labelCol={{ span: 24 }} wrapperCol={{ span: 24 }}>
                            <Row>
                                <Col className="main_col" lg={24} xs={24} sm={24} md={24}>
                                    <Form.Item name="select_parasitology_file" label={t('select_parasitology_file')} rules={[{ required: true, message: t('field_required') }]}>
                                        <Upload.Dragger
                                            accept=".jpg,.jpeg,.png"
                                            beforeUpload={handleUploadFile}
                                            onRemove={() => dispatch({ type: 'SET_FILES', files: [], fileInput: '' })}
                                            maxCount={1}
                                            fileList={state.files.map((f, i) => ({
                                                uid: String(i), name: f.name, status: 'done', originFileObj: f,
                                            }))}
                                        >
                                            <p className="ant-upload-drag-icon"><InboxOutlined /></p>
                                            <p className="ant-upload-text" style={{ fontSize: 14 }}>
                                                {t('click_or_drag_file', { defaultValue: 'Fayl tanlang yoki bu yerga tashlang' })}
                                            </p>
                                            <p className="ant-upload-hint">{t('access_file_types')}: jpg, jpeg, png</p>
                                        </Upload.Dragger>
                                    </Form.Item>
                                </Col>

                                <Col className="main_col" lg={8} xs={24} sm={24} md={24}>
                                    <Form.Item name="lang" label={t('lang_analyse')} rules={[{ required: true, message: t('field_required') }]}>
                                        <Select
                                            style={{ width: '100%' }}
                                            value={state.lang}
                                            defaultValue={state.lang}
                                            onChange={(value) => dispatch({ type: 'SET_FIELD', field: 'lang', value })}
                                            options={[
                                                { value: 'uz', label: t('uzbek') },
                                                { value: 'ru', label: t('russian') },
                                                { value: 'en', label: t('english') },
                                            ]}
                                        />
                                    </Form.Item>
                                </Col>

                                <Col className="main_col" lg={8} xs={24} sm={24} md={24}>
                                    <Form.Item
                                        name="magnification"
                                        label={t('magnification')}
                                        rules={[{ required: true, message: t('field_required') }]}
                                    >
                                        <Select
                                            style={{ width: '100%' }}
                                            options={[
                                                { value: '4x', label: '4x' },
                                                { value: '10x', label: '10x' },
                                                { value: '40x', label: '40x' },
                                                { value: '100x', label: '100x' },
                                                { value: '400x', label: '400x' },
                                                { value: '1000x', label: '1000x' },
                                            ]}
                                        />
                                    </Form.Item>
                                </Col>
                                <Col className="main_col" lg={8} xs={24} sm={24} md={24}>
                                    <Form.Item
                                        name="analysis_date"
                                        label={t('analysis_date')}
                                        rules={[{ required: true, message: t('enter_analysis_date', { defaultValue: '' }) }]}
                                    >
                                        {/* Tug'ma `<input type="date">` brauzer tiliga bo'ysunardi
                                            (o'zbek interfeysda ruscha `дд.мм.гггг`) va har bir brauzerda
                                            boshqacha ko'rinardi. */}
                                        <DateField
                                            value={analysisDateValue}
                                            onChange={(value) => {
                                                setAnalysisDateValue(value || '');
                                                dispatch({
                                                    type: 'SET_FIELD',
                                                    field: 'analysis_date',
                                                    value: value ? new Date(`${value}T00:00:00`).toISOString() : null,
                                                });
                                            }}
                                        />
                                    </Form.Item>
                                </Col>

                                <DoctorSelectSection
                                    doctorDatas={doctorDatas}
                                    positionDatas={positionDatas}
                                    selectedDoctors={selectedDoctors}
                                    onChangeDoctors={onChangeDoctors}
                                    filterByPosition={filterByPosition}
                                />

                                <Col lg={9} xs={24} sm={24} md={24} />
                                <Col lg={6} xs={24} sm={24} md={24}>
                                    {canSubmit && state.showBtn && (
                                        <Button
                                            onClick={handleSubmit}
                                            loading={state.loading3}
                                            htmlType="button"
                                            className="btn_form"
                                        >
                                            {t('check')}
                                        </Button>
                                    )}
                                </Col>
                                <Col lg={9} xs={24} sm={24} md={24} />
                            </Row>
                        </Form>
                    </div>
                </div>
            )}

            {/* AI natijasi */}
            {(state.result != null || state.loading3 || state.error) && (
                <div className="main_card">
                    <h1>{t('ai_result')}</h1>
                    <div className="main_card_content">
                        {state.loading3 ? (
                            <div className="mini_loader"><MoonLoader size={50} color="#00B39A" /></div>
                        ) : state.error ? (
                            <Alert
                                message={t('api_error')}
                                description={state.error}
                                type="error"
                                showIcon
                                style={{ marginBottom: 16 }}
                            />
                        ) : (
                            <>
                                <ParasitologyResult result={state.result} image={state.image} />
                                <br />
                                <Row>
                                    <Col lg={9} xs={24} sm={24} md={24} />
                                    <Col lg={6} xs={24} sm={24} md={24}>
                                        <Button
                                            onClick={retryAnalyse}
                                            htmlType="button"
                                            className="btn_form"
                                        >
                                            {t('retry_parasitology_analyse')}
                                        </Button>
                                    </Col>
                                    <Col lg={9} xs={24} sm={24} md={24} />
                                </Row>
                            </>
                        )}
                        <br />
                    </div>
                </div>
            )}

            {/* Oldingi tahlillar */}
            {state.oldAnalyses.map((item) => (
                <ParasitologyOldResult key={item.id} data={item} />
            ))}

            {state.page <= state.totalPage && (
                <Button
                    onClick={() => getOldAnalyses(patcient.id)}
                    loading={state.oldLoading}
                    htmlType="button"
                    className="btn_form mini_btn_main"
                >
                    {t('get_other_results')}
                </Button>
            )}
            <br /><br /><br />
        </div>
    );
}
