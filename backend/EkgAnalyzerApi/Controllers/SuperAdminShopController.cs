using EkgAnalyzerApi.Constants;
using EkgAnalyzerApi.Data;
using EkgAnalyzerApi.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EkgAnalyzerApi.Controllers;

/// <summary>
/// SuperAdmin: online do'kon buyurtmalari (`/sa/shop`). Ro'yxat, holatni
/// o'zgartirish (yangi → bog'lanildi → bajarildi / bekor), izoh, o'chirish (spam).
/// </summary>
[ApiController]
[Route("api/superadmin/shop")]
[Authorize(Policy = RoleConstants.PolicySuperAdmin)]
public class SuperAdminShopController : ControllerBase
{
    private readonly MedDataDB _db;

    public SuperAdminShopController(MedDataDB db) => _db = db;

    public class UpdateOrderRequest
    {
        public string? Status { get; set; }
        public string? AdminNote { get; set; }
    }

    [HttpGet("orders")]
    public async Task<IActionResult> Orders([FromQuery] string? status, [FromQuery] string? search,
        [FromQuery] string? product, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = _db.ShopOrders.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(product))
            query = query.Where(o => o.ProductCode == product);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            var digits = new string(s.Where(char.IsDigit).ToArray());
            query = query.Where(o => o.ClinicName.ToLower().Contains(s)
                                     || o.FullName.ToLower().Contains(s)
                                     || (digits.Length >= 3 && o.Phone.Contains(digits))
                                     || (digits.Length > 0 && o.Id.ToString() == digits));
        }

        // Holatlar soni — tanlangan holat filtridan OLDIN (yorliqlardagi raqamlar)
        var counts = await query.GroupBy(o => o.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, ct);

        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(o => o.Status == status);

        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(o => o.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(ct);

        return Ok(new
        {
            items,
            total,
            counts = ShopOrderStatus.All.ToDictionary(x => x, x => counts.GetValueOrDefault(x)),
        });
    }

    [HttpPatch("orders/{id:long}")]
    public async Task<IActionResult> Update(long id, [FromBody] UpdateOrderRequest req, CancellationToken ct)
    {
        var order = await _db.ShopOrders.FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order == null) return NotFound(new { message = "Buyurtma topilmadi" });

        if (req.Status != null)
        {
            if (!ShopOrderStatus.All.Contains(req.Status))
                return BadRequest(new { message = "Holat noto'g'ri" });
            order.Status = req.Status;
        }
        if (req.AdminNote != null)
        {
            var note = req.AdminNote.Trim();
            if (note.Length > 1000) return BadRequest(new { message = "Izoh 1000 belgidan oshmasin" });
            order.AdminNote = note.Length == 0 ? null : note;
        }
        order.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return Ok(order);
    }

    [HttpDelete("orders/{id:long}")]
    public async Task<IActionResult> Delete(long id, CancellationToken ct)
    {
        var deleted = await _db.ShopOrders.Where(o => o.Id == id).ExecuteDeleteAsync(ct);
        return deleted == 0 ? NotFound(new { message = "Buyurtma topilmadi" }) : NoContent();
    }
}
