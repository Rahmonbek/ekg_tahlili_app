using EkgAnalyzerApi.Services.Billing;
using Microsoft.AspNetCore.Mvc;

namespace EkgAnalyzerApi.Services;

/// <summary>
/// Tahlil yuklash proksi endpointlari (EKG/Holter/SMAD/Lab/tibbiy xulosa)
/// uchun umumiy tekshiruvlar.
/// </summary>
public static class AnalysisUploadGuard
{
    public const string TooLargeMessage = "Fayllar jami hajmi juda katta";

    public const string IdentityMissingMessage =
        "Foydalanuvchining klinikasi yoki shifokor profili aniqlanmadi — tahlil yuklab bo'lmaydi";

    /// <summary>
    /// `clinic_id` va `created_doctor_id` ni JWT egasidan oladi (L-03).
    /// Ilgari ular frontend formasidan o'zgarishsiz Python ga ketardi va
    /// istalgan foydalanuvchi tahlilni boshqa klinika nomidan yarata olardi.
    /// Klinika yoki shifokor profili bo'lmasa <c>null</c> (chaqiruvchi 403 qaytaradi).
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, string>?> GetIdentityOverridesAsync(
        ICurrentUser currentUser, CancellationToken ct = default)
    {
        var clinicId = await currentUser.GetClinicIdAsync(ct);
        var doctorId = await currentUser.GetDoctorIdAsync(ct);
        if (clinicId == null || doctorId == null)
            return null;

        return new Dictionary<string, string>
        {
            ["clinic_id"] = clinicId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["created_doctor_id"] = doctorId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
    }

    /// <summary>
    /// Tarif limiti / kredit tekshiruvi (CLAUDE.md «Tariflar va to'lov»).
    ///
    /// Yangi tahlil (`rerunAnalysisId == null`) — limitdan (yoki balansdan)
    /// bitta birlik band qilinadi. Mavjud tahlilni qayta yuborish — FAQAT
    /// xato bilan tugagan (`isFailed`) va avval hisoblangan bo'lsa bepul.
    ///
    /// `Blocked != null` — chaqiruvchi shu javobni (402) qaytaradi. Aks holda
    /// `Scope` `await using` bilan ushlanadi va tahlil haqiqatan yaratilganda
    /// `Scope.Confirm(id)` chaqiriladi; chaqirilmasa band qilingan birlik qaytadi.
    /// </summary>
    public static Task<(BillingScope Scope, ObjectResult? Blocked)> BeginBillingAsync(
        HttpContext httpContext, string analysisType, int? rerunAnalysisId = null, bool isFailed = false) =>
        RunBillingAsync(httpContext, analysisType, (billing, clinicId, userId) => rerunAnalysisId == null
            ? billing.BeginAsync(clinicId, userId, analysisType)
            : billing.BeginRerunAsync(clinicId, userId, analysisType, rerunAnalysisId.Value, isFailed));

    /// <summary>
    /// Xato bilan tugagan yozuvlar O'RNIGA yaratilgan yangi yozuv (kompleks
    /// AI): eski yozuvning hisobi bo'lsa yangisiga ko'chadi — bepul.
    /// </summary>
    public static Task<(BillingScope Scope, ObjectResult? Blocked)> BeginBillingReplacementAsync(
        HttpContext httpContext, string analysisType, int newAnalysisId, IReadOnlyCollection<int> failedIds) =>
        RunBillingAsync(httpContext, analysisType, (billing, clinicId, userId) =>
            billing.BeginReplacementAsync(clinicId, userId, analysisType, newAnalysisId, failedIds));

    private static async Task<(BillingScope Scope, ObjectResult? Blocked)> RunBillingAsync(
        HttpContext httpContext, string analysisType,
        Func<BillingService, int, int?, Task<BillingScope>> begin)
    {
        var services = httpContext.RequestServices;
        var currentUser = services.GetRequiredService<ICurrentUser>();
        var clinicId = await currentUser.GetClinicIdAsync(httpContext.RequestAborted);
        if (clinicId == null) return (BillingScope.None, null);

        var billing = services.GetRequiredService<BillingService>();
        int? userId = currentUser.UserId > 0 ? currentUser.UserId : null;
        try
        {
            return (await begin(billing, clinicId.Value, userId), null);
        }
        catch (BillingRequiredException ex)
        {
            return (BillingScope.None, BillingGate.PaymentRequired(ex));
        }
        catch (Exception ex) when (!billing.Options.Enforced)
        {
            // To'lov majburiy bo'lmagan rejimda hisob-kitobdagi nosozlik (masalan,
            // migratsiya hali o'tmagan) tahlil yuklashni TO'XTATMASLIGI kerak.
            services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(AnalysisUploadGuard))
                .LogError(ex, "Billing: {Type} tahlilini hisobga olib bo'lmadi (to'lov majburiy emas — o'tkazib yuborildi)",
                    analysisType);
            return (BillingScope.None, null);
        }
    }

    /// <summary>
    /// AI xizmati so'rovni QABUL QILGAN, lekin javobi kutilgan vaqtda kelmagan
    /// (HttpClient vaqti tugadi): tahlil fonda davom etadi, shuning uchun
    /// birlik qaytarilmaydi. Xato bilan tugasa — qayta yuborish baribir bepul.
    /// Faqat ID si ma'lum (mavjud) tahlil uchun; ulanib bo'lmagan holatda
    /// (<see cref="HttpRequestException"/>) birlik odatdagidek qaytadi.
    /// </summary>
    public static void KeepUnitOnTimeout(Exception ex, BillingScope scope, int analysisId)
    {
        if (ex is OperationCanceledException) scope.Confirm(analysisId);
    }

    public static ObjectResult IdentityForbidden() =>
        new(new { message = IdentityMissingMessage }) { StatusCode = StatusCodes.Status403Forbidden };

    /// <summary>
    /// So'rov hajmi chegaradan oshganmi (L-21). Kestrel `RequestSizeLimit` dan
    /// oshganda <see cref="BadHttpRequestException"/> (413), multipart
    /// bo'lim chegarasidan oshganda <see cref="InvalidDataException"/> chiqaradi.
    /// Ilgari ikkalasi ham umumiy catch'ga tushib, chalg'ituvchi
    /// "AI xizmati bilan bog'lanib bo'lmadi" (502) qaytarilardi.
    /// </summary>
    public static bool IsRequestTooLarge(Exception ex) => ex switch
    {
        BadHttpRequestException bad => bad.StatusCode == StatusCodes.Status413PayloadTooLarge,
        InvalidDataException data => data.Message.Contains("limit", StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    public static ObjectResult TooLarge() =>
        new(new { message = TooLargeMessage }) { StatusCode = StatusCodes.Status413PayloadTooLarge };
}
