using EkgAnalyzerApi.Constants;
using EkgAnalyzerApi.Data;
using EkgAnalyzerApi.DTOs;
using EkgAnalyzerApi.Models;
using EkgAnalyzerApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

[ApiController]
[Route("api/ecg-analyses")]
[Authorize]
public class ECGAnalyseController : ControllerBase
{
    private readonly MedDataDB _context;
    private readonly ECGAnalyseService _ecgService;
    private readonly PythonApiProxyService _proxyService;
    private readonly AnalysisProgressTracker _progressTracker;
    private readonly ICurrentUser _currentUser;
    private readonly ILogger<ECGAnalyseController> _logger;

    public ECGAnalyseController(MedDataDB context, ECGAnalyseService ecgService, PythonApiProxyService proxyService, AnalysisProgressTracker progressTracker, ICurrentUser currentUser, ILogger<ECGAnalyseController> logger)
    {
        _context = context;
        _ecgService = ecgService;
        _proxyService = proxyService;
        _progressTracker = progressTracker;
        _currentUser = currentUser;
        _logger = logger;
    }


    /// <summary>
    /// Klinikaga tegishli barcha ECG tahlillari (id DESC, pagination, search, status filter)
    /// GET api/ecg-analyses/get-by-clinic?page=1&pageSize=10&search=Ali&status=2
    /// </summary>
    [HttpGet("get-by-clinic")]
    [Authorize(Policy = RoleConstants.PolicyClinicManager)]
    public async Task<IActionResult> GetByClinic(
        int page = 1,
        int pageSize = 10,
        string? search = null,
        int? status = null,
        DateTime? dateFrom = null,
        DateTime? dateTo = null,
        int? automaticAnalysisBool = null,
        bool? hasDiagnosis = null)
    {
        var userIdClaim = User.Claims.FirstOrDefault(c => c.Type == ClaimTypes.NameIdentifier);
        if (userIdClaim == null)
            return Unauthorized(new { message = "Token invalid" });

        var userId = int.Parse(userIdClaim.Value);
        var user = await _context.Users
            .FirstOrDefaultAsync(u => u.Id == userId);

        if (user == null || user.ClinicId == null)
            return Unauthorized(new { message = "Klinika aniqlanmadi" });

        var results = await _ecgService.GetECGAnalysesByClinicIdAsync(
            user.ClinicId.Value, page, pageSize, search, status, dateFrom, dateTo, automaticAnalysisBool, hasDiagnosis);

        return Ok(results);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(int id)
    {
        // Klinika izolyatsiyasi: foydalanuvchi faqat o'z klinikasining tahlilini ko'ra oladi
        var clinicId = await _currentUser.GetClinicIdAsync();
        if (clinicId == null) return Unauthorized(new { message = "Klinika aniqlanmadi" });

        var result = await _ecgService.GetECGAnalyseByIdAsync(id, clinicId.Value);
        if (result == null) return NotFound(new { message = "Tahlil topilmadi yoki ruxsat yo'q" });
        return Ok(result);
    }

    [HttpGet("get-ecg-analyses-by-patcient-id")]
    public async Task<IActionResult> GetECGAnalysesByPatientId(int id, int page = 1)
    {
        var userIdClaim = User.Claims.FirstOrDefault(c => c.Type == ClaimTypes.NameIdentifier);
        if (userIdClaim == null)
            return Unauthorized(new { message = "Token invalid" });

        var results = await _ecgService.GetECGAnalysesByPatientIdAsync(id, page, 5);

        return Ok(results);
    }

    // ── Shifokor bo'yicha endpointlar ─────────────────────────────────────────

    [HttpGet("get-by-doctor")]
    [Authorize(Policy = RoleConstants.PolicyDoctorOnly)]
    public async Task<IActionResult> GetByDoctor(
        int page = 1, int pageSize = 10,
        string? search = null, int? status = null,
        DateTime? dateFrom = null, DateTime? dateTo = null,
        int? automaticAnalysisBool = null,
        bool? hasDiagnosis = null)
    {
        var userIdClaim = User.Claims.FirstOrDefault(c => c.Type == ClaimTypes.NameIdentifier);
        if (userIdClaim == null) return Unauthorized(new { message = "Token invalid" });

        var userId = int.Parse(userIdClaim.Value);
        var doctor = await _context.Doctors.FirstOrDefaultAsync(d => d.UserId == userId);
        if (doctor == null) return NotFound(new { message = "Shifokor topilmadi" });

        var results = await _ecgService.GetECGAnalysesByDoctorAsync(
            doctor.Id, page, pageSize, search, status, dateFrom, dateTo, automaticAnalysisBool, hasDiagnosis);
        return Ok(results);
    }

    [HttpGet("unviewed-count")]
    [Authorize(Policy = RoleConstants.PolicyDoctorOnly)]
    public async Task<IActionResult> GetUnviewedCount()
    {
        var userIdClaim = User.Claims.FirstOrDefault(c => c.Type == ClaimTypes.NameIdentifier);
        if (userIdClaim == null) return Unauthorized(new { message = "Token invalid" });

        var userId = int.Parse(userIdClaim.Value);
        var doctor = await _context.Doctors.FirstOrDefaultAsync(d => d.UserId == userId);
        if (doctor == null) return Ok(new { count = 0 });

        var count = await _ecgService.GetUnviewedECGCountByDoctorAsync(doctor.Id);
        return Ok(new { count });
    }

    [HttpPut("mark-viewed")]
    [Authorize(Policy = RoleConstants.PolicyDoctorOnly)]
    public async Task<IActionResult> MarkViewed()
    {
        var userIdClaim = User.Claims.FirstOrDefault(c => c.Type == ClaimTypes.NameIdentifier);
        if (userIdClaim == null) return Unauthorized(new { message = "Token invalid" });

        var userId = int.Parse(userIdClaim.Value);
        var doctor = await _context.Doctors.FirstOrDefaultAsync(d => d.UserId == userId);
        if (doctor == null) return NotFound(new { message = "Shifokor topilmadi" });

        await _ecgService.MarkECGViewedByDoctorAsync(doctor.Id);
        return Ok(new { success = true });
    }

    // ── Hamshira bo'yicha endpointlar ─────────────────────────────────────────

    [HttpGet("get-by-nurse")]
    [Authorize(Policy = RoleConstants.PolicyNurseOnly)]
    public async Task<IActionResult> GetByNurse(
        int page = 1, int pageSize = 10,
        string? search = null, int? status = null,
        DateTime? dateFrom = null, DateTime? dateTo = null,
        int? automaticAnalysisBool = null,
        bool? hasDiagnosis = null)
    {
        var userIdClaim = User.Claims.FirstOrDefault(c => c.Type == ClaimTypes.NameIdentifier);
        if (userIdClaim == null) return Unauthorized(new { message = "Token invalid" });

        var userId = int.Parse(userIdClaim.Value);
        var doctor = await _context.Doctors.FirstOrDefaultAsync(d => d.UserId == userId);
        if (doctor == null) return NotFound(new { message = "Hamshira topilmadi" });

        var results = await _ecgService.GetECGAnalysesByNurseAsync(
            doctor.Id, page, pageSize, search, status, dateFrom, dateTo, automaticAnalysisBool, hasDiagnosis);
        return Ok(results);
    }

    /// <summary>
    /// EKG faylni tahlil qilish (Python API ga proxy)
    /// POST api/ecg-analyses/analyze
    /// </summary>
    [HttpPost("analyze")]
    [EnableRateLimiting("ai-analysis")]
    public async Task<IActionResult> Analyze()
    {
        var token = Request.Headers["Authorization"].ToString().Replace("Bearer ", "");

        // Klinika va yaratuvchi shifokor — formadan emas, JWT egasidan (L-03)
        var identity = await AnalysisUploadGuard.GetIdentityOverridesAsync(_currentUser);
        if (identity == null) return AnalysisUploadGuard.IdentityForbidden();

        // Tarif limiti yoki kredit: tugagan bo'lsa 402 (band qilingan birlik tahlil
        // yaratilmasa `billingScope` yopilganda qaytariladi)
        var billing = await AnalysisUploadGuard.BeginBillingAsync(HttpContext, "ecg");
        if (billing.Blocked != null) return billing.Blocked;
        await using var billingScope = billing.Scope;

        try
        {
            var response = await _proxyService.ProxyMultipartAsync("/api/analyze", Request, token, identity);
            var result = await ProxyHttpResponseMapper.ToContentResultAsync(response);
            if (response.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(result.Content))
                TrackAnalysisProgress(result.Content, "ecg", "ecg_id");
            billingScope.Confirm(response.IsSuccessStatusCode ? ExtractInt(result.Content ?? "", "ecg_id") : null);
            return result;
        }
        catch (Exception ex) when (AnalysisUploadGuard.IsRequestTooLarge(ex))
        {
            _logger.LogWarning(ex, "EKG analyze: so'rov hajmi chegaradan oshdi");
            return AnalysisUploadGuard.TooLarge();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "EKG analyze: AI xizmatiga proksi bajarilmadi");
            return StatusCode(502, new { message = "AI tahlil xizmati bilan bog'lanib bo'lmadi" });
        }
    }

    /// <summary>
    /// EKG faylni faqat saqlash (AI tahlilsiz)
    /// POST api/ecg-analyses/analyze-save
    /// </summary>
    [HttpPost("analyze-save")]
    [EnableRateLimiting("ai-analysis")]
    public async Task<IActionResult> AnalyzeSave()
    {
        var token = Request.Headers["Authorization"].ToString().Replace("Bearer ", "");

        // Klinika va yaratuvchi shifokor — formadan emas, JWT egasidan (L-03)
        var identity = await AnalysisUploadGuard.GetIdentityOverridesAsync(_currentUser);
        if (identity == null) return AnalysisUploadGuard.IdentityForbidden();

        try
        {
            var response = await _proxyService.ProxyMultipartAsync("/api/analyze-save", Request, token, identity);
            return await ProxyHttpResponseMapper.ToContentResultAsync(response);
        }
        catch (Exception ex) when (AnalysisUploadGuard.IsRequestTooLarge(ex))
        {
            _logger.LogWarning(ex, "EKG analyze-save: so'rov hajmi chegaradan oshdi");
            return AnalysisUploadGuard.TooLarge();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "EKG analyze-save: AI xizmatiga proksi bajarilmadi");
            return StatusCode(502, new { message = "AI tahlil xizmati bilan bog'lanib bo'lmadi" });
        }
    }

    /// <summary>
    /// Saqlangan EKG ni qayta AI ga yuborish (E3 stsenariy)
    /// POST api/ecg-analyses/send-to-ai
    /// </summary>
    [HttpPost("send-to-ai")]
    [EnableRateLimiting("ai-analysis")]
    public async Task<IActionResult> SendToAi()
    {
        // Klinika izolyatsiyasi: ilgari boshqa klinikaning tahlilini qayta AI'ga
        // yuborib, natijasini olish va mavjud xulosani qayta yozish mumkin edi.
        if (!int.TryParse(Request.Form["id"].ToString(), out var analysisId))
            return BadRequest(new { message = "id ko'rsatilmagan" });

        var clinicId = await _currentUser.GetClinicIdAsync();
        if (clinicId == null) return Unauthorized(new { message = "Klinika aniqlanmadi" });

        var belongsToClinic = await _context.ECGAnalyse
            .AnyAsync(a => a.Id == analysisId && a.ClinicId == clinicId);
        if (!belongsToClinic)
            return NotFound(new { message = "Tahlil topilmadi yoki ruxsat yo'q" });

        var token = Request.Headers["Authorization"].ToString().Replace("Bearer ", "");
        // Qayta AI ga yuborish: FAQAT xato bilan tugagan (-1) va avval hisoblangan
        // tahlil uchun bepul; aks holda yangi birlik (limit yoki kredit, bo'lmasa 402)
        var isFailed = await _context.ECGAnalyse.AnyAsync(a => a.Id == analysisId && a.Status == -1);
        var billing = await AnalysisUploadGuard.BeginBillingAsync(HttpContext, "ecg", analysisId, isFailed);
        if (billing.Blocked != null) return billing.Blocked;
        await using var billingScope = billing.Scope;

        try
        {
            var response = await _proxyService.ProxyMultipartAsync("/api/analyze-retry", Request, token);
            var result = await ProxyHttpResponseMapper.ToContentResultAsync(response);
            if (response.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(result.Content))
                TrackAnalysisProgress(result.Content, "ecg", "ecg_id");
            if (response.IsSuccessStatusCode) billingScope.Confirm(analysisId);
            return result;
        }
        catch (Exception ex)
        {
            AnalysisUploadGuard.KeepUnitOnTimeout(ex, billingScope, analysisId);
            _logger.LogError(ex, "EKG send-to-ai: AI xizmatiga proksi bajarilmadi, id={Id}", analysisId);
            return StatusCode(502, new { message = "AI tahlil xizmati bilan bog'lanib bo'lmadi" });
        }
    }

    private void TrackAnalysisProgress(string content, string type, string idKey)
    {
        if (!TryGetUserId(out var userId)) return;
        var analysisId = ExtractInt(content, idKey);
        if (analysisId.HasValue)
            _progressTracker.Track(userId, type, analysisId.Value);
    }

    private bool TryGetUserId(out int userId)
    {
        userId = 0;
        var claim = User.Claims.FirstOrDefault(c => c.Type == ClaimTypes.NameIdentifier)?.Value;
        return int.TryParse(claim, out userId);
    }

    private int? ExtractInt(string json, string key)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(key, out var prop) && prop.TryGetInt32(out var value)
                ? value
                : null;
        }
        catch (JsonException ex)
        {
            // Faqat progress kuzatuvi uchun ID olinmaydi — tahlilning o'zi ishlayveradi
            _logger.LogWarning(ex, "Python javobidan {Key} ni o'qib bo'lmadi", key);
            return null;
        }
    }

    /// <summary>
    /// Noto'g'ri yuklangan faylni almashtirib, tahlilni qayta ishga tushirish.
    /// POST api/ecg-analyses/replace-file   (multipart: id, file, age, gender, lang)
    /// Yangi tahlil yaratilmaydi — mavjud yozuvning fayli almashtiriladi.
    /// </summary>
    [HttpPost("replace-file")]
    [EnableRateLimiting("ai-analysis")]
    public async Task<IActionResult> ReplaceFile()
    {
        var token = Request.Headers["Authorization"].ToString().Replace("Bearer ", "");

        // Forma shu yerda o'qiladi (proksi keyin keshdan oladi): hajm
        // chegarasidan oshsa aniq 413 qaytsin, chalg'ituvchi 502 emas (L-21)
        IFormCollection form;
        try
        {
            form = await Request.ReadFormAsync();
        }
        catch (Exception ex) when (AnalysisUploadGuard.IsRequestTooLarge(ex))
        {
            _logger.LogWarning(ex, "EKG replace-file: so'rov hajmi chegaradan oshdi");
            return AnalysisUploadGuard.TooLarge();
        }

        // Klinika izolyatsiyasi: faqat o'z klinikasining tahlilini almashtirish mumkin
        if (!int.TryParse(form["id"].ToString(), out var analysisId))
            return BadRequest(new { message = "id ko'rsatilmagan" });

        var userIdClaim = User.Claims.FirstOrDefault(c => c.Type == ClaimTypes.NameIdentifier);
        if (userIdClaim == null) return Unauthorized(new { message = "Token invalid" });

        var userId = int.Parse(userIdClaim.Value);
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId);
        if (user?.ClinicId == null) return Unauthorized(new { message = "Klinika aniqlanmadi" });

        var belongsToClinic = await _context.ECGAnalyse
            .AnyAsync(a => a.Id == analysisId && a.ClinicId == user.ClinicId);
        if (!belongsToClinic)
            return NotFound(new { message = "Tahlil topilmadi yoki ruxsat yo'q" });

        // Qayta AI ga yuborish: FAQAT xato bilan tugagan (-1) va avval hisoblangan
        // tahlil uchun bepul; aks holda yangi birlik (limit yoki kredit, bo'lmasa 402)
        var isFailed = await _context.ECGAnalyse.AnyAsync(a => a.Id == analysisId && a.Status == -1);
        var billing = await AnalysisUploadGuard.BeginBillingAsync(HttpContext, "ecg", analysisId, isFailed);
        if (billing.Blocked != null) return billing.Blocked;
        await using var billingScope = billing.Scope;

        try
        {
            var response = await _proxyService.ProxyMultipartAsync("/api/analyze-replace-file", Request, token);
            var result = await ProxyHttpResponseMapper.ToContentResultAsync(response);
            if (response.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(result.Content))
                TrackAnalysisProgress(result.Content, "ecg", "ecg_id");
            if (response.IsSuccessStatusCode) billingScope.Confirm(analysisId);
            return result;
        }
        catch (Exception ex) when (AnalysisUploadGuard.IsRequestTooLarge(ex))
        {
            _logger.LogWarning(ex, "EKG replace-file: so'rov hajmi chegaradan oshdi, id={Id}", analysisId);
            return AnalysisUploadGuard.TooLarge();
        }
        catch (Exception ex)
        {
            AnalysisUploadGuard.KeepUnitOnTimeout(ex, billingScope, analysisId);
            _logger.LogError(ex, "EKG replace-file: AI xizmatiga proksi bajarilmadi, id={Id}", analysisId);
            return StatusCode(502, new { message = "AI tahlil xizmati bilan bog'lanib bo'lmadi" });
        }
    }

}
