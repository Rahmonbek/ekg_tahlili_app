using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace EkgAnalyzerApi.Models;

// Tariflar va to'lovlar (migratsiya `20261126000000_Billing`).
// Mantiq — `Services/Billing/BillingService.cs`, hujjat — CLAUDE.md «Tariflar va to'lov».

/// <summary>Tarif rejasi. `AnalysisLimit = null` — cheksiz.</summary>
[Table("billing_plans")]
public class BillingPlan
{
    [Key, Column("id")] public int Id { get; set; }
    [Column("code")] public string Code { get; set; } = "";
    [Column("name")] public string Name { get; set; } = "";
    /// <summary>Bir oylik narx (so'm).</summary>
    [Column("price")] public decimal Price { get; set; }
    /// <summary>Oyiga AI tahlillar soni; null — cheksiz.</summary>
    [Column("analysis_limit")] public int? AnalysisLimit { get; set; }
    /// <summary>Limit tugagach har bir tahlil uchun balansdan yechiladigan summa (so'm).</summary>
    [Column("overage_price")] public decimal OveragePrice { get; set; }
    [Column("sort_order")] public int SortOrder { get; set; }
    [Column("is_popular")] public bool IsPopular { get; set; }
    [Column("is_active")] public bool IsActive { get; set; } = true;
    [Column("created_at")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    [Column("updated_at")] public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Klinikaning hisobi: kredit balansi (so'm) va to'lovdan ozod belgisi.</summary>
[Table("clinic_billing_accounts")]
public class ClinicBillingAccount
{
    [Key, Column("clinic_id"), DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int ClinicId { get; set; }
    [Column("balance")] public decimal Balance { get; set; }
    /// <summary>SuperAdmin belgilaydi: klinika limit/to'lovsiz ishlaydi (pilot, hamkor).</summary>
    [Column("is_exempt")] public bool IsExempt { get; set; }
    [Column("updated_at")] public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public static class SubscriptionStatus
{
    public const string Active = "active";
    public const string Expired = "expired";
    /// <summary>Muddati tugamasdan boshqa tarif bilan almashtirilgan.</summary>
    public const string Replaced = "replaced";
    public const string Cancelled = "cancelled";
}

public static class BillingSource
{
    public const string Click = "click";
    public const string Balance = "balance";
    /// <summary>SuperAdmin qo'lda yoqqan (bank o'tkazmasi, shartnoma).</summary>
    public const string Manual = "manual";
    public const string Trial = "trial";
}

/// <summary>
/// Klinikaning bir oylik obunasi. Tarif qiymatlari (narx, limit, qo'shimcha
/// tahlil narxi) NUSXA qilib saqlanadi — keyin tarif o'zgarsa ham yoqilgan
/// davr shartlari o'zgarmaydi. Bitta klinikada bir vaqtda BITTA `active`
/// (qisman unikal indeks).
/// </summary>
[Table("clinic_subscriptions")]
public class ClinicSubscription
{
    [Key, Column("id")] public long Id { get; set; }
    [Column("clinic_id")] public int ClinicId { get; set; }
    [Column("plan_id")] public int? PlanId { get; set; }
    [Column("plan_code")] public string PlanCode { get; set; } = "";
    [Column("plan_name")] public string PlanName { get; set; } = "";
    [Column("price")] public decimal Price { get; set; }
    /// <summary>
    /// Shu davr uchun to'langan QIYMAT (yuqori tarifga o'tishda chegirma shundan
    /// hisoblanadi). Sinov va bepul berilgan davrda 0.
    /// </summary>
    [Column("paid_amount")] public decimal PaidAmount { get; set; }
    [Column("analysis_limit")] public int? AnalysisLimit { get; set; }
    [Column("overage_price")] public decimal OveragePrice { get; set; }
    [Column("used_count")] public int UsedCount { get; set; }
    /// <summary>Limitdan tashqari, balansdan to'langan tahlillar soni.</summary>
    [Column("overage_count")] public int OverageCount { get; set; }
    [Column("period_start")] public DateTime PeriodStart { get; set; }
    [Column("period_end")] public DateTime PeriodEnd { get; set; }
    [Column("status")] public string Status { get; set; } = SubscriptionStatus.Active;
    [Column("source")] public string Source { get; set; } = BillingSource.Click;
    [Column("order_id")] public long? OrderId { get; set; }
    [Column("created_by_user_id")] public int? CreatedByUserId { get; set; }
    [Column("note")] public string? Note { get; set; }
    [Column("created_at")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public static class BillingOrderKind
{
    public const string Plan = "plan";
    public const string TopUp = "topup";
}

public static class BillingOrderStatus
{
    public const string Pending = "pending";
    public const string Paid = "paid";
    public const string Cancelled = "cancelled";
}

/// <summary>
/// To'lov buyurtmasi. CLICK ga `transaction_param` sifatida aynan shu `Id`
/// yuboriladi; summa (`Amount`) buyurtmada MUZLATILGAN — CLICK boshqa summa
/// yuborsa rad etiladi.
/// </summary>
[Table("billing_orders")]
public class BillingOrder
{
    [Key, Column("id")] public long Id { get; set; }
    [Column("clinic_id")] public int ClinicId { get; set; }
    [Column("user_id")] public int? UserId { get; set; }
    [Column("kind")] public string Kind { get; set; } = BillingOrderKind.TopUp;
    [Column("plan_id")] public int? PlanId { get; set; }
    /// <summary>Tarifning to'liq narxi (faqat `plan` buyurtmada).</summary>
    [Column("plan_price")] public decimal PlanPrice { get; set; }
    /// <summary>Yuqori tarifga o'tish chegirmasi (buyurtma paytida hisoblangan).</summary>
    [Column("discount")] public decimal Discount { get; set; }
    /// <summary>To'lanadigan summa (so'm).</summary>
    [Column("amount")] public decimal Amount { get; set; }
    [Column("status")] public string Status { get; set; } = BillingOrderStatus.Pending;
    [Column("provider")] public string Provider { get; set; } = BillingSource.Click;
    [Column("created_at")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    [Column("expires_at")] public DateTime ExpiresAt { get; set; }
    [Column("paid_at")] public DateTime? PaidAt { get; set; }
}

public static class ClickTransactionState
{
    public const short Prepared = 1;
    public const short Confirmed = 2;
    public const short Cancelled = -1;
}

/// <summary>CLICK tranzaksiyasi (Prepare → Complete). `Id` — `merchant_prepare_id`.</summary>
[Table("click_transactions")]
public class ClickTransaction
{
    [Key, Column("id")] public long Id { get; set; }
    [Column("click_paydoc_id")] public long ClickPaydocId { get; set; }
    [Column("attempt_trans_id")] public long AttemptTransId { get; set; }
    [Column("service_id")] public string? ServiceId { get; set; }
    [Column("order_id")] public long OrderId { get; set; }
    [Column("amount")] public decimal Amount { get; set; }
    [Column("state")] public short State { get; set; } = ClickTransactionState.Prepared;
    [Column("sign_time")] public string? SignTime { get; set; }
    [Column("prepared_at")] public DateTime PreparedAt { get; set; } = DateTime.UtcNow;
    [Column("confirmed_at")] public DateTime? ConfirmedAt { get; set; }
    [Column("cancelled_at")] public DateTime? CancelledAt { get; set; }
    [Column("cancel_error_code")] public int? CancelErrorCode { get; set; }
}

public static class BillingTransactionType
{
    /// <summary>Balans to'ldirildi (CLICK).</summary>
    public const string TopUp = "topup";
    /// <summary>Tarif uchun balansdan yechildi.</summary>
    public const string PlanPurchase = "plan_purchase";
    /// <summary>SuperAdmin qo'lda o'zgartirdi (bank o'tkazmasi, tuzatish).</summary>
    public const string Adjustment = "adjustment";
}

/// <summary>
/// Balans harakatlari jurnali. Limitdan tashqari tahlillar (har biri alohida
/// kichik summa) bu yerga YOZILMAYDI — ular `billing_usage` da (`source = credit`).
/// </summary>
[Table("billing_transactions")]
public class BillingTransaction
{
    [Key, Column("id")] public long Id { get; set; }
    [Column("clinic_id")] public int ClinicId { get; set; }
    [Column("type")] public string Type { get; set; } = "";
    /// <summary>Ishorali summa: kirim musbat, chiqim manfiy.</summary>
    [Column("amount")] public decimal Amount { get; set; }
    [Column("balance_after")] public decimal BalanceAfter { get; set; }
    [Column("order_id")] public long? OrderId { get; set; }
    [Column("subscription_id")] public long? SubscriptionId { get; set; }
    [Column("user_id")] public int? UserId { get; set; }
    [Column("note")] public string? Note { get; set; }
    [Column("created_at")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public static class BillingUsageSource
{
    /// <summary>Tarif limitidan.</summary>
    public const string Plan = "plan";
    /// <summary>Limit tugagan — balansdan (kreditdan) to'langan.</summary>
    public const string Credit = "credit";
    /// <summary>Hisoblanmagan (to'lov majburiy emas yoki klinika ozod).</summary>
    public const string Free = "free";
}

public static class BillingUsageStatus
{
    public const string Active = "active";
    /// <summary>Tahlil yaratilmadi (AI xizmati rad etdi) — limit/pul qaytarilgan.</summary>
    public const string Released = "released";
}

/// <summary>Hisobga olingan har bir AI tahlil.</summary>
[Table("billing_usage")]
public class BillingUsage
{
    [Key, Column("id")] public long Id { get; set; }
    [Column("clinic_id")] public int ClinicId { get; set; }
    [Column("user_id")] public int? UserId { get; set; }
    [Column("subscription_id")] public long? SubscriptionId { get; set; }
    /// <summary>ecg | holter | smad | lab | combined | parasitology</summary>
    [Column("analysis_type")] public string AnalysisType { get; set; } = "";
    [Column("analysis_id")] public int? AnalysisId { get; set; }
    [Column("source")] public string Source { get; set; } = BillingUsageSource.Plan;
    [Column("amount")] public decimal Amount { get; set; }
    [Column("status")] public string Status { get; set; } = BillingUsageStatus.Active;
    [Column("created_at")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
