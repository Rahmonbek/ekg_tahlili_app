using EkgAnalyzerApi.Data;
using EkgAnalyzerApi.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EkgAnalyzerApi.Services.Billing;

/// <summary>
/// Tariflar, oylik limit va kredit (balans) mantiqi.
///
/// QOIDALAR
///  1. Klinika tarifni BIR OYGA yoqadi. Tarif — oylik AI tahlillar limiti.
///     Foydalanilmagan limit keyingi oyga O'TMAYDI.
///  2. Hisobga olinadigan birlik — AI ga yuborilgan bitta tahlil (EKG, Holter,
///     SMAD, laboratoriya — fayllar sonidan qat'i nazar bitta, kompleks AI
///     xulosasi, parazitologiya). AI siz saqlash, tarjima, PDF, avtomatik
///     kompleks xulosa — bepul.
///  3. Limit tugasa va balansda pul bo'lsa — har bir tahlil uchun tarifning
///     `overage_price` (1 500 so'm) balansdan yechiladi. Balans ham yetmasa —
///     402. Kredit faqat FAOL tarif bilan ishlaydi (tarifsiz/muddati o'tgan
///     klinika kredit bilan ishlay olmaydi — aks holda tarif olishning ma'nosi
///     qolmasdi). Balans muddatsiz, tarif almashsa ham saqlanadi.
///  4. Xato bilan tugagan (status -1) tahlilni qayta yuborish BEPUL (kompleks
///     AI da — xato yozuv o'rniga yaratilgan yangisi). Jarayondagi yoki
///     natijasi tayyor tahlilni qayta tahlil qilish (fayl almashtirish ham) —
///     yangi birlik. Tahlil umuman yaratilmasa band qilingan birlik qaytadi.
///  5. Tarif istalgan payt almashtiriladi va DARHOL yangi bir oylik davr
///     boshlanadi. Qimmatroq tarifga o'tishda joriy tarifning foydalanilmagan
///     qismi chegirma bo'ladi: to'langan qiymat × min(qolgan vaqt ulushi,
///     qolgan limit ulushi). Shu yoki arzonroq tarifda chegirma yo'q.
///  6. Sarf va balans faqat ATOMAR `UPDATE ... WHERE shart` bilan o'zgaradi —
///     bir vaqtda kelgan ikki so'rov limitdan oshib keta olmaydi.
/// </summary>
public class BillingService
{
    private readonly MedDataDB _db;
    private readonly BillingOptions _options;
    private readonly ILogger<BillingService> _logger;

    public BillingService(MedDataDB db, IOptions<BillingOptions> options, ILogger<BillingService> logger)
    {
        _db = db;
        _options = options.Value;
        _logger = logger;
    }

    public BillingOptions Options => _options;

    // ── Tariflar ────────────────────────────────────────────────────────────

    public Task<List<BillingPlan>> GetPlansAsync(bool onlyActive = true, CancellationToken ct = default) =>
        _db.BillingPlans.AsNoTracking()
            .Where(p => !onlyActive || p.IsActive)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Price)
            .ToListAsync(ct);

    // ── Holat ───────────────────────────────────────────────────────────────

    public async Task<ClinicBillingAccount> EnsureAccountAsync(int clinicId, CancellationToken ct = default)
    {
        var account = await _db.ClinicBillingAccounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.ClinicId == clinicId, ct);
        if (account != null) return account;

        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO clinic_billing_accounts (clinic_id) VALUES ({clinicId}) ON CONFLICT (clinic_id) DO NOTHING", ct);
        return await _db.ClinicBillingAccounts.AsNoTracking().FirstAsync(a => a.ClinicId == clinicId, ct);
    }

    /// <summary>
    /// Faol obuna. Muddati o'tgan bo'lsa shu yerda `expired` ga o'tkaziladi
    /// (alohida fon xizmati kerak emas). `allowTrial` — obunasi umuman
    /// bo'lmagan klinikaga sinov davri ochiladi.
    /// </summary>
    private async Task<ClinicSubscription?> GetActiveSubscriptionAsync(
        int clinicId, bool allowTrial, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var sub = await _db.ClinicSubscriptions.AsNoTracking()
            .FirstOrDefaultAsync(s => s.ClinicId == clinicId && s.Status == SubscriptionStatus.Active, ct);

        if (sub != null && sub.PeriodEnd <= now)
        {
            await _db.ClinicSubscriptions
                .Where(s => s.Id == sub.Id && s.Status == SubscriptionStatus.Active)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, SubscriptionStatus.Expired), ct);
            sub = null;
        }

        if (sub == null && allowTrial)
            sub = await TryStartTrialAsync(clinicId, ct);

        return sub;
    }

    private async Task<ClinicSubscription?> TryStartTrialAsync(int clinicId, CancellationToken ct)
    {
        if (_options.TrialDays <= 0 || _options.TrialAnalyses <= 0) return null;
        if (await _db.ClinicSubscriptions.AnyAsync(s => s.ClinicId == clinicId, ct)) return null;

        var now = DateTime.UtcNow;
        var trial = new ClinicSubscription
        {
            ClinicId = clinicId,
            PlanCode = "trial",
            PlanName = "Sinov davri",
            AnalysisLimit = _options.TrialAnalyses,
            OveragePrice = await DefaultOveragePriceAsync(ct),
            PeriodStart = now,
            PeriodEnd = now.AddDays(_options.TrialDays),
            Source = BillingSource.Trial,
            CreatedAt = now,
        };

        _db.ClinicSubscriptions.Add(trial);
        try
        {
            await _db.SaveChangesAsync(ct);
            _logger.LogInformation("Billing: klinika {ClinicId} uchun sinov davri ochildi", clinicId);
        }
        catch (DbUpdateException ex)
        {
            // Bir vaqtda kelgan ikkinchi so'rov allaqachon ochgan (unikal indeks)
            _logger.LogInformation(ex, "Billing: sinov davri parallel so'rovda ochilgan, klinika {ClinicId}", clinicId);
            _db.Entry(trial).State = EntityState.Detached;
            return await _db.ClinicSubscriptions.AsNoTracking()
                .FirstOrDefaultAsync(s => s.ClinicId == clinicId && s.Status == SubscriptionStatus.Active, ct);
        }

        _db.Entry(trial).State = EntityState.Detached;
        return trial;
    }

    private async Task<decimal> DefaultOveragePriceAsync(CancellationToken ct)
    {
        var price = await _db.BillingPlans.AsNoTracking()
            .Where(p => p.IsActive).OrderBy(p => p.SortOrder)
            .Select(p => (decimal?)p.OveragePrice).FirstOrDefaultAsync(ct);
        return price ?? 1500m;
    }

    /// <param name="startTrial">
    /// Sinov davrini ochishga ruxsat. SuperAdmin klinikani shunchaki ko'rganda
    /// `false` — sinov muddati klinikaning o'zi kirmasdan boshlanib ketmasin.
    /// </param>
    public async Task<BillingStateDto> GetStateAsync(int clinicId, CancellationToken ct = default,
        bool startTrial = true)
    {
        var account = await EnsureAccountAsync(clinicId, ct);
        var enforced = _options.Enforced && !account.IsExempt;
        var sub = await GetActiveSubscriptionAsync(clinicId, allowTrial: enforced && startTrial, ct);
        var hadAny = sub != null || await _db.ClinicSubscriptions.AnyAsync(s => s.ClinicId == clinicId, ct);
        return BuildState(account, sub, enforced, hadAny);
    }

    private BillingStateDto BuildState(ClinicBillingAccount account, ClinicSubscription? sub, bool enforced, bool hadAny)
    {
        var now = DateTime.UtcNow;
        var overagePrice = sub?.OveragePrice ?? 0m;
        var state = new BillingStateDto
        {
            Enforced = enforced,
            Exempt = account.IsExempt,
            Balance = account.Balance,
            OveragePrice = overagePrice,
        };

        if (sub != null)
        {
            state.HasPlan = true;
            state.SubscriptionId = sub.Id;
            state.PlanId = sub.PlanId;
            state.PlanCode = sub.PlanCode;
            state.PlanName = sub.PlanName;
            state.IsTrial = sub.Source == BillingSource.Trial;
            state.Price = sub.Price;
            state.Limit = sub.AnalysisLimit;
            state.Used = sub.UsedCount;
            state.Remaining = sub.AnalysisLimit == null ? null : Math.Max(0, sub.AnalysisLimit.Value - sub.UsedCount);
            state.OverageCount = sub.OverageCount;
            state.PeriodStart = sub.PeriodStart;
            state.PeriodEnd = sub.PeriodEnd;
            state.DaysLeft = Math.Max(0, (int)Math.Ceiling((sub.PeriodEnd - now).TotalDays));
            state.CreditAnalyses = overagePrice > 0 ? (int)Math.Floor(account.Balance / overagePrice) : 0;
        }

        if (!enforced)
        {
            state.CanAnalyze = true;
            return state;
        }

        if (sub == null)
        {
            state.BlockReason = hadAny ? BillingBlock.Expired : BillingBlock.NoPlan;
        }
        else if (state.Remaining == 0 && state.CreditAnalyses <= 0)
        {
            state.BlockReason = BillingBlock.Limit;
        }

        state.CanAnalyze = state.BlockReason == null;
        if (!state.CanAnalyze)
        {
            state.Level = "blocked";
        }
        else if (sub != null)
        {
            var percent = sub.AnalysisLimit is > 0 ? sub.UsedCount * 100 / sub.AnalysisLimit.Value : 0;
            if (percent >= _options.WarnPercent || state.DaysLeft <= _options.WarnDays)
                state.Level = "warning";
        }

        return state;
    }

    private static string BlockMessage(string code) => code switch
    {
        BillingBlock.NoPlan => "Klinikada tarif yoqilmagan. AI tahlil yuborish uchun tarif tanlang.",
        BillingBlock.Expired => "Tarif muddati tugagan. AI tahlil yuborish uchun tarifni yangilang.",
        _ => "Oylik tahlillar limiti tugadi. Balansni to'ldiring yoki yuqoriroq tarifga o'ting.",
    };

    // ── Sarfni hisobga olish ────────────────────────────────────────────────

    /// <summary>
    /// YANGI AI tahlil uchun limit (yoki kredit) band qiladi. Ruxsat bo'lmasa
    /// <see cref="BillingRequiredException"/>.
    /// </summary>
    public Task<BillingScope> BeginAsync(int clinicId, int? userId, string analysisType,
        CancellationToken ct = default) => ReserveAsync(clinicId, userId, analysisType, null, ct);

    /// <summary>
    /// MAVJUD tahlilni qayta AI ga yuborish (retry, send-to-ai, replace-file).
    /// Bepul — FAQAT tahlil xato bilan tugagan (<paramref name="failed"/>) va
    /// u avval hisoblangan bo'lsa. Jarayondagi (0/1) yoki natijasi tayyor (2)
    /// tahlilni qayta yuborish — yangi AI chaqiruvi, ya'ni yangi birlik
    /// (aks holda "yukla → darhol faylni almashtir" bilan bitta birlikka
    /// ikki tahlil olinardi).
    /// </summary>
    public async Task<BillingScope> BeginRerunAsync(int clinicId, int? userId, string analysisType,
        int analysisId, bool failed, CancellationToken ct = default)
    {
        if (failed)
        {
            var alreadyCounted = await _db.BillingUsages.AnyAsync(u =>
                u.ClinicId == clinicId && u.AnalysisType == analysisType && u.AnalysisId == analysisId
                && u.Status == BillingUsageStatus.Active, ct);
            if (alreadyCounted) return BillingScope.None;
        }

        return await ReserveAsync(clinicId, userId, analysisType, analysisId, ct);
    }

    /// <summary>
    /// Xato bilan tugagan tahlil O'RNIGA yaratilgan yangi yozuv (kompleks AI:
    /// u yerda "retry" yo'q — xatodan keyin yangi yozuv yaratiladi). Eski
    /// yozuvlardan birining hisobi yangisiga KO'CHIRILADI — qayta yuborish
    /// bepul; ko'chiriladigan hisob bo'lmasa odatdagidek yangi birlik.
    /// </summary>
    public async Task<BillingScope> BeginReplacementAsync(int clinicId, int? userId, string analysisType,
        int newAnalysisId, IReadOnlyCollection<int> failedAnalysisIds, CancellationToken ct = default)
    {
        if (failedAnalysisIds.Count > 0)
        {
            var usageId = await _db.BillingUsages
                .Where(u => u.ClinicId == clinicId && u.AnalysisType == analysisType
                            && u.Status == BillingUsageStatus.Active
                            && u.AnalysisId != null && failedAnalysisIds.Contains(u.AnalysisId.Value))
                .OrderBy(u => u.Id).Select(u => (long?)u.Id).FirstOrDefaultAsync(ct);

            if (usageId != null)
            {
                // Atomar: bitta hisob faqat bitta yangi yozuvga ko'chadi
                var moved = await _db.BillingUsages
                    .Where(u => u.Id == usageId && u.Status == BillingUsageStatus.Active
                                && u.AnalysisId != null && failedAnalysisIds.Contains(u.AnalysisId.Value))
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.AnalysisId, newAnalysisId), ct);
                if (moved == 1) return BillingScope.None;
            }
        }

        return await ReserveAsync(clinicId, userId, analysisType, newAnalysisId, ct);
    }

    private async Task<BillingScope> ReserveAsync(int clinicId, int? userId, string analysisType,
        int? analysisId, CancellationToken ct)
    {
        var account = await EnsureAccountAsync(clinicId, ct);
        var enforced = _options.Enforced && !account.IsExempt;

        // Obuna tranzaksiyadan TASHQARIDA o'qiladi, shuning uchun band qilish
        // paytida u almashgan (yangi tarif sotib olingan) yoki tugagan bo'lishi
        // mumkin. Shunda "limit tugadi" deb kreditdan yechish xato bo'lardi —
        // holat qayta o'qilib, urinish takrorlanadi.
        for (var attempt = 0; ; attempt++)
        {
            var sub = await GetActiveSubscriptionAsync(clinicId, allowTrial: enforced, ct);
            var now = DateTime.UtcNow;
            var source = BillingUsageSource.Free;
            var amount = 0m;

            await using var tx = await _db.Database.BeginTransactionAsync(ct);

            if (sub != null)
            {
                // Atomar: limit ichida bo'lsagina oshiriladi
                var counted = await _db.ClinicSubscriptions
                    .Where(s => s.Id == sub.Id && s.Status == SubscriptionStatus.Active && s.PeriodEnd > now
                                && (s.AnalysisLimit == null || s.UsedCount < s.AnalysisLimit))
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.UsedCount, x => x.UsedCount + 1), ct);

                if (counted == 1)
                {
                    source = BillingUsageSource.Plan;
                }
                else if (enforced)
                {
                    var price = sub.OveragePrice;
                    var debited = price > 0 && await TryDebitAsync(clinicId, price, ct);

                    // Kredit faqat SHU obuna hali faol bo'lsa ishlatiladi: sharti
                    // bajarilmasa (obuna almashgan/tugagan) pul qaytadi va qayta uriniladi
                    var increment = debited ? 1 : 0;
                    var stillActive = await _db.ClinicSubscriptions
                        .Where(s => s.Id == sub.Id && s.Status == SubscriptionStatus.Active && s.PeriodEnd > now)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.OverageCount,
                            x => x.OverageCount + increment), ct);

                    if (stillActive == 0 && attempt < 2)
                    {
                        await tx.RollbackAsync(ct);
                        continue;
                    }

                    if (stillActive == 0 || !debited)
                    {
                        await tx.RollbackAsync(ct);
                        if (stillActive == 0) throw await BlockedAsync(clinicId, BillingBlock.Expired, ct);
                        throw await BlockedAsync(clinicId, BillingBlock.Limit, ct);
                    }

                    source = BillingUsageSource.Credit;
                    amount = price;
                }
            }
            else if (enforced)
            {
                await tx.RollbackAsync(ct);
                var hadAny = await _db.ClinicSubscriptions.AnyAsync(s => s.ClinicId == clinicId, ct);
                throw await BlockedAsync(clinicId, hadAny ? BillingBlock.Expired : BillingBlock.NoPlan, ct);
            }

            var usage = new BillingUsage
            {
                ClinicId = clinicId,
                UserId = userId,
                SubscriptionId = sub?.Id,
                AnalysisType = analysisType,
                AnalysisId = analysisId,
                Source = source,
                Amount = amount,
                CreatedAt = now,
            };
            _db.BillingUsages.Add(usage);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            _db.Entry(usage).State = EntityState.Detached;

            return new BillingScope(this, usage.Id);
        }
    }

    private async Task<BillingRequiredException> BlockedAsync(int clinicId, string code, CancellationToken ct)
    {
        var state = await GetStateAsync(clinicId, ct);
        state.CanAnalyze = false;
        state.BlockReason = code;
        state.Level = "blocked";
        return new BillingRequiredException(code, BlockMessage(code), state);
    }

    /// <summary>Tahlil yaratildi — hisob yozuviga uning ID si biriktiriladi.</summary>
    internal async Task ConfirmAsync(long usageId, int analysisId)
    {
        try
        {
            await _db.BillingUsages.Where(u => u.Id == usageId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.AnalysisId, analysisId));
        }
        catch (Exception ex)
        {
            // Hisob yozuvi allaqachon bor — faqat bog'lanish yozilmadi; tahlil to'xtamaydi
            _logger.LogError(ex, "Billing: usage {UsageId} ga tahlil {AnalysisId} biriktirilmadi", usageId, analysisId);
        }
    }

    /// <summary>Tahlil yaratilmadi — band qilingan limit yoki pul qaytariladi.</summary>
    internal async Task ReleaseAsync(long usageId)
    {
        try
        {
            await using var tx = await _db.Database.BeginTransactionAsync();

            // Holat o'tishi atomar — ikki marta qaytarilmaydi
            var released = await _db.BillingUsages
                .Where(u => u.Id == usageId && u.Status == BillingUsageStatus.Active)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, BillingUsageStatus.Released));
            if (released == 0) return;

            var usage = await _db.BillingUsages.AsNoTracking().FirstAsync(u => u.Id == usageId);
            if (usage.Source == BillingUsageSource.Plan && usage.SubscriptionId != null)
            {
                await _db.ClinicSubscriptions
                    .Where(s => s.Id == usage.SubscriptionId && s.UsedCount > 0)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.UsedCount, x => x.UsedCount - 1));
            }
            else if (usage.Source == BillingUsageSource.Credit)
            {
                await CreditAsync(usage.ClinicId, usage.Amount, default);
                if (usage.SubscriptionId != null)
                {
                    await _db.ClinicSubscriptions
                        .Where(s => s.Id == usage.SubscriptionId && s.OverageCount > 0)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.OverageCount, x => x.OverageCount - 1));
                }
            }

            // Tahlil umuman yaratilmagan (takroriy fayl, noto'g'ri so'rov, AI
            // xizmati rad etdi) — bog'lanadigan narsasi yo'q yozuv saqlanmaydi.
            // Mavjud tahlilni qayta yuborishdagi yozuv esa `released` bo'lib qoladi.
            if (usage.AnalysisId == null)
                await _db.BillingUsages.Where(u => u.Id == usageId).ExecuteDeleteAsync();

            await tx.CommitAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Billing: usage {UsageId} qaytarilmadi — qo'lda tekshirilsin", usageId);
        }
    }

    // ── Balans ──────────────────────────────────────────────────────────────

    private Task<int> CreditAsync(int clinicId, decimal amount, CancellationToken ct) =>
        _db.ClinicBillingAccounts.Where(a => a.ClinicId == clinicId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Balance, a => a.Balance + amount)
                .SetProperty(a => a.UpdatedAt, DateTime.UtcNow), ct);

    /// <summary>Balans yetarli bo'lsagina yechadi (atomar).</summary>
    private async Task<bool> TryDebitAsync(int clinicId, decimal amount, CancellationToken ct) =>
        await _db.ClinicBillingAccounts.Where(a => a.ClinicId == clinicId && a.Balance >= amount)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Balance, a => a.Balance - amount)
                .SetProperty(a => a.UpdatedAt, DateTime.UtcNow), ct) == 1;

    private async Task AddLedgerAsync(int clinicId, string type, decimal amount, long? orderId,
        long? subscriptionId, int? userId, string? note, CancellationToken ct)
    {
        var balance = await _db.ClinicBillingAccounts.AsNoTracking()
            .Where(a => a.ClinicId == clinicId).Select(a => a.Balance).FirstAsync(ct);

        _db.BillingTransactions.Add(new BillingTransaction
        {
            ClinicId = clinicId,
            Type = type,
            Amount = amount,
            BalanceAfter = balance,
            OrderId = orderId,
            SubscriptionId = subscriptionId,
            UserId = userId,
            Note = note,
            CreatedAt = DateTime.UtcNow,
        });
        await _db.SaveChangesAsync(ct);
    }

    // ── Tarif sotib olish ───────────────────────────────────────────────────

    private async Task<BillingPlan> RequirePlanAsync(int planId, CancellationToken ct) =>
        await _db.BillingPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == planId && p.IsActive, ct)
        ?? throw new BillingException("Tarif topilmadi yoki sotuvda emas", StatusCodes.Status404NotFound);

    /// <summary>
    /// Yuqori tarifga o'tish chegirmasi: joriy davr uchun to'langan qiymat ×
    /// min(qolgan vaqt ulushi, qolgan limit ulushi), 1000 so'mgacha pastga
    /// yaxlitlanadi. Limit tugagan bo'lsa chegirma 0 — foydalanilgan narsa
    /// uchun pul qaytmaydi.
    /// </summary>
    private static decimal UpgradeDiscount(ClinicSubscription? current, BillingPlan target, DateTime now)
    {
        if (current == null || current.PaidAmount <= 0 || target.Price <= current.Price) return 0;

        var total = (current.PeriodEnd - current.PeriodStart).TotalSeconds;
        if (total <= 0) return 0;
        var timeLeft = Math.Clamp((current.PeriodEnd - now).TotalSeconds / total, 0, 1);

        var limitLeft = current.AnalysisLimit is > 0
            ? Math.Clamp((current.AnalysisLimit.Value - current.UsedCount) / (double)current.AnalysisLimit.Value, 0, 1)
            : 1;

        var raw = current.PaidAmount * (decimal)Math.Min(timeLeft, limitLeft);
        var rounded = Math.Floor(raw / 1000m) * 1000m;
        return Math.Min(rounded, target.Price);
    }

    public async Task<PlanQuoteDto> QuoteAsync(int clinicId, int planId, CancellationToken ct = default)
    {
        var plan = await RequirePlanAsync(planId, ct);
        var account = await EnsureAccountAsync(clinicId, ct);
        var current = await GetActiveSubscriptionAsync(clinicId, allowTrial: false, ct);
        var now = DateTime.UtcNow;

        var discount = UpgradeDiscount(current, plan, now);
        var due = plan.Price - discount;

        var hasRemainder = current != null && current.PaidAmount > 0 && current.PeriodEnd > now
            && (current.AnalysisLimit == null || current.UsedCount < current.AnalysisLimit);

        return new PlanQuoteDto
        {
            PlanId = plan.Id,
            PlanName = plan.Name,
            Price = plan.Price,
            Discount = discount,
            Due = due,
            Balance = account.Balance,
            CanPayFromBalance = account.Balance >= due,
            ReplacesActive = current != null,
            ForfeitsRemainder = hasRemainder && discount == 0,
            CurrentPlanName = current?.PlanName,
        };
    }

    /// <summary>
    /// Yangi obunani yoqadi: faol bo'lsa `replaced` ga o'tkazadi va shu
    /// lahzadan bir oylik (yoki `days` kunlik) davr ochadi. Chaqiruvchi
    /// tranzaksiya ichida bo'lishi kerak.
    /// </summary>
    private async Task<ClinicSubscription> ActivateAsync(int clinicId, BillingPlan plan, string source,
        decimal paidValue, long? orderId, int? userId, string? note, int? days, int? limitOverride,
        bool useLimitOverride, CancellationToken ct)
    {
        var now = DateTime.UtcNow;

        await _db.ClinicSubscriptions
            .Where(s => s.ClinicId == clinicId && s.Status == SubscriptionStatus.Active)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status,
                x => x.PeriodEnd <= now ? SubscriptionStatus.Expired : SubscriptionStatus.Replaced), ct);

        var sub = new ClinicSubscription
        {
            ClinicId = clinicId,
            PlanId = plan.Id,
            PlanCode = plan.Code,
            PlanName = plan.Name,
            Price = plan.Price,
            PaidAmount = paidValue,
            AnalysisLimit = useLimitOverride ? limitOverride : plan.AnalysisLimit,
            OveragePrice = plan.OveragePrice,
            PeriodStart = now,
            PeriodEnd = days is > 0 ? now.AddDays(days.Value) : now.AddMonths(1),
            Source = source,
            OrderId = orderId,
            CreatedByUserId = userId,
            Note = note,
            CreatedAt = now,
        };
        _db.ClinicSubscriptions.Add(sub);
        await _db.SaveChangesAsync(ct);
        _db.Entry(sub).State = EntityState.Detached;

        _logger.LogInformation(
            "Billing: klinika {ClinicId} — tarif {Plan} yoqildi ({Source}), {End:u} gacha",
            clinicId, plan.Code, source, sub.PeriodEnd);
        return sub;
    }

    /// <summary>Tarifni CLICK orqali to'lash uchun buyurtma.</summary>
    public async Task<BillingOrder> CreatePlanOrderAsync(int clinicId, int? userId, int planId,
        CancellationToken ct = default)
    {
        var quote = await QuoteAsync(clinicId, planId, ct);
        if (quote.Due <= 0)
            throw new BillingException("Bu tarif uchun to'lov talab qilinmaydi");

        return await CreateOrderAsync(new BillingOrder
        {
            ClinicId = clinicId,
            UserId = userId,
            Kind = BillingOrderKind.Plan,
            PlanId = quote.PlanId,
            PlanPrice = quote.Price,
            Discount = quote.Discount,
            Amount = quote.Due,
            ExpiresAt = DateTime.UtcNow.AddMinutes(_options.PlanOrderTtlMinutes),
        }, ct);
    }

    /// <summary>Balansni (kreditni) CLICK orqali to'ldirish uchun buyurtma.</summary>
    public async Task<BillingOrder> CreateTopUpOrderAsync(int clinicId, int? userId, decimal amount,
        CancellationToken ct = default)
    {
        amount = Math.Floor(amount);
        if (amount < _options.MinTopUp || amount > _options.MaxTopUp)
            throw new BillingException(
                $"Summa {_options.MinTopUp:0} so'mdan {_options.MaxTopUp:0} so'mgacha bo'lishi kerak");

        await EnsureAccountAsync(clinicId, ct);
        return await CreateOrderAsync(new BillingOrder
        {
            ClinicId = clinicId,
            UserId = userId,
            Kind = BillingOrderKind.TopUp,
            Amount = amount,
            ExpiresAt = DateTime.UtcNow.AddMinutes(_options.TopUpOrderTtlMinutes),
        }, ct);
    }

    private async Task<BillingOrder> CreateOrderAsync(BillingOrder order, CancellationToken ct)
    {
        order.CreatedAt = DateTime.UtcNow;
        _db.BillingOrders.Add(order);
        await _db.SaveChangesAsync(ct);
        _db.Entry(order).State = EntityState.Detached;
        return order;
    }

    /// <summary>Tarifni balansdagi pul hisobidan yoqish (CLICK siz).</summary>
    public async Task<ClinicSubscription> PayPlanFromBalanceAsync(int clinicId, int? userId, int planId,
        CancellationToken ct = default)
    {
        var plan = await RequirePlanAsync(planId, ct);

        // Takroriy yuborish (ikki marta bosish, tarmoq qayta urinishi): shu
        // tarif hozirgina balansdan yoqilgan bo'lsa ikkinchi marta pul yechilmaydi
        var recently = DateTime.UtcNow.AddSeconds(-30);
        var justBought = await _db.ClinicSubscriptions.AnyAsync(s =>
            s.ClinicId == clinicId && s.PlanId == planId && s.Status == SubscriptionStatus.Active
            && s.Source == BillingSource.Balance && s.CreatedAt >= recently, ct);
        if (justBought)
            throw new BillingException("Bu tarif hozirgina yoqildi", StatusCodes.Status409Conflict);

        var quote = await QuoteAsync(clinicId, planId, ct);

        try
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);

            if (quote.Due > 0 && !await TryDebitAsync(clinicId, quote.Due, ct))
                throw new BillingException("Balansda mablag' yetarli emas");

            var sub = await ActivateAsync(clinicId, plan, BillingSource.Balance, plan.Price, null, userId,
                null, null, null, false, ct);
            if (quote.Due > 0)
            {
                await AddLedgerAsync(clinicId, BillingTransactionType.PlanPurchase, -quote.Due, null, sub.Id, userId,
                    quote.Discount > 0 ? $"{plan.Name} (chegirma {quote.Discount:0})" : plan.Name, ct);
            }

            await tx.CommitAsync(ct);
            return sub;
        }
        catch (DbUpdateException ex)
        {
            // Bir vaqtda kelgan ikkinchi so'rov (bitta klinikada bitta faol obuna —
            // unikal indeks). Tranzaksiya bekor bo'ldi, pul yechilmadi.
            _logger.LogWarning(ex, "Billing: klinika {ClinicId} — tarif parallel so'rovda yoqilgan", clinicId);
            throw new BillingException("Tarif allaqachon yoqilmoqda. Sahifani yangilang.",
                StatusCodes.Status409Conflict);
        }
    }

    /// <summary>
    /// To'langan buyurtmani qo'llaydi: pul balansga tushadi; tarif buyurtmasi
    /// bo'lsa shu zahoti balansdan yechilib tarif yoqiladi. Jurnalda ikkala
    /// harakat ham ko'rinadi. Chaqiruvchi (CLICK Complete) TRANZAKSIYA ichida
    /// chaqiradi. Buyurtma allaqachon qo'llangan bo'lsa <c>false</c>.
    /// </summary>
    public async Task<bool> ApplyPaidOrderAsync(long orderId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var applied = await _db.BillingOrders
            .Where(o => o.Id == orderId && o.Status == BillingOrderStatus.Pending)
            .ExecuteUpdateAsync(s => s
                .SetProperty(o => o.Status, BillingOrderStatus.Paid)
                .SetProperty(o => o.PaidAt, now), ct);
        if (applied == 0) return false;

        var order = await _db.BillingOrders.AsNoTracking().FirstAsync(o => o.Id == orderId, ct);
        await EnsureAccountAsync(order.ClinicId, ct);

        await CreditAsync(order.ClinicId, order.Amount, ct);
        await AddLedgerAsync(order.ClinicId, BillingTransactionType.TopUp, order.Amount, order.Id, null,
            order.UserId, "CLICK", ct);

        if (order.Kind != BillingOrderKind.Plan || order.PlanId == null) return true;

        // Quyidagi har bir "yoqilmadi" holatida pul YO'QOLMAYDI — balansda qoladi
        // va klinika tarifni «Balansdan to'lash» bilan (farqini to'ldirib) yoqadi.
        var plan = await _db.BillingPlans.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == order.PlanId && p.IsActive, ct);
        if (plan == null)
        {
            _logger.LogWarning("Billing: buyurtma {OrderId} tarifi sotuvda emas, pul balansda qoldirildi", orderId);
            return true;
        }

        // Buyurtmadagi summa yaratilgan paytdagi chegirma bilan muzlatilgan,
        // to'lov esa 2 soatgacha kechikishi mumkin. Shu orada eski tarif limiti
        // ishlatib bo'linsa (yoki tarif almashsa/tugasa/narxi o'zgarsa) chegirma
        // endi asossiz. Shuning uchun u HOZIRGI obuna va sarf bo'yicha qayta
        // hisoblanadi; vaqt esa buyurtma yaratilgan lahzada olinadi — to'lovga
        // ketgan daqiqalar uchun mijoz jazolanmaydi.
        var current = await GetActiveSubscriptionAsync(order.ClinicId, allowTrial: false, ct);
        var discount = UpgradeDiscount(current, plan, order.CreatedAt);
        var due = plan.Price - discount;
        if (due > order.Amount)
        {
            _logger.LogWarning(
                "Billing: buyurtma {OrderId} — to'langan {Paid}, hozirgi narx {Due} (chegirma {Was} → {Now}); "
                + "tarif yoqilmadi, pul balansda", orderId, order.Amount, due, order.Discount, discount);
            return true;
        }

        if (due > 0 && !await TryDebitAsync(order.ClinicId, due, ct))
        {
            _logger.LogWarning("Billing: buyurtma {OrderId} — balansdan yechib bo'lmadi, pul balansda", orderId);
            return true;
        }

        var sub = await ActivateAsync(order.ClinicId, plan, BillingSource.Click, plan.Price, order.Id,
            order.UserId, null, null, null, false, ct);
        if (due > 0)
        {
            await AddLedgerAsync(order.ClinicId, BillingTransactionType.PlanPurchase, -due, order.Id, sub.Id,
                order.UserId, discount > 0 ? $"{plan.Name} (chegirma {discount:0})" : plan.Name, ct);
        }
        return true;
    }

    /// <summary>
    /// Allaqachon yopilgan buyurtma uchun CLICK yana pul yechgan (kamdan-kam
    /// poyga holati) — summa balansga tushiriladi. Chaqiruvchi tranzaksiya ichida.
    /// </summary>
    public async Task CreditDuplicatePaymentAsync(long orderId, decimal amount, CancellationToken ct = default)
    {
        var order = await _db.BillingOrders.AsNoTracking().FirstAsync(o => o.Id == orderId, ct);
        await EnsureAccountAsync(order.ClinicId, ct);
        await CreditAsync(order.ClinicId, amount, ct);
        await AddLedgerAsync(order.ClinicId, BillingTransactionType.TopUp, amount, order.Id, null,
            order.UserId, "CLICK (takroriy to'lov)", ct);
    }

    public Task<BillingOrder?> GetOrderAsync(int clinicId, long orderId, CancellationToken ct = default) =>
        _db.BillingOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId && o.ClinicId == clinicId, ct);

    // ── Klinika kabineti uchun ro'yxatlar ───────────────────────────────────

    /// <summary>Joriy davrdagi sarf — tahlil turi bo'yicha.</summary>
    public async Task<object> GetUsageByTypeAsync(int clinicId, long? subscriptionId, CancellationToken ct = default)
    {
        if (subscriptionId == null) return Array.Empty<object>();

        return await _db.BillingUsages.AsNoTracking()
            .Where(u => u.ClinicId == clinicId && u.SubscriptionId == subscriptionId
                        && u.Status == BillingUsageStatus.Active)
            .GroupBy(u => u.AnalysisType)
            .Select(g => new
            {
                type = g.Key,
                count = g.Count(),
                credit = g.Count(u => u.Source == BillingUsageSource.Credit),
                amount = g.Sum(u => u.Amount),
            })
            .OrderByDescending(x => x.count)
            .ToListAsync(ct);
    }

    public async Task<object> GetTransactionsAsync(int clinicId, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = _db.BillingTransactions.AsNoTracking().Where(x => x.ClinicId == clinicId);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new
            {
                x.Id, x.Type, x.Amount, x.BalanceAfter, x.OrderId, x.Note, x.CreatedAt,
            })
            .ToListAsync(ct);

        return new { total, page, pageSize, items };
    }

    public async Task<object> GetSubscriptionsAsync(int clinicId, int take = 24, CancellationToken ct = default) =>
        await _db.ClinicSubscriptions.AsNoTracking()
            .Where(s => s.ClinicId == clinicId)
            .OrderByDescending(s => s.Id).Take(take)
            .Select(s => new
            {
                s.Id, s.PlanCode, s.PlanName, s.Price, s.AnalysisLimit, s.UsedCount, s.OverageCount,
                s.OveragePrice, s.PeriodStart, s.PeriodEnd, s.Status, s.Source, s.Note,
            })
            .ToListAsync(ct);

    // ── SuperAdmin ──────────────────────────────────────────────────────────

    public async Task<object> AdminListClinicsAsync(string? search, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var clinics = _db.Clinics.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{search.Trim()}%";
            clinics = clinics.Where(c => c.ClinicName != null && EF.Functions.ILike(c.ClinicName, pattern));
        }

        var rows = await (
            from c in clinics
            join a in _db.ClinicBillingAccounts.AsNoTracking() on c.Id equals a.ClinicId into accounts
            from a in accounts.DefaultIfEmpty()
            join s in _db.ClinicSubscriptions.AsNoTracking()
                    .Where(x => x.Status == SubscriptionStatus.Active && x.PeriodEnd > now)
                on c.Id equals s.ClinicId into subs
            from s in subs.DefaultIfEmpty()
            orderby c.ClinicName
            select new
            {
                clinicId = c.Id,
                clinicName = c.ClinicName,
                clinicActive = c.IsActive,
                balance = a == null ? 0m : a.Balance,
                isExempt = a != null && a.IsExempt,
                subscriptionId = s == null ? (long?)null : s.Id,
                planName = s == null ? null : s.PlanName,
                planCode = s == null ? null : s.PlanCode,
                source = s == null ? null : s.Source,
                limit = s == null ? null : s.AnalysisLimit,
                used = s == null ? 0 : s.UsedCount,
                overageCount = s == null ? 0 : s.OverageCount,
                periodEnd = s == null ? (DateTime?)null : s.PeriodEnd,
            }).ToListAsync(ct);

        var since = now.AddDays(-30);
        var revenue30 = await _db.BillingTransactions.AsNoTracking()
            .Where(t => t.Type == BillingTransactionType.TopUp && t.CreatedAt >= since)
            .SumAsync(t => (decimal?)t.Amount, ct) ?? 0m;

        return new
        {
            enforced = _options.Enforced,
            revenue30,
            activeSubscriptions = rows.Count(r => r.subscriptionId != null),
            totalBalance = rows.Sum(r => r.balance),
            items = rows,
        };
    }

    /// <summary>
    /// Tarifni qo'lda yoqish (bank o'tkazmasi, shartnoma, sovg'a). `paid` —
    /// pul haqiqatan to'langanmi: yuqori tarifga o'tish chegirmasi faqat
    /// to'langan davrdan hisoblanadi.
    /// </summary>
    public async Task<ClinicSubscription> AdminGrantPlanAsync(int clinicId, int planId, int? days,
        int? limitOverride, bool useLimitOverride, bool paid, string? note, int adminUserId,
        CancellationToken ct = default)
    {
        if (!await _db.Clinics.AnyAsync(c => c.Id == clinicId, ct))
            throw new BillingException("Klinika topilmadi", StatusCodes.Status404NotFound);
        if (days is <= 0 or > 3660)
            throw new BillingException("Muddat 1..3660 kun oralig'ida bo'lishi kerak");
        if (useLimitOverride && limitOverride is <= 0)
            throw new BillingException("Limit musbat bo'lishi kerak (cheksiz uchun bo'sh qoldiring)");

        var plan = await _db.BillingPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == planId, ct)
            ?? throw new BillingException("Tarif topilmadi", StatusCodes.Status404NotFound);
        await EnsureAccountAsync(clinicId, ct);

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var sub = await ActivateAsync(clinicId, plan, BillingSource.Manual, paid ? plan.Price : 0m, null,
            adminUserId, note, days, limitOverride, useLimitOverride, ct);
        await tx.CommitAsync(ct);
        return sub;
    }

    public async Task AdminCancelSubscriptionAsync(int clinicId, CancellationToken ct = default)
    {
        var n = await _db.ClinicSubscriptions
            .Where(s => s.ClinicId == clinicId && s.Status == SubscriptionStatus.Active)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, SubscriptionStatus.Cancelled), ct);
        if (n == 0) throw new BillingException("Faol tarif yo'q", StatusCodes.Status404NotFound);
    }

    /// <summary>Balansni qo'lda o'zgartirish (ishorali summa; izoh majburiy).</summary>
    public async Task<decimal> AdminAdjustBalanceAsync(int clinicId, decimal amount, string? note,
        int adminUserId, CancellationToken ct = default)
    {
        if (amount == 0) throw new BillingException("Summa 0 bo'lishi mumkin emas");
        if (string.IsNullOrWhiteSpace(note)) throw new BillingException("Izoh kiriting (nima uchun o'zgartirilmoqda)");
        if (!await _db.Clinics.AnyAsync(c => c.Id == clinicId, ct))
            throw new BillingException("Klinika topilmadi", StatusCodes.Status404NotFound);

        await EnsureAccountAsync(clinicId, ct);
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        if (amount > 0) await CreditAsync(clinicId, amount, ct);
        else if (!await TryDebitAsync(clinicId, -amount, ct))
            throw new BillingException("Balansda buncha mablag' yo'q");

        await AddLedgerAsync(clinicId, BillingTransactionType.Adjustment, amount, null, null, adminUserId,
            note.Trim(), ct);
        await tx.CommitAsync(ct);

        return await _db.ClinicBillingAccounts.AsNoTracking()
            .Where(a => a.ClinicId == clinicId).Select(a => a.Balance).FirstAsync(ct);
    }

    public async Task AdminSetExemptAsync(int clinicId, bool isExempt, CancellationToken ct = default)
    {
        if (!await _db.Clinics.AnyAsync(c => c.Id == clinicId, ct))
            throw new BillingException("Klinika topilmadi", StatusCodes.Status404NotFound);
        await EnsureAccountAsync(clinicId, ct);
        await _db.ClinicBillingAccounts.Where(a => a.ClinicId == clinicId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.IsExempt, isExempt)
                .SetProperty(a => a.UpdatedAt, DateTime.UtcNow), ct);
    }

    public async Task<BillingPlan> AdminUpdatePlanAsync(int planId, string? name, decimal price, int? analysisLimit,
        decimal overagePrice, bool isPopular, bool isActive, CancellationToken ct = default)
    {
        if (price < 0 || overagePrice < 0) throw new BillingException("Narx manfiy bo'lishi mumkin emas");
        if (analysisLimit is <= 0) throw new BillingException("Limit musbat bo'lishi kerak (cheksiz uchun bo'sh qoldiring)");

        var plan = await _db.BillingPlans.FirstOrDefaultAsync(p => p.Id == planId, ct)
            ?? throw new BillingException("Tarif topilmadi", StatusCodes.Status404NotFound);

        if (!string.IsNullOrWhiteSpace(name))
        {
            var trimmed = name.Trim();
            if (trimmed.Length > 64) throw new BillingException("Tarif nomi 64 belgidan oshmasin");
            plan.Name = trimmed;
        }
        plan.Price = price;
        plan.AnalysisLimit = analysisLimit;
        plan.OveragePrice = overagePrice;
        plan.IsPopular = isPopular;
        plan.IsActive = isActive;
        plan.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return plan;
    }
}
