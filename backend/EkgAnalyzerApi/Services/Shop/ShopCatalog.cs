namespace EkgAnalyzerApi.Services.Shop;

/// <summary>
/// Online do'kon mahsulotlari — YAGONA manba: narx, sotuvda bormi, ranglar.
/// Frontend (`pages/shop/ShopPage.js`) shu ro'yxatni `GET api/shop/products`
/// dan oladi (rasm va matnlar frontendda, `code` bo'yicha). Mahsulot sotuvga
/// chiqsa — `Available = true` qiling; buyurtma faqat sotuvdagisiga qabul qilinadi.
/// </summary>
public static class ShopCatalog
{
    public const string ColorGraphite = "graphite";
    public const string ColorWhite = "white";

    public record Product(string Code, string Name, decimal Price, bool Available, string[] Colors, int SortOrder);

    private static readonly string[] BothColors = { ColorGraphite, ColorWhite };

    public static readonly IReadOnlyList<Product> Products = new[]
    {
        new Product("adapter", "NMED adapter", 439_999m, true, BothColors, 1),
        new Product("ecg", "NMED EKG apparati + adapter", 4_999_999m, false, BothColors, 2),
        new Product("holter", "NMED Holter + adapter", 3_999_999m, false, BothColors, 3),
        new Product("smad", "NMED SMAD + adapter", 3_499_999m, false, BothColors, 4),
    };

    public static Product? Find(string? code) =>
        Products.FirstOrDefault(p => string.Equals(p.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase));
}
