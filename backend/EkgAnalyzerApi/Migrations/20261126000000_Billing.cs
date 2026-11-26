using EkgAnalyzerApi.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EkgAnalyzerApi.Migrations
{
    /// <summary>
    /// Tariflar va to'lovlar (2026-11-26).
    ///
    ///  * `billing_plans` — tariflar (5 ta boshlang'ich; narx/limitni SuperAdmin
    ///    o'zgartiradi). `analysis_limit IS NULL` — cheksiz.
    ///  * `clinic_billing_accounts` — klinikaning kredit balansi (so'm). Manfiy
    ///    bo'la olmaydi (CHECK) — yechish har doim `balance >= summa` sharti bilan.
    ///  * `clinic_subscriptions` — bir oylik obuna; tarif shartlari nusxalanadi.
    ///    Bitta klinikada bitta `active` (qisman unikal indeks).
    ///  * `billing_orders` — to'lov buyurtmasi; `id` CLICK ga hisob raqami
    ///    (`transaction_param`) sifatida beriladi, shuning uchun 100001 dan.
    ///  * `click_transactions` — CLICK Prepare/Complete holati.
    ///  * `billing_transactions` — balans harakatlari jurnali.
    ///  * `billing_usage` — hisobga olingan har bir AI tahlil.
    /// </summary>
    [DbContext(typeof(MedDataDB))]
    [Migration("20261126000000_Billing")]
    public partial class Billing : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                CREATE TABLE IF NOT EXISTS billing_plans (
                    id             serial PRIMARY KEY,
                    code           varchar(32) NOT NULL,
                    name           varchar(64) NOT NULL,
                    price          numeric(14, 2) NOT NULL,
                    analysis_limit integer NULL,
                    overage_price  numeric(14, 2) NOT NULL DEFAULT 1500,
                    sort_order     integer NOT NULL DEFAULT 0,
                    is_popular     boolean NOT NULL DEFAULT false,
                    is_active      boolean NOT NULL DEFAULT true,
                    created_at     timestamptz NOT NULL DEFAULT now(),
                    updated_at     timestamptz NOT NULL DEFAULT now(),
                    CONSTRAINT ux_billing_plans_code UNIQUE (code)
                );

                INSERT INTO billing_plans (code, name, price, analysis_limit, overage_price, sort_order, is_popular)
                VALUES ('starter',   'Starter',    1200000,  1000,  1500, 1, false),
                       ('standard',  'Standard',   3500000,  3000,  1500, 2, true),
                       ('pro',       'Pro',        8200000,  7000,  1500, 3, false),
                       ('business',  'Business',  17800000, 15000,  1500, 4, false),
                       ('unlimited', 'Unlimited', 35000000,  NULL,  1500, 5, false)
                ON CONFLICT (code) DO NOTHING;

                CREATE TABLE IF NOT EXISTS clinic_billing_accounts (
                    clinic_id  integer PRIMARY KEY REFERENCES clinics (id) ON DELETE CASCADE,
                    balance    numeric(14, 2) NOT NULL DEFAULT 0,
                    is_exempt  boolean NOT NULL DEFAULT false,
                    updated_at timestamptz NOT NULL DEFAULT now(),
                    CONSTRAINT ck_clinic_billing_balance CHECK (balance >= 0)
                );

                CREATE TABLE IF NOT EXISTS billing_orders (
                    id         bigserial PRIMARY KEY,
                    clinic_id  integer NOT NULL REFERENCES clinics (id) ON DELETE CASCADE,
                    user_id    integer NULL,
                    kind       varchar(16) NOT NULL,
                    plan_id    integer NULL REFERENCES billing_plans (id) ON DELETE SET NULL,
                    plan_price numeric(14, 2) NOT NULL DEFAULT 0,
                    discount   numeric(14, 2) NOT NULL DEFAULT 0,
                    amount     numeric(14, 2) NOT NULL,
                    status     varchar(16) NOT NULL DEFAULT 'pending',
                    provider   varchar(16) NOT NULL DEFAULT 'click',
                    created_at timestamptz NOT NULL DEFAULT now(),
                    expires_at timestamptz NOT NULL,
                    paid_at    timestamptz NULL
                );
                -- Buyurtma raqami CLICK ilovasida hisob raqami sifatida ko'rinadi
                SELECT setval(pg_get_serial_sequence('billing_orders', 'id'), 100000, true)
                 WHERE NOT EXISTS (SELECT 1 FROM billing_orders);
                CREATE INDEX IF NOT EXISTS ix_billing_orders_clinic ON billing_orders (clinic_id, created_at);

                CREATE TABLE IF NOT EXISTS clinic_subscriptions (
                    id                 bigserial PRIMARY KEY,
                    clinic_id          integer NOT NULL REFERENCES clinics (id) ON DELETE CASCADE,
                    plan_id            integer NULL REFERENCES billing_plans (id) ON DELETE SET NULL,
                    plan_code          varchar(32) NOT NULL,
                    plan_name          varchar(64) NOT NULL,
                    price              numeric(14, 2) NOT NULL DEFAULT 0,
                    paid_amount        numeric(14, 2) NOT NULL DEFAULT 0,
                    analysis_limit     integer NULL,
                    overage_price      numeric(14, 2) NOT NULL DEFAULT 1500,
                    used_count         integer NOT NULL DEFAULT 0,
                    overage_count      integer NOT NULL DEFAULT 0,
                    period_start       timestamptz NOT NULL,
                    period_end         timestamptz NOT NULL,
                    status             varchar(16) NOT NULL DEFAULT 'active',
                    source             varchar(16) NOT NULL,
                    order_id           bigint NULL REFERENCES billing_orders (id) ON DELETE SET NULL,
                    created_by_user_id integer NULL,
                    note               text NULL,
                    created_at         timestamptz NOT NULL DEFAULT now()
                );
                CREATE UNIQUE INDEX IF NOT EXISTS ux_clinic_subscriptions_active
                    ON clinic_subscriptions (clinic_id) WHERE status = 'active';
                CREATE INDEX IF NOT EXISTS ix_clinic_subscriptions_clinic
                    ON clinic_subscriptions (clinic_id, created_at);

                CREATE TABLE IF NOT EXISTS click_transactions (
                    id                bigserial PRIMARY KEY,
                    click_paydoc_id   bigint NOT NULL,
                    attempt_trans_id  bigint NOT NULL,
                    service_id        varchar(32) NULL,
                    order_id          bigint NOT NULL REFERENCES billing_orders (id) ON DELETE CASCADE,
                    amount            numeric(14, 2) NOT NULL,
                    state             smallint NOT NULL DEFAULT 1,
                    sign_time         varchar(32) NULL,
                    prepared_at       timestamptz NOT NULL DEFAULT now(),
                    confirmed_at      timestamptz NULL,
                    cancelled_at      timestamptz NULL,
                    cancel_error_code integer NULL,
                    CONSTRAINT ux_click_transactions_attempt UNIQUE (click_paydoc_id, attempt_trans_id)
                );
                CREATE INDEX IF NOT EXISTS ix_click_transactions_order ON click_transactions (order_id);
                -- Bitta CLICK to'lovi (paydoc) faqat BIR marta tasdiqlanadi
                CREATE UNIQUE INDEX IF NOT EXISTS ux_click_transactions_paydoc_confirmed
                    ON click_transactions (click_paydoc_id) WHERE state = 2;

                CREATE TABLE IF NOT EXISTS billing_transactions (
                    id              bigserial PRIMARY KEY,
                    clinic_id       integer NOT NULL REFERENCES clinics (id) ON DELETE CASCADE,
                    type            varchar(24) NOT NULL,
                    amount          numeric(14, 2) NOT NULL,
                    balance_after   numeric(14, 2) NOT NULL,
                    order_id        bigint NULL,
                    subscription_id bigint NULL,
                    user_id         integer NULL,
                    note            text NULL,
                    created_at      timestamptz NOT NULL DEFAULT now()
                );
                CREATE INDEX IF NOT EXISTS ix_billing_transactions_clinic
                    ON billing_transactions (clinic_id, created_at);

                CREATE TABLE IF NOT EXISTS billing_usage (
                    id              bigserial PRIMARY KEY,
                    clinic_id       integer NOT NULL REFERENCES clinics (id) ON DELETE CASCADE,
                    user_id         integer NULL,
                    subscription_id bigint NULL,
                    analysis_type   varchar(16) NOT NULL,
                    analysis_id     integer NULL,
                    source          varchar(16) NOT NULL,
                    amount          numeric(14, 2) NOT NULL DEFAULT 0,
                    status          varchar(16) NOT NULL DEFAULT 'active',
                    created_at      timestamptz NOT NULL DEFAULT now()
                );
                CREATE INDEX IF NOT EXISTS ix_billing_usage_clinic ON billing_usage (clinic_id, created_at);
                CREATE INDEX IF NOT EXISTS ix_billing_usage_analysis ON billing_usage (analysis_type, analysis_id);
                CREATE INDEX IF NOT EXISTS ix_billing_usage_subscription ON billing_usage (subscription_id);");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                DROP TABLE IF EXISTS billing_usage;
                DROP TABLE IF EXISTS billing_transactions;
                DROP TABLE IF EXISTS click_transactions;
                DROP TABLE IF EXISTS clinic_subscriptions;
                DROP TABLE IF EXISTS billing_orders;
                DROP TABLE IF EXISTS clinic_billing_accounts;
                DROP TABLE IF EXISTS billing_plans;");
        }
    }
}
