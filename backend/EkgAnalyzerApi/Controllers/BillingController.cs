using EkgAnalyzerApi.Constants;
using EkgAnalyzerApi.Models;
using EkgAnalyzerApi.Services;
using EkgAnalyzerApi.Services.Billing;
using EkgAnalyzerApi.Services.Click;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace EkgAnalyzerApi.Controllers;

/// <summary>
/// Tariflar va to'lov — klinika tomoni (`/billing` sahifasi, landing).
///
///  * `GET plans` — ochiq (landing sahifadagi tarif kartochkalari).
///  * `GET state` — istalgan klinika xodimi (limit qolgani, bloklanganmi).
///  * Qolganlari — faqat Admin/Direktor: tarif tanlash, balans to'ldirish,
///    to'lovlar tarixi. Klinika har doim tokendan olinadi.
/// </summary>
[ApiController]
[Route("api/billing")]
[Authorize]
public class BillingController : ControllerBase
{
    private readonly BillingService _billing;
    private readonly ClickCheckoutLinkBuilder _checkout;
    private readonly ClickOptions _clickOptions;
    private readonly ICurrentUser _currentUser;
    private readonly ILogger<BillingController> _logger;

    public BillingController(BillingService billing, ClickCheckoutLinkBuilder checkout,
        IOptions<ClickOptions> clickOptions, ICurrentUser currentUser, ILogger<BillingController> logger)
    {
        _billing = billing;
        _checkout = checkout;
        _clickOptions = clickOptions.Value;
        _currentUser = currentUser;
        _logger = logger;
    }

    public class PlanOrderRequest
    {
        public int PlanId { get; set; }
        /// <summary>true — balansdagi pul hisobidan (CLICK siz).</summary>
        public bool FromBalance { get; set; }
    }

    public class TopUpRequest
    {
        public decimal Amount { get; set; }
    }

    private async Task<IActionResult> Run(Func<int, Task<object?>> action)
    {
        var clinicId = await _currentUser.GetClinicIdAsync();
        if (clinicId == null)
            return StatusCode(StatusCodes.Status403Forbidden, new { message = "Klinika aniqlanmadi" });

        try
        {
            return Ok(await action(clinicId.Value) ?? new { ok = true });
        }
        catch (BillingException ex)
        {
            return StatusCode(ex.StatusCode, new { message = ex.Message });
        }
    }

    private static object PlanDto(BillingPlan p) => new
    {
        p.Id, p.Code, p.Name, p.Price, p.AnalysisLimit, p.OveragePrice, p.IsPopular, p.SortOrder,
    };

    /// <summary>
    /// Tariflar ro'yxati — ochiq (landing sahifa).
    ///
    /// "general" cheklovchisi ATAYLAB qo'yilmagan: u bo'linmagan (barcha
    /// mijozlar uchun bitta chelak) va konsultatsiya endpointlari bilan
    /// umumiy — landing tashrifi ularning limitini yeb qo'yardi. Buning
    /// o'rniga javob brauzerda 5 daqiqa keshlanadi.
    /// </summary>
    [HttpGet("plans")]
    [AllowAnonymous]
    [ResponseCache(Duration = 300, Location = ResponseCacheLocation.Any)]
    public async Task<IActionResult> Plans(CancellationToken ct)
    {
        var plans = await _billing.GetPlansAsync(true, ct);
        return Ok(plans.Select(PlanDto));
    }

    /// <summary>Joriy holat: tarif, sarf, balans, tahlil yuborish mumkinmi.</summary>
    [HttpGet("state")]
    public Task<IActionResult> State(CancellationToken ct) =>
        Run(async clinicId => await _billing.GetStateAsync(clinicId, ct));

    /// <summary>To'lov sahifasi uchun hammasi bitta so'rovda.</summary>
    [HttpGet("overview")]
    [Authorize(Policy = RoleConstants.PolicyClinicManager)]
    public Task<IActionResult> Overview(CancellationToken ct) => Run(async clinicId =>
    {
        var state = await _billing.GetStateAsync(clinicId, ct);
        var plans = await _billing.GetPlansAsync(true, ct);
        return new
        {
            state,
            plans = plans.Select(PlanDto),
            usageByType = await _billing.GetUsageByTypeAsync(clinicId, state.SubscriptionId, ct),
            subscriptions = await _billing.GetSubscriptionsAsync(clinicId, 12, ct),
            clickAvailable = _checkout.IsConfigured,
            minTopUp = _billing.Options.MinTopUp,
            maxTopUp = _billing.Options.MaxTopUp,
        };
    });

    /// <summary>Tarif narxi: chegirma va to'lanadigan summa.</summary>
    [HttpGet("quote")]
    [Authorize(Policy = RoleConstants.PolicyClinicManager)]
    public Task<IActionResult> Quote([FromQuery] int planId, CancellationToken ct) =>
        Run(async clinicId => await _billing.QuoteAsync(clinicId, planId, ct));

    /// <summary>
    /// Tarifni yoqish: balansdan (darhol) yoki CLICK orqali (to'lov havolasi
    /// qaytadi; tarif CLICK `Complete` kelgach yoqiladi).
    /// </summary>
    [HttpPost("orders/plan")]
    [Authorize(Policy = RoleConstants.PolicyClinicManager)]
    public Task<IActionResult> OrderPlan([FromBody] PlanOrderRequest request, CancellationToken ct) =>
        Run(async clinicId =>
        {
            if (request.FromBalance)
            {
                var sub = await _billing.PayPlanFromBalanceAsync(clinicId, _currentUser.UserId, request.PlanId, ct);
                return new { activated = true, subscriptionId = sub.Id };
            }

            EnsureClick();
            var order = await _billing.CreatePlanOrderAsync(clinicId, _currentUser.UserId, request.PlanId, ct);
            return OrderResponse(order);
        });

    /// <summary>Balansni (kreditni) CLICK orqali to'ldirish.</summary>
    [HttpPost("orders/topup")]
    [Authorize(Policy = RoleConstants.PolicyClinicManager)]
    public Task<IActionResult> OrderTopUp([FromBody] TopUpRequest request, CancellationToken ct) =>
        Run(async clinicId =>
        {
            EnsureClick();
            var order = await _billing.CreateTopUpOrderAsync(clinicId, _currentUser.UserId, request.Amount, ct);
            return OrderResponse(order);
        });

    /// <summary>Buyurtma holati — CLICK dan qaytgach sahifa shuni so'raydi.</summary>
    [HttpGet("orders/{id:long}")]
    [Authorize(Policy = RoleConstants.PolicyClinicManager)]
    public Task<IActionResult> Order(long id, CancellationToken ct) => Run(async clinicId =>
    {
        var order = await _billing.GetOrderAsync(clinicId, id, ct)
            ?? throw new BillingException("Buyurtma topilmadi", StatusCodes.Status404NotFound);
        return new { order.Id, order.Kind, order.Amount, order.Status, order.PaidAt, order.ExpiresAt };
    });

    [HttpGet("transactions")]
    [Authorize(Policy = RoleConstants.PolicyClinicManager)]
    public Task<IActionResult> Transactions([FromQuery] int page = 1, [FromQuery] int pageSize = 10,
        CancellationToken ct = default) =>
        Run(async clinicId => await _billing.GetTransactionsAsync(clinicId, page, pageSize, ct));

    private void EnsureClick()
    {
        if (!_checkout.IsConfigured)
        {
            throw new BillingException(
                "Onlayn to'lov hozircha ulanmagan. Platforma administratoriga murojaat qiling.",
                StatusCodes.Status503ServiceUnavailable);
        }
    }

    private object OrderResponse(BillingOrder order)
    {
        var payUrl = _checkout.Build(order.Id, order.Amount, ReturnUrl(order.Id));
        _logger.LogInformation("Billing: buyurtma {OrderId} yaratildi ({Kind}, {Amount} so'm), klinika {ClinicId}",
            order.Id, order.Kind, order.Amount, order.ClinicId);
        return new { orderId = order.Id, amount = order.Amount, order.Discount, order.ExpiresAt, payUrl };
    }

    /// <summary>
    /// To'lovdan keyin qaytish manzili: sozlamadagi `Click:ReturnUrl`, bo'lmasa
    /// so'rov kelgan sayt (`Origin`). Buyurtma raqami `?order=` da.
    /// </summary>
    private string? ReturnUrl(long orderId)
    {
        var baseUrl = _clickOptions.ReturnUrl;
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            var origin = Request.Headers.Origin.ToString();
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                return null;
            }

            baseUrl = $"{uri.GetLeftPart(UriPartial.Authority)}/billing";
        }

        var separator = baseUrl.Contains('?') ? '&' : '?';
        return $"{baseUrl.Trim()}{separator}order={orderId}";
    }
}
