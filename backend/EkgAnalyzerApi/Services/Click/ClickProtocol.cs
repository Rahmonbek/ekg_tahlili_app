using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EkgAnalyzerApi.Services.Click;

/// <summary>
/// CLICK "Advanced Shop" protokoli: `action` kodlari.
/// Manba: docs.click.uz > Advanced Shop.
/// </summary>
public static class ClickAction
{
    /// Getinfo — to'lovdan oldin foydalanuvchiga ma'lumot ko'rsatish.
    public const int GetInfo = 0;
    /// Prepare — to'lovni tayyorlash va tekshirish.
    public const int Prepare = 1;
    /// Complete (hujjatda "Confirm") — to'lovni yakunlash.
    public const int Complete = 2;
    /// Check — to'lov holatini so'rash. Hozircha amalga oshirilmagan.
    public const int Check = 3;
    /// Compare — reestrni solishtirish. Hozircha amalga oshirilmagan.
    public const int Compare = 4;
}

/// <summary>
/// Postavshchik (biz) → CLICK xato kodlari. Kodlar ham, `error_note`
/// matnlari ham hujjatdagi "Коды ошибок (Поставщик → CLICK)" jadvalidan
/// AYNAN ko'chirilgan — CLICK tomonida ular qiymati bo'yicha tekshiriladi,
/// shuning uchun o'zgartirilmaydi va tarjima qilinmaydi.
/// </summary>
public static class ClickError
{
    public const int Success = 0;
    public const int SignCheckFailed = -1;
    public const int IncorrectAmount = -2;
    public const int ActionNotFound = -3;
    public const int AlreadyPaid = -4;
    public const int UserNotFound = -5;
    public const int TransactionNotFound = -6;
    public const int FailedToUpdateUser = -7;
    public const int BadRequest = -8;
    public const int TransactionCancelled = -9;

    /// <summary>Hujjatdagi `error_note` matni. Faqat inglizcha — CLICK shunday kutadi.</summary>
    public static string Note(int code) => code switch
    {
        Success => "Success",
        SignCheckFailed => "SIGN CHECK FAILED!",
        IncorrectAmount => "Incorrect parameter amount",
        ActionNotFound => "Action not found",
        AlreadyPaid => "Already paid",
        UserNotFound => "User does not exist by params",
        TransactionNotFound => "Transaction does not exist",
        FailedToUpdateUser => "Failed to update user",
        BadRequest => "Error in request from click",
        TransactionCancelled => "Transaction cancelled",
        _ => "Error"
    };
}

/// <summary>
/// Metodni to'xtatib, CLICK'ga xato kodi qaytaruvchi istisno.
/// `Reason` — faqat bizning jurnal uchun, CLICK'ga yuborilmaydi.
/// </summary>
public sealed class ClickApiException(int code, string reason) : Exception(reason)
{
    public int Code { get; } = code;
    public string Reason { get; } = reason;

    public static ClickApiException SignCheckFailed(string reason) => new(ClickError.SignCheckFailed, reason);
    public static ClickApiException IncorrectAmount(string reason) => new(ClickError.IncorrectAmount, reason);
    public static ClickApiException ActionNotFound(string reason) => new(ClickError.ActionNotFound, reason);
    public static ClickApiException AlreadyPaid(string reason) => new(ClickError.AlreadyPaid, reason);
    public static ClickApiException UserNotFound(string reason) => new(ClickError.UserNotFound, reason);
    public static ClickApiException TransactionNotFound(string reason) => new(ClickError.TransactionNotFound, reason);
    public static ClickApiException BadRequest(string reason) => new(ClickError.BadRequest, reason);
    public static ClickApiException Cancelled(string reason) => new(ClickError.TransactionCancelled, reason);
}

/// <summary>
/// CLICK so'rovining o'qilgan ko'rinishi.
///
/// MUHIM: `sign_string` ni hisoblash uchun qiymatlar JSON'da QANDAY
/// kelgan bo'lsa, shundayligicha kerak (`1000` va `1000.00` — turli
/// satrlar). Shuning uchun raqamli maydonlar `GetRawText()` bilan
/// olinadi va AYNAN shu satr imzoga qo'shiladi, hech qanday qayta
/// formatlash yo'q.
///
/// Tahlil hech qachon istisno tashlamaydi: xato so'rovga ham
/// `click_paydoc_id` va `attempt_trans_id` bilan javob qaytarish kerak
/// (hujjatdagi "Пример неуспешного ответа").
/// </summary>
public sealed class ClickRequest
{
    public long? ClickPaydocId { get; private init; }
    public long? AttemptTransId { get; private init; }
    public int? Action { get; private init; }

    /// Imzoda ishtirok etadigan xom (raw) satrlar.
    public string RawClickPaydocId { get; private init; } = string.Empty;
    public string RawAttemptTransId { get; private init; } = string.Empty;
    public string RawServiceId { get; private init; } = string.Empty;
    public string RawAction { get; private init; } = string.Empty;

    public string? ServiceId { get; private init; }
    public string? SignTime { get; private init; }
    public string? SignString { get; private init; }

    /// `merchant_prepare_id` — Complete so'rovida keladi.
    public string? MerchantPrepareId { get; private init; }

    /// <summary>
    /// CLICK yuborgan xato kodi. Manfiy bo'lsa — hujjat bo'yicha to'lov
    /// bekor qilinishi va `-9` bilan qaytarilishi kerak.
    /// </summary>
    public int? Error { get; private init; }

    /// `params` obyekti (bo'lmasa `Undefined`).
    public JsonElement Params { get; private init; }

    public static ClickRequest Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return new ClickRequest();
        }

        var serviceId = ReadRaw(root, "service_id");
        var signTime = ReadRaw(root, "sign_time");
        var signString = ReadRaw(root, "sign_string");
        var merchantPrepareId = ReadRaw(root, "merchant_prepare_id");

        return new ClickRequest
        {
            ClickPaydocId = ReadInt64(root, "click_paydoc_id"),
            AttemptTransId = ReadInt64(root, "attempt_trans_id"),
            Action = (int?)ReadInt64(root, "action"),
            Error = (int?)ReadInt64(root, "error"),
            RawClickPaydocId = ReadRaw(root, "click_paydoc_id"),
            RawAttemptTransId = ReadRaw(root, "attempt_trans_id"),
            RawServiceId = serviceId,
            RawAction = ReadRaw(root, "action"),
            ServiceId = string.IsNullOrWhiteSpace(serviceId) ? null : serviceId,
            SignTime = string.IsNullOrWhiteSpace(signTime) ? null : signTime,
            SignString = string.IsNullOrWhiteSpace(signString) ? null : signString,
            MerchantPrepareId = string.IsNullOrWhiteSpace(merchantPrepareId) ? null : merchantPrepareId,
            Params = root.TryGetProperty("params", out var p) ? p.Clone() : default,
        };
    }

    /// <summary>
    /// `params` dagi maydonni nomi bo'yicha o'qiydi. Registrga bog'liq
    /// emas — kabinetda `Phone_num` deb yozilgan bo'lsa ham topiladi.
    /// </summary>
    public string? ReadParam(string name)
    {
        if (Params.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var property in Params.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                var value = ScalarToString(property.Value);
                return string.IsNullOrWhiteSpace(value) ? null : value;
            }
        }

        return null;
    }

    /// `params` dagi maydon nomini CLICK yuborgan AYNI yozilishda qaytaradi
    /// (registrga bog'liq bo'lmagan qidiruv). Topilmasa `null`.
    public string? ParamName(string name)
    {
        if (Params.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var property in Params.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return property.Name;
            }
        }

        return null;
    }

    /// <summary>
    /// `params` obyektining BARCHA qiymatlari, kelgan tartibda ulangan
    /// holda. Hujjat: "params — все значения объекта params, переданные
    /// в исходном порядке". `JsonDocument` xususiyatlarni hujjatdagi
    /// tartibda beradi, shuning uchun tartib saqlanadi.
    /// </summary>
    public string ConcatParamValues()
    {
        if (Params.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        var builder = new StringBuilder();
        foreach (var property in Params.EnumerateObject())
        {
            builder.Append(ScalarToString(property.Value));
        }

        return builder.ToString();
    }

    /// <summary>
    /// JSON qiymatini imzo uchun satrga o'giradi. Raqam `GetRawText()`
    /// bilan olinadi: `1000` → "1000", `1000.50` → "1000.50", ya'ni
    /// CLICK yuborgan yozuv aynan saqlanadi. `null` → bo'sh satr.
    /// </summary>
    private static string ScalarToString(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? string.Empty,
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Null or JsonValueKind.Undefined => string.Empty,
        _ => value.GetRawText()
    };

    private static long? ReadInt64(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt64(out var number) => number,
            JsonValueKind.String when long.TryParse(value.GetString(), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null
        };
    }

    private static string ReadRaw(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) ? ScalarToString(value) : string.Empty;
}

/// <summary>
/// `sign_string` ni hisoblaydi va tekshiradi.
///
/// Hujjat (Prepare, Complete va Check uchun bir xil):
/// MD5(click_paydoc_id + attempt_trans_id + service_id + SECRET_KEY
///     + params + action + sign_time)
/// </summary>
public static class ClickSignature
{
    public static string Compute(ClickRequest request, string secretKey)
    {
        var raw = string.Concat(
            request.RawClickPaydocId,
            request.RawAttemptTransId,
            request.RawServiceId,
            secretKey,
            request.ConcatParamValues(),
            request.RawAction,
            request.SignTime ?? string.Empty);

        return Convert.ToHexString(
                System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes(raw)))
            .ToLowerInvariant();
    }

    /// <summary>
    /// Imzoni doimiy vaqtda solishtiradi (timing attack'ni yopish uchun).
    /// CLICK imzoni kichik harflarda yuboradi, katta harfli variant ham
    /// qabul qilinadi.
    /// </summary>
    public static bool Verify(ClickRequest request, string secretKey)
    {
        if (string.IsNullOrWhiteSpace(secretKey) || string.IsNullOrWhiteSpace(request.SignString))
        {
            return false;
        }

        var expected = Compute(request, secretKey);
        var actual = request.SignString.Trim().ToLowerInvariant();

        return expected.Length == actual.Length
            && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expected),
                Encoding.UTF8.GetBytes(actual));
    }
}

// ── Javob modellari ─────────────────────────────────────────────────────────
//
// Maydon nomlari va TARTIBI hujjatdagi misollarga mos. Nomlar
// `[JsonPropertyName]` bilan qat'iy belgilangan: loyihadagi global JSON
// siyosati (camelCase) o'zgarsa ham `click_paydoc_id` `clickPaydocId` ga
// aylanib ketmasligi kerak.

/// <summary>Getinfo javobi.</summary>
public sealed class ClickGetInfoResponse
{
    [JsonPropertyName("error")]
    public int Error { get; init; }

    [JsonPropertyName("error_note")]
    public string ErrorNote { get; init; } = string.Empty;

    [JsonPropertyName("params")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, object?>? Params { get; init; }
}

/// <summary>Prepare javobi.</summary>
public sealed class ClickPrepareResponse
{
    [JsonPropertyName("click_paydoc_id")]
    public long ClickPaydocId { get; init; }

    [JsonPropertyName("attempt_trans_id")]
    public long AttemptTransId { get; init; }

    [JsonPropertyName("merchant_prepare_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? MerchantPrepareId { get; init; }

    [JsonPropertyName("error")]
    public int Error { get; init; }

    [JsonPropertyName("error_note")]
    public string ErrorNote { get; init; } = string.Empty;

    [JsonPropertyName("params")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, object?>? Params { get; init; }
}

/// <summary>Complete (Confirm) javobi.</summary>
public sealed class ClickCompleteResponse
{
    [JsonPropertyName("click_paydoc_id")]
    public long ClickPaydocId { get; init; }

    [JsonPropertyName("attempt_trans_id")]
    public long AttemptTransId { get; init; }

    [JsonPropertyName("merchant_confirm_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? MerchantConfirmId { get; init; }

    [JsonPropertyName("error")]
    public int Error { get; init; }

    [JsonPropertyName("error_note")]
    public string ErrorNote { get; init; } = string.Empty;

    [JsonPropertyName("params")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, object?>? Params { get; init; }
}
