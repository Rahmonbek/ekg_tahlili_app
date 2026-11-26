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
using Microsoft.AspNetCore.RateLimiting;

[ApiController]
[Route("api/lab-analyses")]
[Authorize]
public class LabAnalyseController : ControllerBase
{
    /// <summary>Laboratoriya yuklash so'rovining eng katta hajmi (60 MB).</summary>
    private const long LabUploadLimitBytes = 60L * 1024 * 1024;

    private readonly MedDataDB _context;
    private readonly LabAnalyseService _labService;
    private readonly PythonApiProxyService _proxyService;
    private readonly AnalysisProgressTracker _progressTracker;
    private readonly ICurrentUser _currentUser;
    private readonly ILogger<LabAnalyseController> _logger;

    public LabAnalyseController(MedDataDB context, LabAnalyseService labService, PythonApiProxyService proxyService, AnalysisProgressTracker progressTracker, ICurrentUser currentUser, ILogger<LabAnalyseController> logger)
    {
        _context = context;
        _labService = labService;
        _proxyService = proxyService;
        _progressTracker = progressTracker;
        _currentUser = currentUser;
        _logger = logger;
    }


    [HttpGet("get-lab-analyses-by-patcient-id")]
    public async Task<IActionResult> GetLabAnalysesByPatientId(int id, int page = 1)
    {
        var userIdClaim = User.Claims.FirstOrDefault(c => c.Type == ClaimTypes.NameIdentifier);
        if (userIdClaim == null)
            return Unauthorized(new { message = "Token invalid" });

        var results = await _labService.GetLabAnalysesByPatientIdAsync(id, page, 5);

        return Ok(results);
    }

    /// <summary>
    /// Lab faylni tahlil qilish (Python API ga proxy)
    /// POST api/lab-analyses/analyze
    /// </summary>
    [HttpPost("analyze")]
    [EnableRateLimiting("ai-analysis")]
    // Laboratoriyada bir nechta fayl (10 tagacha, jami 50 MB gacha — Python
    // `lab_analyses_api` da tekshiriladi) yuboriladi. Kestrelning standart
    // 30 MB chegarasi bunga yetmasdi; multipart sarlavhalari uchun zaxira bilan.
    [RequestSizeLimit(LabUploadLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = LabUploadLimitBytes)]
    public async Task<IActionResult> Analyze()
    {
        var token = Request.Headers["Authorization"].ToString().Replace("Bearer ", "");

        // Klinika va yaratuvchi shifokor — formadan emas, JWT egasidan (L-03)
        var identity = await AnalysisUploadGuard.GetIdentityOverridesAsync(_currentUser);
        if (identity == null) return AnalysisUploadGuard.IdentityForbidden();

        // Tarif limiti yoki kredit: tugagan bo'lsa 402 (band qilingan birlik tahlil
        // yaratilmasa `billingScope` yopilganda qaytariladi)
        var billing = await AnalysisUploadGuard.BeginBillingAsync(HttpContext, "lab");
        if (billing.Blocked != null) return billing.Blocked;
        await using var billingScope = billing.Scope;

        try
        {
            var response = await _proxyService.ProxyMultipartAsync("/lab/analyze", Request, token, identity);
            var result = await ProxyHttpResponseMapper.ToContentResultAsync(response);
            if (response.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(result.Content))
                TrackAnalysisProgress(result.Content, "lab", "lab_id");
            billingScope.Confirm(response.IsSuccessStatusCode ? ExtractInt(result.Content ?? "", "lab_id") : null);
            return result;
        }
        catch (Exception ex) when (AnalysisUploadGuard.IsRequestTooLarge(ex))
        {
            _logger.LogWarning(ex, "Lab analyze: so'rov hajmi chegaradan oshdi");
            return AnalysisUploadGuard.TooLarge();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Lab analyze: AI xizmatiga proksi bajarilmadi");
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
    [HttpGet("get-by-clinic")]
    [Authorize(Policy = RoleConstants.PolicyClinicManager)]
    public async Task<IActionResult> GetByClinic(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? search = null,
        [FromQuery] int? status = null,
        [FromQuery] DateTime? dateFrom = null,
        [FromQuery] DateTime? dateTo = null,
        [FromQuery] int? automaticAnalysisBool = null,
        [FromQuery] bool? hasDiagnosis = null)
    {
        var userIdClaim = User.Claims.FirstOrDefault(c => c.Type == ClaimTypes.NameIdentifier);
        if (userIdClaim == null)
            return Unauthorized(new { message = "Token invalid" });

        var userId = int.Parse(userIdClaim.Value);
        var user = await _context.Users
            .FirstOrDefaultAsync(u => u.Id == userId);

        if (user == null || user.ClinicId == null)
            return Unauthorized(new { message = "Klinika aniqlanmadi" });

        var results = await _labService.GetLabAnalysesByClinicIdAsync(
            user.ClinicId.Value, page, pageSize, search, status, dateFrom, dateTo, automaticAnalysisBool, hasDiagnosis);

        return Ok(results);
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(int id)
    {
        // Klinika izolyatsiyasi: foydalanuvchi faqat o'z klinikasining tahlilini ko'ra oladi
        var clinicId = await _currentUser.GetClinicIdAsync();
        if (clinicId == null) return Unauthorized(new { message = "Klinika aniqlanmadi" });

        var result = await _labService.GetLabAnalyseByIdAsync(id, clinicId.Value);
        if (result == null) return NotFound(new { message = "Tahlil topilmadi yoki ruxsat yo'q" });
        return Ok(result);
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

        var results = await _labService.GetLabAnalysesByDoctorAsync(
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

        var count = await _labService.GetUnviewedLabCountByDoctorAsync(doctor.Id);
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

        await _labService.MarkLabViewedByDoctorAsync(doctor.Id);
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

        var results = await _labService.GetLabAnalysesByNurseAsync(
            doctor.Id, page, pageSize, search, status, dateFrom, dateTo, automaticAnalysisBool, hasDiagnosis);
        return Ok(results);
    }


    /// <summary>
    /// Noto'g'ri yuklangan faylni almashtirib, tahlilni qayta ishga tushirish.
    /// POST api/lab-analyses/replace-file   (multipart: id, file[1..10], age, gender, lang)
    /// Bir nechta fayl yuborilsa, tahlilning BARCHA fayllari shular bilan almashtiriladi.
    /// Yangi tahlil yaratilmaydi — mavjud yozuvning fayli almashtiriladi.
    /// </summary>
    [HttpPost("replace-file")]
    [EnableRateLimiting("ai-analysis")]
    // Laboratoriyada bir nechta fayl (10 tagacha, jami 50 MB gacha — Python
    // `lab_analyses_api` da tekshiriladi) yuboriladi. Kestrelning standart
    // 30 MB chegarasi bunga yetmasdi; multipart sarlavhalari uchun zaxira bilan.
    [RequestSizeLimit(LabUploadLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = LabUploadLimitBytes)]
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
            _logger.LogWarning(ex, "Lab replace-file: so'rov hajmi chegaradan oshdi");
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

        var belongsToClinic = await _context.LabAnalyse
            .AnyAsync(a => a.Id == analysisId && a.ClinicId == user.ClinicId);
        if (!belongsToClinic)
            return NotFound(new { message = "Tahlil topilmadi yoki ruxsat yo'q" });

        // Qayta AI ga yuborish: FAQAT xato bilan tugagan (-1) va avval hisoblangan
        // tahlil uchun bepul; aks holda yangi birlik (limit yoki kredit, bo'lmasa 402)
        var isFailed = await _context.LabAnalyse.AnyAsync(a => a.Id == analysisId && a.Status == -1);
        var billing = await AnalysisUploadGuard.BeginBillingAsync(HttpContext, "lab", analysisId, isFailed);
        if (billing.Blocked != null) return billing.Blocked;
        await using var billingScope = billing.Scope;

        try
        {
            var response = await _proxyService.ProxyMultipartAsync("/lab/replace-file", Request, token);
            var result = await ProxyHttpResponseMapper.ToContentResultAsync(response);
            if (response.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(result.Content))
                TrackAnalysisProgress(result.Content, "lab", "lab_id");
            if (response.IsSuccessStatusCode) billingScope.Confirm(analysisId);
            return result;
        }
        catch (Exception ex) when (AnalysisUploadGuard.IsRequestTooLarge(ex))
        {
            _logger.LogWarning(ex, "Lab replace-file: so'rov hajmi chegaradan oshdi, id={Id}", analysisId);
            return AnalysisUploadGuard.TooLarge();
        }
        catch (Exception ex)
        {
            AnalysisUploadGuard.KeepUnitOnTimeout(ex, billingScope, analysisId);
            _logger.LogError(ex, "Lab replace-file: AI xizmatiga proksi bajarilmadi, id={Id}", analysisId);
            return StatusCode(502, new { message = "AI tahlil xizmati bilan bog'lanib bo'lmadi" });
        }
    }


    /// <summary>
    /// Xatolik bilan tugagan tahlilni MAVJUD fayl bilan qayta ishga tushiradi.
    /// POST api/lab-analyses/retry   (multipart: id, age, gender, lang)
    ///
    /// Ilgari `status = -1` yozuvida foydalanuvchida hech qanday harakat
    /// imkoniyati yo'q edi — yozuvni o'chirib, bemor va shifokorlarni
    /// qaytadan kiritishdan boshqa yo'l yo'q edi (T-044).
    /// </summary>
    [HttpPost("retry")]
    [EnableRateLimiting("ai-analysis")]
    public async Task<IActionResult> Retry()
    {
        var token = Request.Headers["Authorization"].ToString().Replace("Bearer ", "");

        if (!int.TryParse(Request.Form["id"].ToString(), out var analysisId))
            return BadRequest(new { message = "id ko'rsatilmagan" });

        var clinicId = await _currentUser.GetClinicIdAsync();
        if (clinicId == null) return Unauthorized(new { message = "Klinika aniqlanmadi" });

        var belongsToClinic = await _context.LabAnalyse
            .AnyAsync(a => a.Id == analysisId && a.ClinicId == clinicId);
        if (!belongsToClinic)
            return NotFound(new { message = "Tahlil topilmadi yoki ruxsat yo'q" });

        // Qayta AI ga yuborish: FAQAT xato bilan tugagan (-1) va avval hisoblangan
        // tahlil uchun bepul; aks holda yangi birlik (limit yoki kredit, bo'lmasa 402)
        var isFailed = await _context.LabAnalyse.AnyAsync(a => a.Id == analysisId && a.Status == -1);
        var billing = await AnalysisUploadGuard.BeginBillingAsync(HttpContext, "lab", analysisId, isFailed);
        if (billing.Blocked != null) return billing.Blocked;
        await using var billingScope = billing.Scope;

        try
        {
            var response = await _proxyService.ProxyMultipartAsync("/lab/retry", Request, token);
            var result = await ProxyHttpResponseMapper.ToContentResultAsync(response);
            if (response.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(result.Content))
                TrackAnalysisProgress(result.Content, "lab", "lab_id");
            if (response.IsSuccessStatusCode) billingScope.Confirm(analysisId);
            return result;
        }
        catch (Exception ex)
        {
            AnalysisUploadGuard.KeepUnitOnTimeout(ex, billingScope, analysisId);
            _logger.LogError(ex, "Lab retry: AI xizmatiga proksi bajarilmadi, id={Id}", analysisId);
            return StatusCode(502, new { message = "AI tahlil xizmati bilan bog'lanib bo'lmadi" });
        }
    }

}
