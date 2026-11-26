using System.Globalization;
using System.Text.Json;
using EkgAnalyzerApi.Data;
using EkgAnalyzerApi.Models;
using EkgAnalyzerApi.Services.Billing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EkgAnalyzerApi.Services.Click;

/// <summary>
/// CLICK "Advanced Shop" — CLICK bizning serverga yuboradigan uchta metod:
/// <b>Getinfo</b> (action 0), <b>Prepare</b> (action 1), <b>Complete</b> (action 2).
/// Protokol `nmed_consultation` loyihasidagi ishlab turgan integratsiyadan
/// ko'chirilgan; farqi — hisob maydoni TELEFON emas, BUYURTMA RAQAMI
/// (`billing_orders.id`), summa esa buyurtmada muzlatilgan.
///
/// Oqim: klinika admini «To'lash» ni bosadi → `billing_orders` yozuvi
/// (tarif yoki balans to'ldirish) → CLICK sahifasiga havola
/// (`transaction_param = buyurtma raqami`) → CLICK Prepare → Complete →
/// <see cref="BillingService.ApplyPaidOrderAsync"/> pulni balansga tushiradi
/// va tarif buyurtmasi bo'lsa tarifni yoqadi.
///
/// Pul haqiqatda yechilgani haqidagi YAGONA ishonchli manba — CLICK'ning
/// `Complete` chaqiruvi; brauzerdan kelgan "to'ladim" hech narsani o'zgartirmaydi.
/// </summary>
public class ClickMerchantApiService
{
    private readonly MedDataDB _db;
    private readonly BillingService _billing;
    private readonly ClickOptions _options;
    private readonly ILogger<ClickMerchantApiService> _logger;

    public ClickMerchantApiService(MedDataDB db, BillingService billing, IOptions<ClickOptions> options,
        ILogger<ClickMerchantApiService> logger)
    {
        _db = db;
        _billing = billing;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>
    /// So'rovni tegishli metodga uzatadi va HAR DOIM javob obyektini
    /// qaytaradi — CLICK xatoni ham HTTP 200 va JSON tanasida kutadi.
    /// </summary>
    /// <param name="expectedAction">
    /// Alohida manzillarda (`/prepare`) metodni URL belgilaydi; umumiy
    /// manzilda `null` — so'rovdagi `action` bo'yicha.
    /// </param>
    public async Task<object> DispatchAsync(int? expectedAction, JsonElement root, CancellationToken ct)
    {
        var request = ClickRequest.Parse(root);
        var action = expectedAction ?? request.Action;

        try
        {
            if (!_options.IsConfigured)
                throw ClickApiException.SignCheckFailed("Click sozlanmagan (ServiceId/SecretKey yo'q).");

            EnsureAction(request, expectedAction);
            EnsureServiceId(request);

            // Himoyasiz sozlamada pul qabul qilinmaydi (xavfsiz sukut holati)
            if (action is ClickAction.Prepare or ClickAction.Complete && !_options.AcceptsPayments)
            {
                throw ClickApiException.SignCheckFailed(
                    "Click himoyasiz: Click:VerifySignature yoki Click:AllowedIps sozlanmagan.");
            }

            if (_options.VerifySignature
                && action is ClickAction.Prepare or ClickAction.Complete
                && !ClickSignature.Verify(request, _options.SecretKey))
            {
                throw ClickApiException.SignCheckFailed("`sign_string` mos kelmadi yoki yuborilmagan.");
            }

            return action switch
            {
                ClickAction.GetInfo => await GetInfoAsync(request, ct),
                ClickAction.Prepare => await PrepareAsync(request, ct),
                ClickAction.Complete => await CompleteAsync(request, ct),
                _ => throw ClickApiException.ActionNotFound($"Qo'llab-quvvatlanmaydigan action: {request.Action}")
            };
        }
        catch (ClickApiException ex)
        {
            _logger.LogWarning(
                "CLICK {Action} rad etildi: kod={Code} sabab={Reason} click_paydoc_id={PaydocId}",
                DescribeAction(action), ex.Code, ex.Reason, request.ClickPaydocId);
            return BuildError(action, request, ex.Code);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "CLICK {Action} bajarilmadi, click_paydoc_id={PaydocId}",
                DescribeAction(action), request.ClickPaydocId);

            // Ichki xatolikda ATAYLAB muvaffaqiyat qaytarilmaydi: `-7` CLICK
            // uchun "bizda saqlanmadi" degani va u to'lovni bekor qiladi —
            // pul to'lovchiga qaytadi. Jimgina "0" qaytarish pulni yo'qotardi.
            return BuildError(action, request, ClickError.FailedToUpdateUser);
        }
    }

    // ── Metodlar ────────────────────────────────────────────────────────────

    /// <summary>Getinfo — to'lovdan OLDIN buyurtma ma'lumoti. Hech narsa yozilmaydi.</summary>
    private async Task<ClickGetInfoResponse> GetInfoAsync(ClickRequest request, CancellationToken ct)
    {
        var order = await ResolveOrderAsync(request, ct);
        EnsureOrderPayable(order);

        return new ClickGetInfoResponse
        {
            Error = ClickError.Success,
            ErrorNote = ClickError.Note(ClickError.Success),
            Params = await BuildOrderParamsAsync(order, AccountKeyOf(request), ct)
        };
    }

    /// <summary>
    /// Prepare — buyurtma va summa tekshiriladi, `click_transactions` yozuvi
    /// yaratiladi va `merchant_prepare_id` qaytariladi. Pul BU YERDA qo'shilmaydi.
    /// </summary>
    private async Task<ClickPrepareResponse> PrepareAsync(ClickRequest request, CancellationToken ct)
    {
        var clickPaydocId = request.ClickPaydocId
            ?? throw ClickApiException.BadRequest("So'rovda `click_paydoc_id` yo'q.");
        var attemptTransId = request.AttemptTransId
            ?? throw ClickApiException.BadRequest("So'rovda `attempt_trans_id` yo'q.");

        // Takroriy Prepare (CLICK javobni olmay qayta yuborgan) — javob
        // birinchisi bilan AYNI bo'lishi kerak.
        var existing = await _db.ClickTransactions.AsNoTracking()
            .FirstOrDefaultAsync(x => x.ClickPaydocId == clickPaydocId && x.AttemptTransId == attemptTransId, ct);

        if (existing is not null)
        {
            if (existing.State == ClickTransactionState.Cancelled)
                throw ClickApiException.Cancelled("Bu urinish avval bekor qilingan.");
            if (existing.State == ClickTransactionState.Confirmed)
                throw ClickApiException.AlreadyPaid("Bu urinish bo'yicha to'lov allaqachon tasdiqlangan.");

            var repeatedAmount = ReadAmount(request);
            if (repeatedAmount != existing.Amount)
            {
                throw ClickApiException.IncorrectAmount(
                    $"Takroriy Prepare boshqa summa bilan keldi: {repeatedAmount} ≠ {existing.Amount}.");
            }

            var existingOrder = await _db.BillingOrders.AsNoTracking().FirstAsync(o => o.Id == existing.OrderId, ct);
            return BuildPrepareOk(request, existing.Id,
                await BuildOrderParamsAsync(existingOrder, AccountKeyOf(request), ct));
        }

        var order = await ResolveOrderAsync(request, ct);
        EnsureOrderPayable(order);

        // Summa buyurtmada muzlatilgan: kam to'lab tarif yoqib bo'lmaydi
        var amount = ReadAmount(request);
        if (amount != order.Amount)
        {
            throw ClickApiException.IncorrectAmount(
                $"Buyurtma {order.Id} summasi {order.Amount}, CLICK {amount} yubordi.");
        }

        // Bitta `click_paydoc_id` = bitta to'lov
        var alreadyConfirmed = await _db.ClickTransactions.AnyAsync(
            x => x.ClickPaydocId == clickPaydocId && x.State == ClickTransactionState.Confirmed, ct);
        if (alreadyConfirmed)
        {
            throw ClickApiException.AlreadyPaid(
                $"`click_paydoc_id`={clickPaydocId} bo'yicha to'lov allaqachon tasdiqlangan.");
        }

        var transaction = new ClickTransaction
        {
            ClickPaydocId = clickPaydocId,
            AttemptTransId = attemptTransId,
            ServiceId = request.ServiceId,
            OrderId = order.Id,
            Amount = amount,
            State = ClickTransactionState.Prepared,
            SignTime = request.SignTime,
            PreparedAt = DateTime.UtcNow,
        };
        _db.ClickTransactions.Add(transaction);
        await _db.SaveChangesAsync(ct);

        _logger.LogInformation(
            "CLICK Prepare: buyurtma={OrderId} summa={Amount} click_paydoc_id={PaydocId} prepare_id={PrepareId}",
            order.Id, amount, clickPaydocId, transaction.Id);

        return BuildPrepareOk(request, transaction.Id,
            await BuildOrderParamsAsync(order, AccountKeyOf(request), ct));
    }

    /// <summary>Complete — AYNAN shu chaqiruvdan keyin buyurtma to'langan hisoblanadi.</summary>
    private async Task<ClickCompleteResponse> CompleteAsync(ClickRequest request, CancellationToken ct)
    {
        var clickPaydocId = request.ClickPaydocId
            ?? throw ClickApiException.BadRequest("So'rovda `click_paydoc_id` yo'q.");

        if (!long.TryParse(request.MerchantPrepareId, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var merchantPrepareId))
        {
            throw ClickApiException.TransactionNotFound("So'rovda `merchant_prepare_id` yo'q yoki noto'g'ri.");
        }

        var transaction = await _db.ClickTransactions.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == merchantPrepareId, ct)
            ?? throw ClickApiException.TransactionNotFound(
                $"`merchant_prepare_id`={merchantPrepareId} bo'yicha tranzaksiya topilmadi.");

        // `merchant_prepare_id` — ketma-ket raqam: `click_paydoc_id` ham
        // tekshiriladi, aks holda ID ni taxmin qilib begona to'lovni yopish mumkin edi.
        if (transaction.ClickPaydocId != clickPaydocId)
        {
            throw ClickApiException.TransactionNotFound(
                $"`merchant_prepare_id`={merchantPrepareId} boshqa to'lovga tegishli.");
        }

        if (transaction.State == ClickTransactionState.Cancelled)
            throw ClickApiException.Cancelled("Tranzaksiya avval bekor qilingan.");
        if (transaction.State == ClickTransactionState.Confirmed)
            throw ClickApiException.AlreadyPaid($"To'lov allaqachon tasdiqlangan ({transaction.ConfirmedAt:u}).");

        // Hujjat: CLICK manfiy `error` yuborsa to'lov bekor qilinadi va `-9` qaytadi.
        // Buyurtma `pending` qoladi — foydalanuvchi qayta to'lashi mumkin.
        if (request.Error is < 0)
        {
            var errorCode = request.Error.Value;
            await _db.ClickTransactions
                .Where(x => x.Id == transaction.Id && x.State == ClickTransactionState.Prepared)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.State, ClickTransactionState.Cancelled)
                    .SetProperty(x => x.CancelledAt, DateTime.UtcNow)
                    .SetProperty(x => x.CancelErrorCode, errorCode), ct);
            throw ClickApiException.Cancelled($"CLICK to'lovni `error`={errorCode} bilan bekor qildi.");
        }

        var amount = ReadAmount(request);
        if (amount != transaction.Amount)
        {
            throw ClickApiException.IncorrectAmount(
                $"Complete summasi Prepare'dagidan farq qiladi: {amount} ≠ {transaction.Amount}.");
        }

        await using (var tx = await _db.Database.BeginTransactionAsync(ct))
        {
            // Bitta `click_paydoc_id` = bitta to'lov, lekin u uchun bir nechta
            // urinish (`attempt_trans_id`) tayyorlangan bo'lishi mumkin. Ulardan
            // biri tasdiqlangan bo'lsa, qolganlari pulni IKKINCHI marta hisobga
            // qo'shmasligi kerak. (Bir vaqtda kelgan ikki Complete ni qisman
            // unikal indeks `ux_click_transactions_paydoc_confirmed` to'xtatadi.)
            var paydocConfirmed = await _db.ClickTransactions.AnyAsync(
                x => x.ClickPaydocId == clickPaydocId && x.State == ClickTransactionState.Confirmed, ct);
            if (paydocConfirmed)
            {
                throw ClickApiException.AlreadyPaid(
                    $"`click_paydoc_id`={clickPaydocId} boshqa urinish bilan tasdiqlangan.");
            }

            // Holat o'tishi atomar: bir vaqtda kelgan ikkinchi Complete 0 qator oladi
            int confirmed;
            try
            {
                confirmed = await _db.ClickTransactions
                    .Where(x => x.Id == transaction.Id && x.State == ClickTransactionState.Prepared)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(x => x.State, ClickTransactionState.Confirmed)
                        .SetProperty(x => x.ConfirmedAt, DateTime.UtcNow), ct);
            }
            catch (Exception ex) when (ex.GetBaseException() is Npgsql.PostgresException { SqlState: "23505" })
            {
                throw ClickApiException.AlreadyPaid(
                    $"`click_paydoc_id`={clickPaydocId} parallel so'rovda tasdiqlangan.");
            }

            if (confirmed == 0)
            {
                await tx.RollbackAsync(ct);
                throw ClickApiException.AlreadyPaid("To'lov parallel so'rovda tasdiqlangan.");
            }

            var applied = await _billing.ApplyPaidOrderAsync(transaction.OrderId, ct);
            if (!applied)
            {
                // Buyurtma allaqachon yopilgan (ikki Prepare deyarli bir vaqtda
                // o'tgan). CLICK pulni yechib bo'lgan — u YO'QOLMASIN: balansga
                // oddiy to'ldirish sifatida tushadi va jurnalda ko'rinadi.
                await _billing.CreditDuplicatePaymentAsync(transaction.OrderId, transaction.Amount, ct);
                _logger.LogWarning(
                    "CLICK Complete: buyurtma {OrderId} allaqachon yopilgan — {Amount} balansga tushirildi",
                    transaction.OrderId, transaction.Amount);
            }

            await tx.CommitAsync(ct);
        }

        _logger.LogInformation(
            "CLICK Complete: buyurtma={OrderId} summa={Amount} click_paydoc_id={PaydocId} tasdiqlandi",
            transaction.OrderId, transaction.Amount, clickPaydocId);

        var order = await _db.BillingOrders.AsNoTracking().FirstAsync(o => o.Id == transaction.OrderId, ct);
        return new ClickCompleteResponse
        {
            ClickPaydocId = clickPaydocId,
            AttemptTransId = request.AttemptTransId ?? transaction.AttemptTransId,
            // `merchant_confirm_id` — buyurtma raqami: hisob-kitob shu bo'yicha qidiriladi
            MerchantConfirmId = order.Id,
            Error = ClickError.Success,
            ErrorNote = ClickError.Note(ClickError.Success),
            Params = await BuildOrderParamsAsync(order, AccountKeyOf(request), ct)
        };
    }

    // ── Tekshiruvlar ────────────────────────────────────────────────────────

    private static void EnsureAction(ClickRequest request, int? expectedAction)
    {
        if (expectedAction is not null) return;

        if (request.Action is null)
            throw ClickApiException.BadRequest("So'rovda `action` yo'q.");

        if (request.Action is not (ClickAction.GetInfo or ClickAction.Prepare or ClickAction.Complete))
        {
            throw ClickApiException.ActionNotFound(
                $"`action`={request.Action} amalga oshirilmagan (faqat 0, 1, 2).");
        }
    }

    private void EnsureServiceId(ClickRequest request)
    {
        if (!_options.VerifyServiceId || string.IsNullOrWhiteSpace(_options.ServiceId)) return;

        if (!string.Equals(request.ServiceId?.Trim(), _options.ServiceId.Trim(), StringComparison.Ordinal))
            throw ClickApiException.BadRequest($"Kutilmagan `service_id`: {request.ServiceId ?? "(yo'q)"}.");
    }

    private static void EnsureOrderPayable(BillingOrder order)
    {
        if (order.Status == BillingOrderStatus.Paid)
            throw ClickApiException.AlreadyPaid($"Buyurtma {order.Id} allaqachon to'langan.");
        if (order.Status != BillingOrderStatus.Pending)
            throw ClickApiException.Cancelled($"Buyurtma {order.Id} bekor qilingan.");
        if (order.ExpiresAt <= DateTime.UtcNow)
            throw ClickApiException.Cancelled($"Buyurtma {order.Id} muddati o'tgan.");
    }

    // ── Yordamchilar ────────────────────────────────────────────────────────

    /// <summary>`params` dagi buyurtma raqami bo'yicha buyurtmani topadi.</summary>
    private async Task<BillingOrder> ResolveOrderAsync(ClickRequest request, CancellationToken ct)
    {
        long? orderId = null;
        foreach (var name in AccountParamNames())
        {
            var raw = request.ReadParam(name);
            if (raw is null) continue;
            if (long.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                && parsed > 0)
            {
                orderId = parsed;
                break;
            }
        }

        if (orderId is null)
        {
            throw ClickApiException.UserNotFound(
                $"`params.{_options.AccountParam}` da buyurtma raqami yo'q.");
        }

        return await _db.BillingOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId, ct)
            ?? throw ClickApiException.UserNotFound($"Buyurtma {orderId} topilmadi.");
    }

    /// <summary>
    /// Buyurtma raqami CLICK so'rovida QAYSI kalit bilan kelgan — javobda
    /// aynan shu kalit bilan qaytariladi (kabinetdagi nom bizdagi
    /// sozlamadan farq qilsa ham CLICK o'z maydonini topadi).
    /// </summary>
    private string AccountKeyOf(ClickRequest request)
    {
        foreach (var name in AccountParamNames())
        {
            if (request.ReadParam(name) is not null)
                return request.ParamName(name) ?? name;
        }

        return _options.AccountParam;
    }

    private IEnumerable<string> AccountParamNames()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(_options.AccountParam) && seen.Add(_options.AccountParam))
            yield return _options.AccountParam;

        foreach (var alias in _options.AccountParamAliases ?? [])
        {
            if (!string.IsNullOrWhiteSpace(alias) && seen.Add(alias))
                yield return alias;
        }
    }

    /// <summary>`params.amount` — so'mda (CLICK tiyinda EMAS, so'mda yuboradi).</summary>
    private decimal ReadAmount(ClickRequest request)
    {
        var raw = request.ReadParam(_options.AmountParam)
            ?? throw ClickApiException.IncorrectAmount($"`params.{_options.AmountParam}` yo'q.");

        if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) || amount <= 0)
            throw ClickApiException.IncorrectAmount($"Summani o'qib bo'lmadi: `{raw}`.");

        return amount;
    }

    /// <summary>
    /// CLICK ekranida ko'rinadigan ma'lumot: klinika nomi (`full_name`) va
    /// buyurtma raqami. Balans ATAYLAB yo'q — raqamni bilgan begona odamga
    /// klinikaning moliyaviy holati ochilmasin.
    /// </summary>
    private async Task<Dictionary<string, object?>> BuildOrderParamsAsync(
        BillingOrder order, string accountKey, CancellationToken ct)
    {
        var clinicName = await _db.Clinics.AsNoTracking()
            .Where(c => c.Id == order.ClinicId).Select(c => c.ClinicName).FirstOrDefaultAsync(ct);

        var result = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["full_name"] = string.IsNullOrWhiteSpace(clinicName) ? null : clinicName.Trim(),
            ["account"] = order.Id.ToString(CultureInfo.InvariantCulture),
        };

        if (!result.ContainsKey(accountKey))
            result[accountKey] = order.Id.ToString(CultureInfo.InvariantCulture);

        return result;
    }

    private static ClickPrepareResponse BuildPrepareOk(
        ClickRequest request, long merchantPrepareId, Dictionary<string, object?>? parameters) =>
        new()
        {
            ClickPaydocId = request.ClickPaydocId ?? 0,
            AttemptTransId = request.AttemptTransId ?? 0,
            MerchantPrepareId = merchantPrepareId,
            Error = ClickError.Success,
            ErrorNote = ClickError.Note(ClickError.Success),
            Params = parameters
        };

    /// <summary>
    /// Xato javobini so'ralgan metod SHAKLIDA yig'adi: Getinfo javobida
    /// `click_paydoc_id` bo'lmaydi, Prepare/Complete javobida bo'lishi shart.
    /// </summary>
    private static object BuildError(int? action, ClickRequest request, int code) => action switch
    {
        ClickAction.GetInfo => new ClickGetInfoResponse
        {
            Error = code,
            ErrorNote = ClickError.Note(code)
        },
        ClickAction.Complete => new ClickCompleteResponse
        {
            ClickPaydocId = request.ClickPaydocId ?? 0,
            AttemptTransId = request.AttemptTransId ?? 0,
            Error = code,
            ErrorNote = ClickError.Note(code)
        },
        _ => new ClickPrepareResponse
        {
            ClickPaydocId = request.ClickPaydocId ?? 0,
            AttemptTransId = request.AttemptTransId ?? 0,
            Error = code,
            ErrorNote = ClickError.Note(code)
        }
    };

    private static string DescribeAction(int? action) => action switch
    {
        ClickAction.GetInfo => "Getinfo",
        ClickAction.Prepare => "Prepare",
        ClickAction.Complete => "Complete",
        null => "(action yo'q)",
        _ => $"action={action}"
    };
}
