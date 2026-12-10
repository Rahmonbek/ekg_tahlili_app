using EkgAnalyzerApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EkgAnalyzerApi.Controllers;

/// <summary>
/// Landingdagi «EKG ni sinab ko'ring» — loginsiz EKG rasm tahlili.
///
///  * Hech narsa saqlanmaydi: Python `/api/demo/ecg-analyze` faylni diskka,
///    tahlilni bazaga yozmaydi; natija shu so'rovning javobida qaytadi.
///  * Bemor ma'lumoti so'ralmaydi, AI ga ham yuborilmaydi.
///  * Python ga foydalanuvchi tokeni yo'q — ichki xizmat tokeni bilan.
///
/// Har bir so'rov pullik AI chaqiruvi (gpt-5.6-sol), shuning uchun himoya:
/// IP bo'yicha limit (`ecg-demo`), butun platforma bo'yicha kunlik limit,
/// bir vaqtda ishlayotgan demolar soni va reCAPTCHA v3.
///
/// Sozlamalar `EcgDemo:*`: `Enabled` (true), `DailyLimit` (100),
/// `MaxConcurrent` (3), `PerIpPerHour` (5, Program.cs da), `RequireRecaptcha` (true).
/// </summary>
[ApiController]
[Route("api/demo/ecg")]
[AllowAnonymous]
public class EcgDemoController : ControllerBase
{
    /// <summary>EKG rasmi uchun yetarli; Python `MAX_FILE_SIZE` (25 MB) dan kichik.</summary>
    private const long MaxUploadBytes = 15 * 1024 * 1024;

    private static readonly object CounterLock = new();
    private static DateOnly _counterDay;
    private static int _counterUsed;
    private static SemaphoreSlim? _concurrency;
    private static int _concurrencySize;

    private readonly PythonApiProxyService _proxy;
    private readonly TokenService _tokens;
    private readonly ReCaptchaVerifier _recaptcha;
    private readonly IConfiguration _configuration;
    private readonly ILogger<EcgDemoController> _logger;

    public EcgDemoController(
        PythonApiProxyService proxy,
        TokenService tokens,
        ReCaptchaVerifier recaptcha,
        IConfiguration configuration,
        ILogger<EcgDemoController> logger)
    {
        _proxy = proxy;
        _tokens = tokens;
        _recaptcha = recaptcha;
        _configuration = configuration;
        _logger = logger;
    }

    /// <summary>
    /// POST api/demo/ecg/analyze — multipart: `file` (JPG/PNG), `lang`, `recaptcha_token`.
    /// Javob: `{ result }` (AI javobi platformadagi EKG bilan bir xil formatda)
    /// yoki `{ message }` (400/422/429/502/503).
    /// </summary>
    [HttpPost("analyze")]
    [EnableRateLimiting("ecg-demo")]
    [RequestSizeLimit(MaxUploadBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadBytes + 64 * 1024)]
    public async Task<IActionResult> Analyze(CancellationToken ct)
    {
        if (!_configuration.GetValue("EcgDemo:Enabled", true))
            return StatusCode(503, new { message = "Demo tahlil vaqtincha o'chirilgan." });

        if (!Request.HasFormContentType)
            return BadRequest(new { message = "EKG rasmini yuklang." });

        IFormCollection form;
        try
        {
            form = await Request.ReadFormAsync(ct);
        }
        catch (Exception ex) when (AnalysisUploadGuard.IsRequestTooLarge(ex))
        {
            return StatusCode(413, new { message = "Rasm hajmi 15 MB dan oshmasin." });
        }

        var file = form.Files.GetFile("file");
        if (file == null || file.Length == 0)
            return BadRequest(new { message = "EKG rasmini yuklang." });
        if (file.Length > MaxUploadBytes)
            return StatusCode(413, new { message = "Rasm hajmi 15 MB dan oshmasin." });

        if (_configuration.GetValue("EcgDemo:RequireRecaptcha", true))
        {
            if (!_recaptcha.IsConfigured)
            {
                // Kalitsiz ochiq AI endpoint — xarajat himoyasiz qoladi
                _logger.LogError("EKG demo: ReCaptcha:SecretKey sozlanmagan — so'rov rad etildi");
                return StatusCode(503, new { message = "Demo tahlil vaqtincha ishlamayapti." });
            }
            if (!await _recaptcha.VerifyAsync(form["recaptcha_token"].ToString()))
                return StatusCode(403, new { message = "Xavfsizlik tekshiruvidan o'tmadi. Sahifani yangilab, qayta urinib ko'ring." });
        }

        var semaphore = GetConcurrency();
        if (!await semaphore.WaitAsync(0, ct))
            return StatusCode(429, new { message = "Hozir demo band. Bir daqiqadan so'ng qayta urinib ko'ring." });

        try
        {
            if (!TryReserveDaily())
                return StatusCode(429, new { message = "Bugungi demo tahlillar limiti tugadi. Ertaga qayta urinib ko'ring yoki platformada ro'yxatdan o'ting." });

            HttpResponseMessage response;
            try
            {
                // Faqat fayl va til — boshqa forma maydonlari (reCAPTCHA tokeni) Python ga ketmaydi
                using var content = new MultipartFormDataContent();
                var lang = form["lang"].ToString();
                content.Add(new StringContent(lang is "ru" or "en" ? lang : "uz"), "lang");
                var stream = file.OpenReadStream();
                var fileContent = new StreamContent(stream);
                fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(
                    string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType);
                content.Add(fileContent, "file", SafeFileName(file.FileName));

                response = await _proxy.ProxyContentAsync(
                    "/api/demo/ecg-analyze", content, _tokens.GenerateServiceToken("ecg-demo"));
            }
            catch (Exception ex)
            {
                ReleaseDaily();
                _logger.LogError(ex, "EKG demo: AI xizmatiga ulanib bo'lmadi");
                return StatusCode(502, new { message = "AI tahlil xizmati bilan bog'lanib bo'lmadi. Keyinroq urinib ko'ring." });
            }

            // Fayl rad etilgan bo'lsa (tur, sifat) AI chaqirilmagan — limitdan olinmaydi
            if ((int)response.StatusCode == 400) ReleaseDaily();

            return await ProxyHttpResponseMapper.ToContentResultAsync(response);
        }
        finally
        {
            semaphore.Release();
        }
    }

    private static string SafeFileName(string? name)
    {
        var ext = Path.GetExtension(name ?? "").ToLowerInvariant();
        return "ecg_demo" + (ext is ".png" or ".jpg" or ".jpeg" ? ext : ".jpg");
    }

    private SemaphoreSlim GetConcurrency()
    {
        var size = Math.Max(1, _configuration.GetValue("EcgDemo:MaxConcurrent", 3));
        lock (CounterLock)
        {
            if (_concurrency == null || _concurrencySize != size)
            {
                _concurrency = new SemaphoreSlim(size, size);
                _concurrencySize = size;
            }
            return _concurrency;
        }
    }

    /// <summary>
    /// Kunlik limit (Toshkent vaqti bo'yicha). Jarayon xotirasida — qayta ishga
    /// tushganda nolga tushadi; bu xarajatni cheklash uchun yetarli.
    /// </summary>
    private bool TryReserveDaily()
    {
        var limit = _configuration.GetValue("EcgDemo:DailyLimit", 100);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5));
        lock (CounterLock)
        {
            if (_counterDay != today)
            {
                _counterDay = today;
                _counterUsed = 0;
            }
            if (_counterUsed >= limit)
            {
                _logger.LogWarning("EKG demo: kunlik limit ({Limit}) tugadi", limit);
                return false;
            }
            _counterUsed++;
            return true;
        }
    }

    private static void ReleaseDaily()
    {
        lock (CounterLock)
        {
            if (_counterUsed > 0) _counterUsed--;
        }
    }
}
