using EkgAnalyzerApi.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EkgAnalyzerApi.Migrations
{
    /// <summary>
    /// Online do'kon buyurtmalari (2026-11-26). Ochiq `/shop` sahifasidan
    /// kelgan so'rovlar; SuperAdmin `/sa/shop` da ko'radi va holatini yuritadi.
    /// </summary>
    [DbContext(typeof(MedDataDB))]
    [Migration("20261126100000_ShopOrders")]
    public partial class ShopOrders : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                CREATE TABLE IF NOT EXISTS shop_orders (
                    id           bigserial PRIMARY KEY,
                    product_code varchar(32) NOT NULL,
                    product_name varchar(128) NOT NULL,
                    color        varchar(16) NOT NULL,
                    quantity     integer NOT NULL,
                    unit_price   numeric(14, 2) NOT NULL,
                    total_price  numeric(14, 2) NOT NULL,
                    clinic_name  varchar(200) NOT NULL,
                    full_name    varchar(120) NOT NULL,
                    phone        varchar(20) NOT NULL,
                    status       varchar(16) NOT NULL DEFAULT 'new',
                    admin_note   varchar(1000) NULL,
                    user_id      integer NULL,
                    ip           varchar(64) NULL,
                    created_at   timestamptz NOT NULL DEFAULT now(),
                    updated_at   timestamptz NOT NULL DEFAULT now(),
                    CONSTRAINT ck_shop_orders_quantity CHECK (quantity BETWEEN 1 AND 100)
                );
                -- Buyurtma raqami mijozga aytiladi — 1001 dan boshlanadi
                SELECT setval(pg_get_serial_sequence('shop_orders', 'id'), 1000, true)
                 WHERE NOT EXISTS (SELECT 1 FROM shop_orders);
                CREATE INDEX IF NOT EXISTS ix_shop_orders_status_created ON shop_orders (status, created_at DESC);
                CREATE INDEX IF NOT EXISTS ix_shop_orders_phone_created ON shop_orders (phone, created_at DESC);
            ");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE IF EXISTS shop_orders;");
        }
    }
}
