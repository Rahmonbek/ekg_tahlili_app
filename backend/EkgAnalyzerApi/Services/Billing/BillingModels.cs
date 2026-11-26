using Microsoft.AspNetCore.Mvc;

namespace EkgAnalyzerApi.Services.Billing;

/// <summary>`appsettings.json` dagi "Billing" bo'limi.</summary>
public class BillingOptions
{
    public const string SectionName = "Billing";

    /// <summary>
    /// To'lov MAJBURIYmi. `false` (standart) — hech kim bloklanmaydi, faqat
    /// faol tarifi bor klinikalarda sarf sanaladi (yumshoq ishga tushirish).
    /// `true` — tarifsiz yoki limiti va krediti tugagan klinika yangi AI tahlil
    /// yubora olmaydi (402). Mavjud natijalarni ko'rish hech qachon bloklanmaydi.
    /// </summary>
    public bool Enforced { get; set; }

    /// <summary>
    /// Sinov davri: hali birorta obunasi bo'lmagan klinikaga birinchi
    /// murojaatda avtomatik beriladi. 0 — sinov davri yo'q.
    /// </summary>
    public int TrialDays { get; set; } = 14;
    public int TrialAnalyses { get; set; } = 50;

    /// <summary>Balansni to'ldirishning eng kichik va eng katta summasi (so'm).</summary>
    public decimal MinTopUp { get; set; } = 10_000;
    public decimal MaxTopUp { get; set; } = 50_000_000;

    /// <summary>
    /// Tarif buyurtmasi qancha vaqt to'lanishi mumkin. Qisqa: unda yuqori
    /// tarifga o'tish chegirmasi muzlatilgan, uzoq tursa eskirib qoladi.
    /// </summary>
    public int PlanOrderTtlMinutes { get; set; } = 120;
    public int TopUpOrderTtlMinutes { get; set; } = 1440;

    /// <summary>Ogohlantirish chegaralari (interfeysdagi sariq banner).</summary>
    public int WarnPercent { get; set; } = 80;
    public int WarnDays { get; set; } = 5;
}

public static class BillingBlock
{
    public const string NoPlan = "BILLING_NO_PLAN";
    public const string Expired = "BILLING_EXPIRED";
    public const string Limit = "BILLING_LIMIT";
}

/// <summary>Yangi AI tahlilga ruxsat yo'q — HTTP 402.</summary>
public sealed class BillingRequiredException : Exception
{
    public string Code { get; }
    public BillingStateDto State { get; }

    public BillingRequiredException(string code, string message, BillingStateDto state) : base(message)
    {
        Code = code;
        State = state;
    }
}

/// <summary>Kutilgan rad javobi (noto'g'ri summa, tarif topilmadi, balans yetmaydi).</summary>
public sealed class BillingException : Exception
{
    public int StatusCode { get; }
    public BillingException(string message, int statusCode = StatusCodes.Status400BadRequest) : base(message)
        => StatusCode = statusCode;
}

/// <summary>Klinikaning joriy tarif holati (interfeys va 402 javobi uchun).</summary>
public class BillingStateDto
{
    /// <summary>To'lov shu klinika uchun majburiymi (global sozlama va «ozod» belgisi).</summary>
    public bool Enforced { get; set; }
    public bool Exempt { get; set; }

    public bool HasPlan { get; set; }
    public long? SubscriptionId { get; set; }
    public int? PlanId { get; set; }
    public string? PlanCode { get; set; }
    public string? PlanName { get; set; }
    public bool IsTrial { get; set; }
    public decimal Price { get; set; }
    /// <summary>Oylik limit; null — cheksiz.</summary>
    public int? Limit { get; set; }
    public int Used { get; set; }
    /// <summary>Limitdan qolgan tahlillar; null — cheksiz.</summary>
    public int? Remaining { get; set; }
    /// <summary>Shu davrda balansdan to'langan (limitdan tashqari) tahlillar.</summary>
    public int OverageCount { get; set; }
    public DateTime? PeriodStart { get; set; }
    public DateTime? PeriodEnd { get; set; }
    public int DaysLeft { get; set; }

    public decimal Balance { get; set; }
    public decimal OveragePrice { get; set; }
    /// <summary>Balans nechta qo'shimcha tahlilga yetadi.</summary>
    public int CreditAnalyses { get; set; }

    public bool CanAnalyze { get; set; }
    /// <summary>null | BILLING_NO_PLAN | BILLING_EXPIRED | BILLING_LIMIT</summary>
    public string? BlockReason { get; set; }
    /// <summary>ok | warning | blocked</summary>
    public string Level { get; set; } = "ok";
}

public class PlanQuoteDto
{
    public int PlanId { get; set; }
    public string PlanName { get; set; } = "";
    public decimal Price { get; set; }
    /// <summary>Yuqori tarifga o'tishda joriy tarifning foydalanilmagan qismi.</summary>
    public decimal Discount { get; set; }
    public decimal Due { get; set; }
    public decimal Balance { get; set; }
    public bool CanPayFromBalance { get; set; }
    /// <summary>Faol tarif bor — yangisi uni DARHOL almashtiradi.</summary>
    public bool ReplacesActive { get; set; }
    /// <summary>Joriy tarifning qolgan limiti/kunlari chegirmasiz yo'qoladi.</summary>
    public bool ForfeitsRemainder { get; set; }
    public string? CurrentPlanName { get; set; }
}

/// <summary>
/// Bitta AI tahlil uchun band qilingan limit/kredit. `Confirm` chaqirilmasa
/// (tahlil yaratilmadi, AI xizmati rad etdi) — `DisposeAsync` uni qaytaradi.
///
///   await using var billing = await _billing.BeginAsync(clinicId, userId, "ecg");
///   ...
///   billing.Confirm(analysisId);   // faqat tahlil haqiqatan yaratilganda
/// </summary>
public sealed class BillingScope : IAsyncDisposable
{
    private readonly BillingService? _service;
    private readonly long? _usageId;
    private int? _analysisId;
    private bool _confirmed;

    internal BillingScope(BillingService? service, long? usageId)
    {
        _service = service;
        _usageId = usageId;
    }

    /// <summary>Hisobga olinmaydigan holat (qayta urinish bepul, klinika yo'q).</summary>
    public static BillingScope None { get; } = new(null, null);

    /// <summary>Tahlil yaratildi. `analysisId == null` — yaratilmagan deb hisoblanadi.</summary>
    public void Confirm(int? analysisId)
    {
        if (analysisId == null) return;
        _analysisId = analysisId;
        _confirmed = true;
    }

    public async ValueTask DisposeAsync()
    {
        if (_service == null || _usageId == null) return;
        if (_confirmed) await _service.ConfirmAsync(_usageId.Value, _analysisId!.Value);
        else await _service.ReleaseAsync(_usageId.Value);
    }
}

public static class BillingGate
{
    /// <summary>402 javobi: kod + xabar + joriy holat (frontend oynani shundan chizadi).</summary>
    public static ObjectResult PaymentRequired(BillingRequiredException ex) =>
        new(new { code = ex.Code, message = ex.Message, billing = ex.State })
        {
            StatusCode = StatusCodes.Status402PaymentRequired
        };
}
