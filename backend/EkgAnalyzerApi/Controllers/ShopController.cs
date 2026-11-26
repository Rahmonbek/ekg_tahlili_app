using EkgAnalyzerApi.Data;
using EkgAnalyzerApi.Helpers;
using EkgAnalyzerApi.Models;
using EkgAnalyzerApi.Services;
using EkgAnalyzerApi.Services.Shop;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace EkgAnalyzerApi.Controllers;

/// <summary>
/// Online do'kon — ochiq `/shop` sahifasi (login talab qilinmaydi).
///
///  * `GET products` — katalog (narx, sotuvda bormi, ranglar).
///  * `POST orders` — buyurtma so'rovi: klinika nomi, F.I.Sh., telefon.
///    To'lov yo'q — SuperAdmin `/sa/shop` da ko'rib mijoz bilan bog'lanadi.
///    Spamdan himoya: IP bo'yicha cheklov (`shop-order`), yashirin "honeypot"
///    maydon, bir xil telefon+mahsulot uchun 10 daqiqada bitta so'rov.
/// </summary>
[ApiController]
[Route("api/shop")]
[AllowAnonymous]
public class ShopController : ControllerBase
{
    private const int MaxQuantity = 50;
    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromMinutes(10);

    private readonly MedDataDB _db;
    private readonly ICurrentUser _currentUser;
    private readonly ILogger<ShopController> _logger;

    public ShopController(MedDataDB db, ICurrentUser currentUser, ILogger<ShopController> logger)
    {
        _db = db;
        _currentUser = currentUser;
        _logger = logger;
    }

    public class CreateOrderRequest
    {
        public string? ProductCode { get; set; }
        public string? Color { get; set; }
        public int Quantity { get; set; } = 1;
        public string? ClinicName { get; set; }
        public string? FullName { get; set; }
        public string? Phone { get; set; }
        /// <summary>Yashirin maydon — odam to'ldirmaydi, bot to'ldiradi.</summary>
        public string? Website { get; set; }
    }

    [HttpGet("products")]
    [ResponseCache(Duration = 300)]
    public IActionResult Products() =>
        Ok(ShopCatalog.Products.OrderBy(p => p.SortOrder).Select(p => new
        {
            p.Code,
            p.Name,
            p.Price,
            p.Available,
            p.Colors,
        }));

    [HttpPost("orders")]
    [EnableRateLimiting("shop-order")]
    public async Task<IActionResult> CreateOrder([FromBody] CreateOrderRequest req, CancellationToken ct)
    {
        // Bot: xatoni ko'rsatmaymiz (aks holda maydonni bo'sh qoldirishni o'rganadi)
        if (!string.IsNullOrWhiteSpace(req.Website))
        {
            _logger.LogWarning("Do'kon: honeypot to'ldirilgan so'rov tashlandi");
            return Ok(new { id = 0L, duplicate = false });
        }

        var product = ShopCatalog.Find(req.ProductCode);
        if (product == null)
            return BadRequest(new { message = "Mahsulot topilmadi" });
        if (!product.Available)
            return BadRequest(new { message = "Bu mahsulot hali sotuvda yo'q" });

        var color = (req.Color ?? "").Trim().ToLowerInvariant();
        if (!product.Colors.Contains(color))
            return BadRequest(new { message = "Rang noto'g'ri tanlangan" });

        if (req.Quantity < 1 || req.Quantity > MaxQuantity)
            return BadRequest(new { message = $"Soni 1 dan {MaxQuantity} gacha bo'lishi kerak" });

        var clinicName = Clean(req.ClinicName);
        var fullName = Clean(req.FullName);
        if (clinicName.Length < 2 || clinicName.Length > 200)
            return BadRequest(new { message = "Klinika nomini kiriting" });
        if (fullName.Length < 3 || fullName.Length > 120)
            return BadRequest(new { message = "Ism va familiyani kiriting" });

        var phone = NormalizePhone(req.Phone);
        if (phone == null)
            return BadRequest(new { message = "Telefon raqami noto'g'ri" });

        // Ikki marta bosilgan tugma / sahifani yangilab qayta yuborish
        var since = DateTime.UtcNow - DuplicateWindow;
        var existing = await _db.ShopOrders.AsNoTracking()
            .Where(o => o.Phone == phone && o.ProductCode == product.Code && o.Color == color
                        && o.Status == ShopOrderStatus.New && o.CreatedAt >= since)
            .OrderByDescending(o => o.Id)
            .Select(o => (long?)o.Id)
            .FirstOrDefaultAsync(ct);
        if (existing != null)
            return Ok(new { id = existing.Value, duplicate = true });

        var order = new ShopOrder
        {
            ProductCode = product.Code,
            ProductName = product.Name,
            Color = color,
            Quantity = req.Quantity,
            UnitPrice = product.Price,
            TotalPrice = product.Price * req.Quantity,
            ClinicName = clinicName,
            FullName = fullName,
            Phone = phone,
            Status = ShopOrderStatus.New,
            UserId = _currentUser.IsAuthenticated && _currentUser.UserId > 0 ? _currentUser.UserId : null,
            Ip = ClientIp.Resolve(HttpContext)?.ToString(),
        };
        _db.ShopOrders.Add(order);
        await _db.SaveChangesAsync(ct);

        _logger.LogInformation("Do'kon: yangi buyurtma #{Id} ({Product} x{Qty})", order.Id, order.ProductCode, order.Quantity);
        return Ok(new { id = order.Id, duplicate = false });
    }

    /// <summary>Ortiqcha bo'shliqlarni yig'adi.</summary>
    private static string Clean(string? s) =>
        string.Join(' ', (s ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    /// <summary>`+998 (90) 123-45-67` → `998901234567`; 9 xonali mahalliy raqamga 998 qo'shiladi.</summary>
    internal static string? NormalizePhone(string? raw)
    {
        var digits = new string((raw ?? "").Where(char.IsDigit).ToArray());
        if (digits.Length == 9) digits = "998" + digits;
        return digits.Length == 12 && digits.StartsWith("998") ? digits : null;
    }
}
