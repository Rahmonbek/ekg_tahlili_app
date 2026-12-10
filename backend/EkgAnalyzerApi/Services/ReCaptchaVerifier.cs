namespace EkgAnalyzerApi.Services;

/// <summary>
/// Google reCAPTCHA v3 tokenini tekshiradi (`ReCaptcha:SecretKey`).
///
/// Ilgari faqat `AuthController` ichida edi; landingdagi loginsiz EKG demo
/// (`EcgDemoController`) ham shu tekshiruvga tayanadi.
/// </summary>
public class ReCaptchaVerifier
{
    /// <summary>v3 balli shundan past bo'lsa so'rov bot deb hisoblanadi.</summary>
    public const double MinScore = 0.5;

    private readonly IConfiguration _configuration;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<ReCaptchaVerifier> _logger;

    public ReCaptchaVerifier(
        IConfiguration configuration, IHttpClientFactory httpClientFactory, ILogger<ReCaptchaVerifier> logger)
    {
        _configuration = configuration;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public bool IsConfigured => !string.IsNullOrEmpty(_configuration["ReCaptcha:SecretKey"]);

    /// <summary>
    /// Token haqiqiy va ball yetarli bo'lsa <c>true</c>. Kalit sozlanmagan,
    /// token bo'sh yoki Google javob bermasa — <c>false</c>.
    /// </summary>
    public async Task<bool> VerifyAsync(string? token)
    {
        if (string.IsNullOrEmpty(token)) return false;

        var secretKey = _configuration["ReCaptcha:SecretKey"];
        if (string.IsNullOrEmpty(secretKey)) return false;

        // IHttpClientFactory orqali: har chaqiruvda `new HttpClient()` yaratish
        // socket exhaustion (TIME_WAIT to'planishi) muammosiga olib keladi.
        var client = _httpClientFactory.CreateClient("ReCaptcha");

        try
        {
            var response = await client.PostAsync(
                $"https://www.google.com/recaptcha/api/siteverify?secret={secretKey}&response={Uri.EscapeDataString(token)}",
                null);

            if (!response.IsSuccessStatusCode) return false;

            var jsonString = await response.Content.ReadAsStringAsync();
            dynamic result = Newtonsoft.Json.JsonConvert.DeserializeObject(jsonString)!;

            // Google JSON boolean true qaytaradi (string "true" emas!)
            bool success = result.success == true;
            double score = result.score != null ? (double)result.score : 0.0;
            return success && score >= MinScore;
        }
        catch (Exception ex)
        {
            // Google javob bermasa so'rov cheksiz kutib qolmasin (timeout HttpClient da sozlangan)
            _logger.LogWarning(ex, "reCAPTCHA tekshiruvini bajarib bo'lmadi");
            return false;
        }
    }
}
