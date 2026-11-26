using EkgAnalyzerApi.Constants;
using EkgAnalyzerApi.Services;
using EkgAnalyzerApi.Services.Billing;
using EkgAnalyzerApi.Services.Click;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace EkgAnalyzerApi.Controllers;

/// <summary>
/// SuperAdmin: tariflar va klinikalarning to'lov holati (`/sa/billing`).
/// Bank o'tkazmasi bilan to'lagan klinikaga tarif shu yerdan qo'lda yoqiladi,
/// balans tuzatiladi, pilot/hamkor klinika to'lovdan ozod qilinadi.
/// Har bir yozuvchi so'rov `AuditMiddleware` orqali jurnalga tushadi.
/// </summary>
[ApiController]
[Route("api/superadmin/billing")]
[Authorize(Policy = RoleConstants.PolicySuperAdmin)]
public class SuperAdminBillingController : ControllerBase
{
    private readonly BillingService _billing;
    private readonly ICurrentUser _currentUser;
    private readonly ClickOptions _clickOptions;

    public SuperAdminBillingController(BillingService billing, ICurrentUser currentUser,
        IOptions<ClickOptions> clickOptions)
    {
        _billing = billing;
        _currentUser = currentUser;
        _clickOptions = clickOptions.Value;
    }

    public class GrantPlanRequest
    {
        public int PlanId { get; set; }
        /// <summary>Davr uzunligi (kun); bo'sh — bir oy.</summary>
        public int? Days { get; set; }
        /// <summary>true — `Limit` tarifnikini almashtiradi (`Limit = null` — cheksiz).</summary>
        public bool CustomLimit { get; set; }
        public int? Limit { get; set; }
        /// <summary>Pul to'langanmi (bank o'tkazmasi) — chegirma hisobi uchun.</summary>
        public bool Paid { get; set; }
        public string? Note { get; set; }
    }

    public class AdjustBalanceRequest
    {
        /// <summary>Ishorali summa (so'm): musbat — qo'shish, manfiy — yechish.</summary>
        public decimal Amount { get; set; }
        public string? Note { get; set; }
    }

    public class PlanUpdateRequest
    {
        public string? Name { get; set; }
        public decimal Price { get; set; }
        public int? AnalysisLimit { get; set; }
        public decimal OveragePrice { get; set; }
        public bool IsPopular { get; set; }
        public bool IsActive { get; set; } = true;
    }

    private async Task<IActionResult> Run(Func<Task<object?>> action)
    {
        try
        {
            return Ok(await action() ?? new { ok = true });
        }
        catch (BillingException ex)
        {
            return StatusCode(ex.StatusCode, new { message = ex.Message });
        }
    }

    [HttpGet("clinics")]
    public Task<IActionResult> Clinics([FromQuery] string? search, CancellationToken ct) =>
        Run(async () => await _billing.AdminListClinicsAsync(search, ct));

    /// <summary>Bitta klinika: holat, obunalar tarixi, balans harakatlari.</summary>
    [HttpGet("clinics/{clinicId:int}")]
    public Task<IActionResult> Clinic(int clinicId, CancellationToken ct) => Run(async () => new
    {
        state = await _billing.GetStateAsync(clinicId, ct, startTrial: false),
        subscriptions = await _billing.GetSubscriptionsAsync(clinicId, 24, ct),
        transactions = await _billing.GetTransactionsAsync(clinicId, 1, 50, ct),
    });

    [HttpPost("clinics/{clinicId:int}/grant-plan")]
    public Task<IActionResult> GrantPlan(int clinicId, [FromBody] GrantPlanRequest request, CancellationToken ct) =>
        Run(async () =>
        {
            var sub = await _billing.AdminGrantPlanAsync(clinicId, request.PlanId, request.Days, request.Limit,
                request.CustomLimit, request.Paid, request.Note, _currentUser.UserId, ct);
            return new { subscriptionId = sub.Id, sub.PeriodEnd };
        });

    [HttpPost("clinics/{clinicId:int}/cancel-plan")]
    public Task<IActionResult> CancelPlan(int clinicId, CancellationToken ct) => Run(async () =>
    {
        await _billing.AdminCancelSubscriptionAsync(clinicId, ct);
        return null;
    });

    [HttpPost("clinics/{clinicId:int}/adjust-balance")]
    public Task<IActionResult> AdjustBalance(int clinicId, [FromBody] AdjustBalanceRequest request,
        CancellationToken ct) => Run(async () =>
    {
        var balance = await _billing.AdminAdjustBalanceAsync(clinicId, request.Amount, request.Note,
            _currentUser.UserId, ct);
        return new { balance };
    });

    [HttpPatch("clinics/{clinicId:int}/exempt")]
    public Task<IActionResult> SetExempt(int clinicId, [FromQuery] bool isExempt, CancellationToken ct) =>
        Run(async () =>
        {
            await _billing.AdminSetExemptAsync(clinicId, isExempt, ct);
            return null;
        });

    /// <summary>Barcha tariflar (sotuvdan olinganlari ham) + sozlamalar holati.</summary>
    [HttpGet("plans")]
    public Task<IActionResult> Plans(CancellationToken ct) => Run(async () => new
    {
        plans = await _billing.GetPlansAsync(false, ct),
        settings = new
        {
            enforced = _billing.Options.Enforced,
            trialDays = _billing.Options.TrialDays,
            trialAnalyses = _billing.Options.TrialAnalyses,
            // Kalitlar kiritilganmi (himoyadan qat'i nazar) va to'lov qabul qilinadimi
            clickConfigured = _clickOptions.IsConfigured && !string.IsNullOrWhiteSpace(_clickOptions.MerchantId),
            clickSecured = _clickOptions.AcceptsPayments,
        },
    });

    [HttpPut("plans/{id:int}")]
    public Task<IActionResult> UpdatePlan(int id, [FromBody] PlanUpdateRequest request, CancellationToken ct) =>
        Run(async () => await _billing.AdminUpdatePlanAsync(id, request.Name, request.Price,
            request.AnalysisLimit, request.OveragePrice, request.IsPopular, request.IsActive, ct));
}
