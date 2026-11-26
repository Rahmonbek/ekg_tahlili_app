using System.Globalization;
using Microsoft.Extensions.Options;

namespace EkgAnalyzerApi.Services.Click;

/// <summary>
/// `appsettings.json` dagi "Click" bo'limi. Maxfiy qiymatlar faqat
/// konfiguratsiyadan (production'da `Click__SecretKey` kabi muhit
/// o'zgaruvchilaridan) o'qiladi — kodda zaxira qiymat yo'q.
///
/// CLICK merchant kabinetida BU loyiha uchun ALOHIDA servis ochiladi
/// ("Advanced Shop" sxemasi — `nmed_consultation` dagi bilan bir xil) va
/// quyidagi manzillar ko'rsatiladi:
///   Getinfo  : https://{api}/api/payments/click/getinfo
///   Prepare  : https://{api}/api/payments/click/prepare
///   Complete : https://{api}/api/payments/click/complete
/// Kabinet bitta manzilni qabul qilsa — https://{api}/api/payments/click
/// (`action` bo'yicha o'zi taqsimlaydi).
///
/// Hisob maydoni (`params` dagi) — BUYURTMA RAQAMI (`billing_orders.id`),
/// konsultatsiya loyihasidagidek telefon raqami emas.
/// </summary>
public class ClickOptions
{
    public const string SectionName = "Click";

    /// <summary>Servis identifikatori (`service_id`).</summary>
    public string ServiceId { get; set; } = string.Empty;

    /// <summary>Merchant ID — faqat to'lov havolasini yig'ishda kerak, imzoda qatnashmaydi.</summary>
    public string MerchantId { get; set; } = string.Empty;

    public string MerchantUserId { get; set; } = string.Empty;

    /// <summary>SECRET_KEY — `sign_string` shu kalit bilan tekshiriladi.</summary>
    public string SecretKey { get; set; } = string.Empty;

    /// <summary>
    /// `params` obyektidagi buyurtma raqami maydonining nomi — CLICK
    /// kabinetida servis parametri qanday nomlangan bo'lsa, AYNAN shunday.
    /// </summary>
    public string AccountParam { get; set; } = "order_id";

    /// <summary>Kabinetdagi nom bizdagidan farq qilsa ham topilsin.</summary>
    public string[] AccountParamAliases { get; set; } =
        ["order_id", "account", "contract", "transaction_param", "merchant_trans_id", "invoice",
         "order", "invoice_id", "personal_account", "login", "phone_num"];

    /// <summary>`params` dagi summa maydonining nomi (CLICK standarti — `amount`).</summary>
    public string AmountParam { get; set; } = "amount";

    /// <summary>
    /// Imzoni (`sign_string`) tekshirish. CLICK imzo yuborsa — `true` qiling.
    ///
    /// DIQQAT: o'chiq va `AllowedIps` bo'sh bo'lsa, manzilni bilgan har kim
    /// soxta Prepare+Complete yuborib buyurtmani "to'langan" qila oladi.
    /// Production'da ikkalasidan kamida bittasi SHART — aks holda
    /// <see cref="IsSecured"/> `false` va ilova ishga tushganda ogohlantiradi.
    /// </summary>
    public bool VerifySignature { get; set; }

    /// <summary>
    /// CLICK serverlarining IP manzillari yoki CIDR tarmoqlari. Bo'sh
    /// bo'lmasa, boshqa manzildan kelgan so'rov `-1` bilan rad etiladi.
    /// Teskari proksi (nginx) ortida `ForwardedHeaders` sozlangan bo'lishi
    /// kerak — aks holda bu yerga proksining manzili keladi.
    /// </summary>
    public string[] AllowedIps { get; set; } = [];

    /// <summary>
    /// Himoyasiz (na imzo, na IP ro'yxati) holatda ham Prepare/Complete ni
    /// qabul qilish. Standart `false`: aks holda `ServiceId` + `SecretKey`
    /// kiritilib, himoya unutilgan serverda istalgan klinika admini soxta
    /// Prepare+Complete bilan o'ziga bepul tarif yoqa olardi. Faqat CLICK
    /// bilan ulanishni sinash vaqtida, vaqtincha `true` qilinadi.
    /// </summary>
    public bool AllowUnsecured { get; set; }

    /// <summary>`service_id` mosligini tekshirish.</summary>
    public bool VerifyServiceId { get; set; } = true;

    /// <summary>
    /// To'lovdan keyin foydalanuvchi qaytadigan sahifa (`return_url`),
    /// masalan `https://nmed.uz/billing`. Buyurtma raqami `?order=` bilan
    /// qo'shiladi. Bo'sh bo'lsa — so'rovdagi `Origin` dan olinadi.
    /// </summary>
    public string ReturnUrl { get; set; } = string.Empty;

    /// <summary>Ixtiyoriy `card_type` (`uzcard` yoki `humo`).</summary>
    public string CardType { get; set; } = string.Empty;

    public const string CheckoutBaseUrl = "https://my.click.uz/services/pay";

    /// <summary>CLICK chaqiruvlarini qabul qila olamizmi (kalit va servis ID bor).</summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(SecretKey) && !string.IsNullOrWhiteSpace(ServiceId);

    /// <summary>
    /// To'lov havolasini yig'a olamizmi. Himoyasiz sozlamada — yo'q:
    /// foydalanuvchi CLICK sahifasiga borib, to'lovi bizda rad etilmasin.
    /// </summary>
    public bool CanCheckout =>
        IsConfigured && !string.IsNullOrWhiteSpace(MerchantId) && AcceptsPayments;

    /// <summary>Prepare/Complete qabul qilinadimi (himoya bor yoki ataylab o'chirilgan).</summary>
    public bool AcceptsPayments => IsSecured || AllowUnsecured;

    /// <summary>Soxta chaqiruvlardan himoya bormi (imzo yoki IP ro'yxati).</summary>
    public bool IsSecured =>
        VerifySignature || AllowedIps.Any(x => !string.IsNullOrWhiteSpace(x));

    /// <summary>Manzil ruxsat etilganmi. Ro'yxat bo'sh bo'lsa — hammasi.</summary>
    public bool IsIpAllowed(System.Net.IPAddress? address)
    {
        var entries = AllowedIps.Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
        if (entries.Length == 0) return true;
        if (address is null) return false;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();

        foreach (var raw in entries)
        {
            var entry = raw.Trim();
            if (entry.Contains('/'))
            {
                if (System.Net.IPNetwork.TryParse(entry, out var network) && network.Contains(address))
                    return true;
            }
            else if (System.Net.IPAddress.TryParse(entry, out var single) && single.Equals(address))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// CLICK to'lov sahifasiga olib boruvchi havola ("Кнопка оплаты — с переходом"):
/// https://my.click.uz/services/pay?service_id=..&amp;merchant_id=..&amp;amount=N.NN
///     &amp;transaction_param={buyurtma raqami}&amp;return_url=..
/// Karta ma'lumotlari faqat CLICK tomonida kiritiladi.
/// </summary>
public class ClickCheckoutLinkBuilder
{
    private readonly ClickOptions _options;

    public ClickCheckoutLinkBuilder(IOptions<ClickOptions> options) => _options = options.Value;

    public bool IsConfigured => _options.CanCheckout;

    public string Build(long orderId, decimal amountUzs, string? returnUrl)
    {
        if (!IsConfigured)
        {
            throw new InvalidOperationException(
                "Click sozlanmagan: Click:ServiceId, Click:MerchantId va Click:SecretKey to'ldirilishi kerak.");
        }

        var query = new List<KeyValuePair<string, string>>
        {
            new("service_id", _options.ServiceId.Trim()),
            new("merchant_id", _options.MerchantId.Trim()),
            // Hujjat: "Сумма транзакции (формат N.NN)"
            new("amount", amountUzs.ToString("0.00", CultureInfo.InvariantCulture)),
            new("transaction_param", orderId.ToString(CultureInfo.InvariantCulture)),
        };

        if (!string.IsNullOrWhiteSpace(_options.MerchantUserId))
            query.Add(new("merchant_user_id", _options.MerchantUserId.Trim()));

        if (!string.IsNullOrWhiteSpace(returnUrl))
            query.Add(new("return_url", returnUrl.Trim()));

        if (!string.IsNullOrWhiteSpace(_options.CardType))
            query.Add(new("card_type", _options.CardType.Trim().ToLowerInvariant()));

        var encoded = string.Join('&', query.Select(x => $"{x.Key}={Uri.EscapeDataString(x.Value)}"));
        return $"{ClickOptions.CheckoutBaseUrl}/?{encoded}";
    }
}
