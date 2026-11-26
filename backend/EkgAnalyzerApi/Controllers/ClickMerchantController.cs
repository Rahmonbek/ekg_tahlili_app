using System.Text.Json;
using EkgAnalyzerApi.Services.Click;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace EkgAnalyzerApi.Controllers;

/// <summary>
/// CLICK "Advanced Shop" endpoint'lari. CLICK merchant kabinetida ko'rsatiladi:
///
///   Getinfo  : <c>https://{api}/api/payments/click/getinfo</c>
///   Prepare  : <c>https://{api}/api/payments/click/prepare</c>
///   Complete : <c>https://{api}/api/payments/click/complete</c>
///
/// Kabinet bitta manzilni qabul qilsa — <c>/api/payments/click</c>
/// (so'rovdagi `action` bo'yicha o'zi taqsimlaydi).
///
/// Protokol talablari: faqat POST + JSON; HAR QANDAY holatda HTTP 200 —
/// xato ham JSON tanasida `error`/`error_note` bo'lib qaytadi (4xx/5xx
/// qaytsa CLICK javobni o'qimaydi). JWT yo'q — himoya `sign_string`
/// (`Click:VerifySignature`) va/yoki IP ro'yxati (`Click:AllowedIps`).
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/payments/click")]
public class ClickMerchantController : ControllerBase
{
    private readonly ClickOptions _options;
    private readonly ClickMerchantApiService _merchantApi;
    private readonly ILogger<ClickMerchantController> _logger;

    public ClickMerchantController(IOptions<ClickOptions> options, ClickMerchantApiService merchantApi,
        ILogger<ClickMerchantController> logger)
    {
        _options = options.Value;
        _merchantApi = merchantApi;
        _logger = logger;
    }

    [HttpPost("getinfo")]
    public Task<IActionResult> GetInfo(CancellationToken ct) => HandleAsync(ClickAction.GetInfo, ct);

    [HttpPost("prepare")]
    public Task<IActionResult> Prepare(CancellationToken ct) => HandleAsync(ClickAction.Prepare, ct);

    [HttpPost("complete")]
    public Task<IActionResult> Complete(CancellationToken ct) => HandleAsync(ClickAction.Complete, ct);

    /// <summary>Umumiy manzil — metod so'rovdagi `action` bo'yicha aniqlanadi.</summary>
    [HttpPost]
    public Task<IActionResult> Dispatch(CancellationToken ct) => HandleAsync(null, ct);

    private async Task<IActionResult> HandleAsync(int? expectedAction, CancellationToken ct)
    {
        var remoteIp = ResolveClientIp();
        if (!_options.IsIpAllowed(remoteIp))
        {
            _logger.LogWarning("CLICK: ruxsat etilmagan manzildan so'rov rad etildi ({Ip})", remoteIp);
            return Json(new ClickGetInfoResponse
            {
                Error = ClickError.SignCheckFailed,
                ErrorNote = ClickError.Note(ClickError.SignCheckFailed)
            });
        }

        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync(ct);

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex, "CLICK: so'rov tanasi JSON emas ({Ip})", remoteIp);
            return Json(new ClickGetInfoResponse
            {
                Error = ClickError.BadRequest,
                ErrorNote = ClickError.Note(ClickError.BadRequest)
            });
        }

        using (document)
        {
            var result = await _merchantApi.DispatchAsync(expectedAction, document.RootElement, ct);
            return Json(result);
        }
    }

    /// <summary>
    /// So'rov yuborgan tomonning haqiqiy manzili. Production'da ilova nginx
    /// ortida (`127.0.0.1:5000`), `UseForwardedHeaders` esa ulanmagan —
    /// `RemoteIpAddress` har doim 127.0.0.1 bo'lardi va `Click:AllowedIps`
    /// to'ldirilsa BARCHA to'lovlar rad etilardi.
    ///
    /// `X-Forwarded-For` ga faqat ulanish LOKAL proksidan kelganda ishoniladi
    /// (tashqi mijoz bu sarlavhani o'zi yozib, ruxsat etilgan manzilni
    /// soxtalashtira olmasin) va ro'yxatning OXIRGI qiymati olinadi — uni
    /// nginx o'zi qo'shadi (`$proxy_add_x_forwarded_for`), oldingilari esa
    /// mijoz yuborgan bo'lishi mumkin.
    /// </summary>
    private System.Net.IPAddress? ResolveClientIp()
    {
        var remote = HttpContext.Connection.RemoteIpAddress;
        if (remote == null || !System.Net.IPAddress.IsLoopback(remote)) return remote;

        var forwarded = Request.Headers["X-Forwarded-For"].ToString();
        if (string.IsNullOrWhiteSpace(forwarded)) return remote;

        var last = forwarded.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault();
        return System.Net.IPAddress.TryParse(last, out var parsed) ? parsed : remote;
    }

    private static IActionResult Json(object value) =>
        new JsonResult(value) { StatusCode = StatusCodes.Status200OK };

    /// <summary>CLICK faqat POST yuboradi; kabinetda manzil GET bilan sinalsa tushunarli JSON qaytsin.</summary>
    [HttpGet, HttpPut, HttpDelete, HttpPatch]
    public IActionResult MethodNotAllowed() => Json(new ClickGetInfoResponse
    {
        Error = ClickError.BadRequest,
        ErrorNote = ClickError.Note(ClickError.BadRequest)
    });
}
