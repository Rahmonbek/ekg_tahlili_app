using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace EkgAnalyzerApi.Models;

// Online do'kon (migratsiya `20261126100000_ShopOrders`).
// Mahsulotlar katalogi kodda — `Services/Shop/ShopCatalog.cs`.

public static class ShopOrderStatus
{
    /// <summary>Yangi — hali hech kim bog'lanmagan.</summary>
    public const string New = "new";
    /// <summary>Mijoz bilan bog'lanildi.</summary>
    public const string Contacted = "contacted";
    /// <summary>Yetkazildi / sotildi.</summary>
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";

    public static readonly string[] All = { New, Contacted, Completed, Cancelled };
}

/// <summary>
/// Do'kon sahifasidan kelgan buyurtma so'rovi. To'lov yo'q — SuperAdmin
/// mijozga qo'ng'iroq qilib kelishadi. Narx buyurtma paytidagi katalogdan
/// nusxalanadi (keyin narx o'zgarsa ham so'rov o'zgarmaydi).
/// </summary>
[Table("shop_orders")]
public class ShopOrder
{
    [Key, Column("id")] public long Id { get; set; }
    [Column("product_code")] public string ProductCode { get; set; } = "";
    [Column("product_name")] public string ProductName { get; set; } = "";
    [Column("color")] public string Color { get; set; } = "";
    [Column("quantity")] public int Quantity { get; set; }
    [Column("unit_price")] public decimal UnitPrice { get; set; }
    [Column("total_price")] public decimal TotalPrice { get; set; }
    [Column("clinic_name")] public string ClinicName { get; set; } = "";
    [Column("full_name")] public string FullName { get; set; } = "";
    /// <summary>Faqat raqamlar, `998XXXXXXXXX`.</summary>
    [Column("phone")] public string Phone { get; set; } = "";
    [Column("status")] public string Status { get; set; } = ShopOrderStatus.New;
    /// <summary>SuperAdmin izohi (qo'ng'iroq natijasi va h.k.).</summary>
    [Column("admin_note")] public string? AdminNote { get; set; }
    /// <summary>Tizimga kirgan foydalanuvchi buyurtma bergan bo'lsa.</summary>
    [Column("user_id")] public int? UserId { get; set; }
    [Column("ip")] public string? Ip { get; set; }
    [Column("created_at")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    [Column("updated_at")] public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
