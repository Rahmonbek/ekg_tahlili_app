using EkgAnalyzerApi.Constants;
using EkgAnalyzerApi.Data;
using EkgAnalyzerApi.Services;
using EkgAnalyzerApi.Hubs;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using Microsoft.AspNetCore.RateLimiting;
using EkgAnalyzerApi.Middleware;
using System.Net;


var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers(options =>
{
    // Teskari sana oralig'i (dateFrom > dateTo) ilgari bo'sh ro'yxat
    // qaytarardi va foydalanuvchi "ma'lumot yo'qolibdi" deb o'ylardi.
    // Filtr global: o'ndan ortiq endpoint va kelajakdagilar ham qamraladi.
    options.Filters.Add<EkgAnalyzerApi.Filters.DateRangeValidationFilter>();
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<HolterAnalyseService>();
builder.Services.AddScoped<SmadAnalyseService>();
builder.Services.AddScoped<PatcientService>();
builder.Services.AddScoped<AnalysisDeletionService>(); // T-027 yumshoq o'chirish
// T-044: muzlab qolgan tahlillarni xatolik holatiga o'tkazuvchi fon xizmati
builder.Services.AddHostedService<StuckAnalysisWatchdog>();
// AI provayderi ishlamay qolganda administratorga xabar beradi (T-028).
// Ilgari yaroqsiz kalit bilan barcha tahlillar jimgina xatolik bilan
// tugardi va buni hech kim bilmasdi.
builder.Services.AddHostedService<AiProviderWatchdog>();
builder.Services.AddScoped<LabAnalyseService>();
builder.Services.AddScoped<DoctorService>();
builder.Services.AddScoped<ECGAnalyseService>();
builder.Services.AddScoped<CombinedAnalysisService>();
// Yangi tahlil tugaganda bemorning barcha tahlillaridan avtomatik kompleks
// AI xulosasi yaratadi (`AutoCombined:*` sozlamalari)
builder.Services.AddHostedService<AutoCombinedAnalysisWorker>();
builder.Services.AddScoped<DischargeSummaryService>();  // Vipiska (chiqarish epikrizi)
// Klinika laboratoriya statistikasi va xavf signallari (klinik qoidalar
// spetsifikatsiyasi; `LabRules:*` sozlamalari)
builder.Services.AddScoped<EkgAnalyzerApi.Services.LabStatistics.LabStatisticsService>();
builder.Services.AddScoped<EkgAnalyzerApi.Services.LabRules.LabSignalsService>();
builder.Services.AddScoped<EkgAnalyzerApi.Services.LabRules.LabRuleEngine>();
builder.Services.AddHostedService<EkgAnalyzerApi.Services.LabRules.LabRuleWorker>();
builder.Services.AddScoped<MedicalDiagnoseService>();
builder.Services.AddScoped<UserService>();
builder.Services.AddScoped<IEmailService, EmailService>();
builder.Services.AddHttpClient<ISmsService, EskizSmsService>();
builder.Services.AddScoped<TokenService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, CurrentUserService>();
builder.Services.AddScoped<ClinicService>();;
builder.Services.AddScoped<PythonApiProxyService>();
// reCAPTCHA v3 tekshiruvi: login/ro'yxatdan o'tish va landing EKG demo
builder.Services.AddScoped<ReCaptchaVerifier>();
builder.Services.AddScoped<AuditLogService>();
builder.Services.AddScoped<ParasitologyAnalyseService>();
builder.Services.AddScoped<DashboardService>();
builder.Services.AddScoped<DashboardOverviewService>();
builder.Services.AddScoped<SuperAdminService>();   // SuperAdmin kabineti (tasks-superadmin.md)
// Tariflar, oylik limit, kredit balansi va CLICK to'lovi (`Billing:*`, `Click:*`)
builder.Services.Configure<EkgAnalyzerApi.Services.Billing.BillingOptions>(
    builder.Configuration.GetSection(EkgAnalyzerApi.Services.Billing.BillingOptions.SectionName));
builder.Services.Configure<EkgAnalyzerApi.Services.Click.ClickOptions>(
    builder.Configuration.GetSection(EkgAnalyzerApi.Services.Click.ClickOptions.SectionName));
builder.Services.AddScoped<EkgAnalyzerApi.Services.Billing.BillingService>();
builder.Services.AddScoped<EkgAnalyzerApi.Services.Click.ClickMerchantApiService>();
builder.Services.AddScoped<EkgAnalyzerApi.Services.Click.ClickCheckoutLinkBuilder>();
builder.Services.AddSingleton<IFileStorage, FileStorageService>();
builder.Services.AddScoped<DocumentVerificationService>();
builder.Services.AddScoped<PdfReportService>();     // PDF hisobot generatsiyasi
builder.Services.AddSingleton<EncryptionService>(); // AES-256 shifrlash
builder.Services.AddSingleton<IVideoCallConnectionService, VideoCallConnectionService>();
builder.Services.AddSingleton<AnalysisProgressTracker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<AnalysisProgressTracker>());
builder.Services.AddScoped<IOnlineConsultationService, OnlineConsultationService>();
builder.Services.AddSingleton<IConsultationConnectionService, ConsultationConnectionService>();
builder.Services.AddHostedService<ConsultationExpiryService>();
builder.Services.AddSignalR();

// reCAPTCHA tekshiruvi uchun HttpClient — timeout bilan, socket exhaustion bo'lmasligi uchun
builder.Services.AddHttpClient("ReCaptcha", client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
});

// Python API proxy uchun HttpClient
builder.Services.AddHttpClient("PythonApi", client =>
{
    client.BaseAddress = new Uri(builder.Configuration["PythonApi:BaseUrl"] ?? "http://127.0.0.1:8000");
    client.Timeout = TimeSpan.FromMinutes(5); // AI tahlil uzoq davom etishi mumkin

    // Python tomonda `PROXY_SHARED_KEY` bilan BIR XIL qiymat: Python faqat shu
    // sarlavhali so'rovni qabul qiladi, ya'ni foydalanuvchi o'z tokeni bilan
    // .NET ni (tarif limiti, klinika tekshiruvi) chetlab Python ga bevosita
    // murojaat qila olmaydi. Bo'sh bo'lsa sarlavha yuborilmaydi.
    var proxyKey = builder.Configuration["PythonApi:ProxyKey"];
    if (!string.IsNullOrWhiteSpace(proxyKey))
        client.DefaultRequestHeaders.Add("X-Nmed-Proxy-Key", proxyKey.Trim());
});
// DbContext ulash
builder.Services.AddDbContext<MedDataDB>(options =>
{
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection"));

    // `EnableSensitiveDataLogging` HECH QACHON yoqilmasin (T-006): u SQL
    // parametrlarini — bemor passporti, tug'ilgan sanasi, telefon raqami —
    // loglarga ochiq yozadi. Bu yerda ataylab aniq o'chirib qo'yilgan,
    // shunda kelajakda kimdir "debug uchun" yoqib qo'ymasin.
    options.EnableSensitiveDataLogging(false);
});
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})

.AddJwtBearer(options =>
{
    // C6 talabi: production da HTTPS majburiy, faqat dev da o'chiriladi
    options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
    options.SaveToken = true;
    var jwtKey = builder.Configuration["Jwt:Key"];
    if (string.IsNullOrWhiteSpace(jwtKey))
    {
        throw new InvalidOperationException("Jwt:Key sozlanmagan. Productionda Jwt__Key environment variable orqali kiriting.");
    }
    var key = Encoding.UTF8.GetBytes(jwtKey);
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = builder.Configuration["Jwt:Issuer"],
        ValidateAudience = true,
        ValidAudience = builder.Configuration["Jwt:Audience"],
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(key),
        ValidateLifetime = true,
        ClockSkew = TimeSpan.Zero
    };
    // SignalR WebSocket ulanishlari token ni query string dan o'qiydi
    options.Events = new JwtBearerEvents
    {
        OnMessageReceived = context =>
        {
            var accessToken = context.Request.Query["access_token"];
            var path = context.HttpContext.Request.Path;

            // SignalR WebSocket uchun tokenni query string dan qabul qilamiz —
            // brauzer WebSocket ulanishida Authorization sarlavhasini yubora olmaydi.
            //
            // `/api/files` bu ro'yxatdan OLIB TASHLANDI: u endi
            // `[AllowAnonymous]` va token talab qilmaydi, frontend ham
            // havolaga token qo'shmaydi (Host.js:buildFileUrl).
            if (!string.IsNullOrEmpty(accessToken) && path.StartsWithSegments("/hubs"))
            {
                context.Token = accessToken;
            }

            return Task.CompletedTask;
        }
    };
});
builder.Services.AddRateLimiter(options => {
    options.RejectionStatusCode = 429; // Too Many Requests

    // Login/Register — 5 ta so'rov / 1 daqiqa (brute-force himoya)
    options.AddSlidingWindowLimiter("strict", opt => {
        opt.Window = TimeSpan.FromMinutes(1);
        opt.SegmentsPerWindow = 2;
        opt.PermitLimit = 5;
    });

    // AI tahlil endpointlar — 10 ta so'rov / 1 daqiqa
    options.AddSlidingWindowLimiter("ai-analysis", opt => {
        opt.Window = TimeSpan.FromMinutes(1);
        opt.SegmentsPerWindow = 2;
        opt.PermitLimit = 10;
    });

    // Umumiy API — 100 ta so'rov / 1 daqiqa
    options.AddSlidingWindowLimiter("general", opt => {
        opt.Window = TimeSpan.FromMinutes(1);
        opt.SegmentsPerWindow = 4;
        opt.PermitLimit = 100;
    });

    // Do'kon buyurtmasi (ochiq forma) — har bir IP dan 5 ta / 10 daqiqa.
    // Yuqoridagilardan farqli — IP bo'yicha bo'lingan: bir spamchi boshqa
    // mijozlarning buyurtmasini to'sib qo'ymasin.
    options.AddPolicy("shop-order", ctx => System.Threading.RateLimiting.RateLimitPartition.GetSlidingWindowLimiter(
        EkgAnalyzerApi.Helpers.ClientIp.Resolve(ctx)?.ToString() ?? "unknown",
        _ => new System.Threading.RateLimiting.SlidingWindowRateLimiterOptions
        {
            Window = TimeSpan.FromMinutes(10),
            SegmentsPerWindow = 5,
            PermitLimit = 5,
        }));

    // Landing EKG demo (loginsiz, har biri pullik AI chaqiruvi) — har bir IP dan
    // `EcgDemo:PerIpPerHour` ta / soat. Kunlik umumiy limit controllerda.
    var ecgDemoPerIp = Math.Max(1, builder.Configuration.GetValue("EcgDemo:PerIpPerHour", 5));
    options.AddPolicy("ecg-demo", ctx => System.Threading.RateLimiting.RateLimitPartition.GetSlidingWindowLimiter(
        EkgAnalyzerApi.Helpers.ClientIp.Resolve(ctx)?.ToString() ?? "unknown",
        _ => new System.Threading.RateLimiting.SlidingWindowRateLimiterOptions
        {
            Window = TimeSpan.FromHours(1),
            SegmentsPerWindow = 6,
            PermitLimit = ecgDemoPerIp,
        }));
});
// Rolga asoslangan avtorizatsiya siyosatlari.
// Ilgari rol tekshiruvi faqat frontendda edi — shifokor yoki hamshira
// boshqaruv endpointlarini to'g'ridan-to'g'ri chaqira olardi.
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(RoleConstants.PolicyClinicManager, p =>
        p.RequireClaim("roleId", RoleConstants.Admin.ToString(), RoleConstants.Director.ToString()));

    options.AddPolicy(RoleConstants.PolicyDoctorOnly, p =>
        p.RequireClaim("roleId", RoleConstants.Doctor.ToString()));

    options.AddPolicy(RoleConstants.PolicyNurseOnly, p =>
        p.RequireClaim("roleId", RoleConstants.Nurse.ToString()));

    options.AddPolicy(RoleConstants.PolicyMedicalStaff, p =>
        p.RequireClaim("roleId", RoleConstants.Doctor.ToString(), RoleConstants.Nurse.ToString()));

    options.AddPolicy(RoleConstants.PolicySuperAdmin, p =>
        p.RequireClaim("roleId", RoleConstants.SuperAdmin.ToString()));
});
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        var allowedOrigins =
            builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
            ?? builder.Configuration["Cors:AllowedOrigins"]?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            ?? builder.Configuration["AllowedOrigins"]?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            ?? Array.Empty<string>();

        allowedOrigins = allowedOrigins
            .Concat(new[]
            {
                "http://localhost:3000",
                "http://127.0.0.1:3000",
                "https://nmed.uz",
                "https://www.nmed.uz"
            })
            .Select(origin => origin.Trim().TrimEnd('/'))
            .Where(origin => !string.IsNullOrWhiteSpace(origin))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        policy.WithOrigins(allowedOrigins)
              .AllowAnyMethod()
              .AllowAnyHeader()
              .AllowCredentials();
    });
});

builder.WebHost.ConfigureKestrel(options =>
{
    var bindAddress = builder.Configuration["Kestrel:BindAddress"] ?? "0.0.0.0";
    var httpPort = builder.Configuration.GetValue<int?>("Kestrel:HttpPort") ?? 5000;
    var enableHttpsEndpoint = builder.Configuration.GetValue("Kestrel:EnableHttpsEndpoint", builder.Environment.IsDevelopment());
    var httpsPort = builder.Configuration.GetValue<int?>("Kestrel:HttpsPort") ?? 5001;

    var bindIp = bindAddress is "*" or "0.0.0.0"
        ? IPAddress.Any
        : IPAddress.Parse(bindAddress);

    options.Listen(bindIp, httpPort);

    if (enableHttpsEndpoint)
    {
        options.Listen(bindIp, httpsPort, listenOptions => listenOptions.UseHttps());
    }
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var services = scope.ServiceProvider;
    try
    {
        var context = services.GetRequiredService<MedDataDB>();
        if (context.Database.GetPendingMigrations().Any())
        {
            context.Database.Migrate();
        }
    }
    catch (Exception ex)
    {
        var logger = services.GetRequiredService<ILogger<Program>>();
        logger.LogError(ex, "Migration bajarishda xatolik yuz berdi. Server noto'g'ri holatda ishga tushgan bo'lishi mumkin.");
    }
}
// CLICK ulangan, lekin na imzo, na IP ro'yxati tekshirilmayapti: bunda
// Prepare/Complete rad etiladi (`ClickOptions.AcceptsPayments`) — sababi logda.
{
    var click = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<EkgAnalyzerApi.Services.Click.ClickOptions>>().Value;
    if (click.IsConfigured && !click.IsSecured)
    {
        app.Logger.LogWarning(click.AllowUnsecured
            ? "Click HIMOYASIZ ishlayapti (Click:AllowUnsecured=true) — soxta to'lov yuborish mumkin. Faqat sinov uchun!"
            : "Click sozlangan, lekin himoyasiz — to'lovlar QABUL QILINMAYDI: "
              + "Click:VerifySignature=true qiling yoki Click:AllowedIps ni to'ldiring.");
    }
}
if (app.Environment.IsDevelopment() || app.Configuration.GetValue("Swagger:Enabled", false))
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
// Global istisno ishlovchisi eng yuqorida — quyidagi barcha middleware
// va controller'lardagi ushlanmagan xatolarni ushlaydi.
app.UseGlobalExceptionHandling();
app.UseRouting();

// WebSocket qo'llab-quvvatlashi SignalR dan OLDIN yoqilishi kerak (T-065).
// Busiz brauzer har safar "Failed to start the transport 'WebSockets'"
// xatoligini beradi va SignalR uzoq so'rovga (long polling) tushib qoladi:
// "tahlil tayyor" bildirishnomasi kechikadi, video signalizatsiya
// ishonchsiz bo'ladi.
app.UseWebSockets();

app.UseCors("AllowAll");
app.UseRateLimiter(); // TT 4.1.6.3 — IP asosida so'rovlar cheklovi
app.UseAuthentication();
app.UseStaticFiles();
app.UseAuthorization();
app.UseAuditLogging(); // TT 4.1.6 — audit log middleware
app.MapControllers();
app.MapHub<VideoCallHub>("/hubs/videocall");
app.MapHub<EkgAnalyzerApi.Hubs.ConsultationHub>("/hubs/consultation");
app.MapHub<AnalysisHub>("/hubs/analysis");
app.Run();
