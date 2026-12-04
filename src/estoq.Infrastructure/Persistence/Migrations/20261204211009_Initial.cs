using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Estoq.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "brands",
                columns: table => new
                {
                    brand_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    brand_name = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    sku_code = table.Column<string>(type: "TEXT", nullable: true),
                    country_of_origin = table.Column<string>(type: "TEXT", nullable: true),
                    price_tier = table.Column<string>(type: "TEXT", nullable: true),
                    default_supplier = table.Column<string>(type: "TEXT", nullable: true),
                    website = table.Column<string>(type: "TEXT", nullable: true),
                    is_active = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_brands", x => x.brand_id);
                });

            migrationBuilder.CreateTable(
                name: "categories",
                columns: table => new
                {
                    category_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    category_name = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    slug = table.Column<string>(type: "TEXT", nullable: true),
                    description = table.Column<string>(type: "TEXT", nullable: true),
                    is_active = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_categories", x => x.category_id);
                });

            migrationBuilder.CreateTable(
                name: "colors",
                columns: table => new
                {
                    color_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    color_name = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    sku_code = table.Column<string>(type: "TEXT", nullable: true),
                    hex_code = table.Column<string>(type: "TEXT", nullable: true),
                    color_family = table.Column<string>(type: "TEXT", nullable: true),
                    finish = table.Column<string>(type: "TEXT", nullable: true),
                    is_active = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_colors", x => x.color_id);
                });

            migrationBuilder.CreateTable(
                name: "currencies",
                columns: table => new
                {
                    currency_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    currency_code = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    is_active = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_currencies", x => x.currency_id);
                });

            migrationBuilder.CreateTable(
                name: "discounts",
                columns: table => new
                {
                    discount_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    discount_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    is_active = table.Column<bool>(type: "INTEGER", nullable: false),
                    is_cashier_enabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    is_manager_enabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    is_owner_enabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    updated_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_discounts", x => x.discount_id);
                });

            migrationBuilder.CreateTable(
                name: "locations",
                columns: table => new
                {
                    location_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    location_code = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    location_name = table.Column<string>(type: "TEXT", nullable: false),
                    location_type = table.Column<string>(type: "TEXT", nullable: false),
                    is_default = table.Column<bool>(type: "INTEGER", nullable: false),
                    is_active = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_locations", x => x.location_id);
                });

            migrationBuilder.CreateTable(
                name: "notifications",
                columns: table => new
                {
                    notification_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    notification_kind = table.Column<string>(type: "TEXT", nullable: false),
                    tone = table.Column<string>(type: "TEXT", nullable: false),
                    title_arguments = table.Column<string>(type: "TEXT", nullable: true),
                    detail_arguments = table.Column<string>(type: "TEXT", nullable: true),
                    target_kind = table.Column<string>(type: "TEXT", nullable: true),
                    target_key = table.Column<string>(type: "TEXT", nullable: true),
                    is_read = table.Column<bool>(type: "INTEGER", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_notifications", x => x.notification_id);
                });

            migrationBuilder.CreateTable(
                name: "number_counters",
                columns: table => new
                {
                    counter_name = table.Column<string>(type: "TEXT", nullable: false),
                    last_value = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_number_counters", x => x.counter_name);
                });

            migrationBuilder.CreateTable(
                name: "payment_methods",
                columns: table => new
                {
                    payment_method_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    method_code = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    sort_order = table.Column<int>(type: "INTEGER", nullable: false),
                    is_active = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payment_methods", x => x.payment_method_id);
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    user_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    full_name = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    email = table.Column<string>(type: "TEXT", nullable: true, collation: "NOCASE"),
                    user_code = table.Column<string>(type: "TEXT", nullable: false),
                    password_hash = table.Column<string>(type: "TEXT", nullable: true),
                    role = table.Column<string>(type: "TEXT", nullable: false),
                    photo_path = table.Column<string>(type: "TEXT", nullable: true),
                    is_active = table.Column<bool>(type: "INTEGER", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false),
                    updated_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_users", x => x.user_id);
                    table.CheckConstraint("ck_users_role", "role IN ('Owner','Manager','Cashier')");
                    table.CheckConstraint("ck_users_user_code", "length(user_code) = 6");
                });

            migrationBuilder.CreateTable(
                name: "product_types",
                columns: table => new
                {
                    product_type_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    type_name = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    default_category_id = table.Column<int>(type: "INTEGER", nullable: true),
                    sku_code = table.Column<string>(type: "TEXT", nullable: true),
                    description = table.Column<string>(type: "TEXT", nullable: true),
                    department = table.Column<string>(type: "TEXT", nullable: true),
                    requires_size = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_product_types", x => x.product_type_id);
                    table.ForeignKey(
                        name: "fk_product_types_default_category_id",
                        column: x => x.default_category_id,
                        principalTable: "categories",
                        principalColumn: "category_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "audit_logs",
                columns: table => new
                {
                    audit_log_id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    event_type = table.Column<string>(type: "TEXT", nullable: false),
                    entity_name = table.Column<string>(type: "TEXT", nullable: true),
                    entity_key = table.Column<string>(type: "TEXT", nullable: true),
                    field_name = table.Column<string>(type: "TEXT", nullable: true),
                    old_value = table.Column<string>(type: "TEXT", nullable: true),
                    new_value = table.Column<string>(type: "TEXT", nullable: true),
                    user_id = table.Column<int>(type: "INTEGER", nullable: true),
                    approver_user_id = table.Column<int>(type: "INTEGER", nullable: true),
                    created_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_audit_logs", x => x.audit_log_id);
                    table.ForeignKey(
                        name: "fk_audit_logs_approver_user_id",
                        column: x => x.approver_user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_audit_logs_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "exchange_rates",
                columns: table => new
                {
                    rate_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    currency_id = table.Column<int>(type: "INTEGER", nullable: false),
                    rate_to_base = table.Column<long>(type: "INTEGER", nullable: false),
                    effective_at = table.Column<string>(type: "TEXT", nullable: false),
                    user_id = table.Column<int>(type: "INTEGER", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_exchange_rates", x => x.rate_id);
                    table.ForeignKey(
                        name: "fk_exchange_rates_currency_id",
                        column: x => x.currency_id,
                        principalTable: "currencies",
                        principalColumn: "currency_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_exchange_rates_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sales",
                columns: table => new
                {
                    sale_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    receipt_number = table.Column<string>(type: "TEXT", nullable: false),
                    sold_at = table.Column<string>(type: "TEXT", nullable: false),
                    user_id = table.Column<int>(type: "INTEGER", nullable: false),
                    status = table.Column<string>(type: "TEXT", nullable: false),
                    currency_id = table.Column<int>(type: "INTEGER", nullable: false),
                    discount_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    tax_percent = table.Column<long>(type: "INTEGER", nullable: false),
                    tax_mode = table.Column<string>(type: "TEXT", nullable: false),
                    subtotal_amount = table.Column<long>(type: "INTEGER", nullable: false),
                    discount_amount = table.Column<long>(type: "INTEGER", nullable: false),
                    tax_amount = table.Column<long>(type: "INTEGER", nullable: false),
                    total_amount = table.Column<long>(type: "INTEGER", nullable: false),
                    refunded_amount = table.Column<long>(type: "INTEGER", nullable: false),
                    void_reason = table.Column<string>(type: "TEXT", nullable: true),
                    approver_user_id = table.Column<int>(type: "INTEGER", nullable: true),
                    voided_at = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sales", x => x.sale_id);
                    table.CheckConstraint("ck_sales_status", "status IN ('Completed','Returned','Voided')");
                    table.CheckConstraint("ck_sales_tax_mode", "tax_mode IN ('Included','Excluded')");
                    table.ForeignKey(
                        name: "fk_sales_approver_user_id",
                        column: x => x.approver_user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sales_currency_id",
                        column: x => x.currency_id,
                        principalTable: "currencies",
                        principalColumn: "currency_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sales_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_adjustments",
                columns: table => new
                {
                    adjustment_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    adjustment_type = table.Column<string>(type: "TEXT", nullable: false),
                    reason = table.Column<string>(type: "TEXT", nullable: true),
                    notes = table.Column<string>(type: "TEXT", nullable: true),
                    user_id = table.Column<int>(type: "INTEGER", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_adjustments", x => x.adjustment_id);
                    table.CheckConstraint("ck_stock_adjustments_type", "adjustment_type IN ('recount','sold_without_stock','damaged','lost')");
                    table.ForeignKey(
                        name: "fk_stock_adjustments_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "store_settings",
                columns: table => new
                {
                    setting_key = table.Column<string>(type: "TEXT", nullable: false),
                    setting_value = table.Column<string>(type: "TEXT", nullable: false),
                    updated_at = table.Column<string>(type: "TEXT", nullable: false),
                    user_id = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_store_settings", x => x.setting_key);
                    table.ForeignKey(
                        name: "fk_store_settings_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "user_preferences",
                columns: table => new
                {
                    user_id = table.Column<int>(type: "INTEGER", nullable: false),
                    app_language = table.Column<string>(type: "TEXT", nullable: false),
                    theme = table.Column<string>(type: "TEXT", nullable: false),
                    date_format = table.Column<string>(type: "TEXT", nullable: false),
                    time_format = table.Column<string>(type: "TEXT", nullable: false),
                    first_day_of_week = table.Column<string>(type: "TEXT", nullable: false),
                    glass_frost_percent = table.Column<int>(type: "INTEGER", nullable: false),
                    glass_transparency_percent = table.Column<int>(type: "INTEGER", nullable: false),
                    updated_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_preferences", x => x.user_id);
                    table.ForeignKey(
                        name: "fk_user_preferences_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "products",
                columns: table => new
                {
                    product_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    product_name = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    model_label = table.Column<string>(type: "TEXT", nullable: true, collation: "NOCASE"),
                    product_type_id = table.Column<int>(type: "INTEGER", nullable: false),
                    category_id = table.Column<int>(type: "INTEGER", nullable: true),
                    brand_id = table.Column<int>(type: "INTEGER", nullable: false),
                    description = table.Column<string>(type: "TEXT", nullable: true),
                    cost_price = table.Column<long>(type: "INTEGER", nullable: false),
                    selling_price = table.Column<long>(type: "INTEGER", nullable: false),
                    low_stock_threshold_quantity = table.Column<int>(type: "INTEGER", nullable: true),
                    is_active = table.Column<bool>(type: "INTEGER", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false),
                    updated_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_products", x => x.product_id);
                    table.ForeignKey(
                        name: "fk_products_brand_id",
                        column: x => x.brand_id,
                        principalTable: "brands",
                        principalColumn: "brand_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_products_category_id",
                        column: x => x.category_id,
                        principalTable: "categories",
                        principalColumn: "category_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_products_product_type_id",
                        column: x => x.product_type_id,
                        principalTable: "product_types",
                        principalColumn: "product_type_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sizes",
                columns: table => new
                {
                    size_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    size_name = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    product_type_id = table.Column<int>(type: "INTEGER", nullable: true),
                    sku_code = table.Column<string>(type: "TEXT", nullable: true),
                    description = table.Column<string>(type: "TEXT", nullable: true),
                    sort_order = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sizes", x => x.size_id);
                    table.ForeignKey(
                        name: "fk_sizes_product_type_id",
                        column: x => x.product_type_id,
                        principalTable: "product_types",
                        principalColumn: "product_type_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "returns",
                columns: table => new
                {
                    return_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    return_number = table.Column<string>(type: "TEXT", nullable: false),
                    sale_id = table.Column<int>(type: "INTEGER", nullable: true),
                    user_id = table.Column<int>(type: "INTEGER", nullable: false),
                    return_type = table.Column<string>(type: "TEXT", nullable: false),
                    reason = table.Column<string>(type: "TEXT", nullable: true),
                    note = table.Column<string>(type: "TEXT", nullable: true),
                    refund_amount = table.Column<long>(type: "INTEGER", nullable: false),
                    is_no_receipt = table.Column<bool>(type: "INTEGER", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_returns", x => x.return_id);
                    table.CheckConstraint("ck_returns_type", "return_type IN ('refund','exchange')");
                    table.ForeignKey(
                        name: "fk_returns_sale_id",
                        column: x => x.sale_id,
                        principalTable: "sales",
                        principalColumn: "sale_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_returns_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "product_variants",
                columns: table => new
                {
                    variant_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    product_id = table.Column<int>(type: "INTEGER", nullable: false),
                    size_id = table.Column<int>(type: "INTEGER", nullable: true),
                    color_id = table.Column<int>(type: "INTEGER", nullable: true),
                    sku = table.Column<string>(type: "TEXT", nullable: false, collation: "NOCASE"),
                    internal_barcode = table.Column<string>(type: "TEXT", nullable: true),
                    supplier_barcode = table.Column<string>(type: "TEXT", nullable: true),
                    cost_price = table.Column<long>(type: "INTEGER", nullable: true),
                    selling_price = table.Column<long>(type: "INTEGER", nullable: true),
                    on_hand_quantity = table.Column<int>(type: "INTEGER", nullable: false),
                    needs_stock_correction = table.Column<bool>(type: "INTEGER", nullable: false),
                    is_active = table.Column<bool>(type: "INTEGER", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false),
                    updated_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_product_variants", x => x.variant_id);
                    table.ForeignKey(
                        name: "fk_product_variants_color_id",
                        column: x => x.color_id,
                        principalTable: "colors",
                        principalColumn: "color_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_product_variants_product_id",
                        column: x => x.product_id,
                        principalTable: "products",
                        principalColumn: "product_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_product_variants_size_id",
                        column: x => x.size_id,
                        principalTable: "sizes",
                        principalColumn: "size_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payments",
                columns: table => new
                {
                    payment_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    sale_id = table.Column<int>(type: "INTEGER", nullable: true),
                    return_id = table.Column<int>(type: "INTEGER", nullable: true),
                    payment_method_id = table.Column<int>(type: "INTEGER", nullable: false),
                    currency_id = table.Column<int>(type: "INTEGER", nullable: false),
                    amount = table.Column<long>(type: "INTEGER", nullable: false),
                    exchange_rate = table.Column<long>(type: "INTEGER", nullable: false),
                    base_amount = table.Column<long>(type: "INTEGER", nullable: false),
                    direction = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_payments", x => x.payment_id);
                    table.CheckConstraint("ck_payments_direction", "direction IN ('in','refund')");
                    table.CheckConstraint("ck_payments_owner", "(sale_id IS NOT NULL) <> (return_id IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_payments_currency_id",
                        column: x => x.currency_id,
                        principalTable: "currencies",
                        principalColumn: "currency_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payments_payment_method_id",
                        column: x => x.payment_method_id,
                        principalTable: "payment_methods",
                        principalColumn: "payment_method_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payments_return_id",
                        column: x => x.return_id,
                        principalTable: "returns",
                        principalColumn: "return_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_payments_sale_id",
                        column: x => x.sale_id,
                        principalTable: "sales",
                        principalColumn: "sale_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sale_items",
                columns: table => new
                {
                    sale_item_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    sale_id = table.Column<int>(type: "INTEGER", nullable: false),
                    line_number = table.Column<int>(type: "INTEGER", nullable: false),
                    variant_id = table.Column<int>(type: "INTEGER", nullable: false),
                    quantity = table.Column<int>(type: "INTEGER", nullable: false),
                    returned_quantity = table.Column<int>(type: "INTEGER", nullable: false),
                    unit_price = table.Column<long>(type: "INTEGER", nullable: false),
                    unit_cost = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sale_items", x => x.sale_item_id);
                    table.CheckConstraint("ck_sale_items_returned", "returned_quantity BETWEEN 0 AND quantity");
                    table.ForeignKey(
                        name: "fk_sale_items_sale_id",
                        column: x => x.sale_id,
                        principalTable: "sales",
                        principalColumn: "sale_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sale_items_variant_id",
                        column: x => x.variant_id,
                        principalTable: "product_variants",
                        principalColumn: "variant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_movements",
                columns: table => new
                {
                    movement_id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    variant_id = table.Column<int>(type: "INTEGER", nullable: false),
                    movement_type = table.Column<string>(type: "TEXT", nullable: false),
                    change_quantity = table.Column<int>(type: "INTEGER", nullable: false),
                    after_quantity = table.Column<int>(type: "INTEGER", nullable: false),
                    cost_price = table.Column<long>(type: "INTEGER", nullable: false),
                    selling_price = table.Column<long>(type: "INTEGER", nullable: false),
                    location_id = table.Column<int>(type: "INTEGER", nullable: true),
                    sale_id = table.Column<int>(type: "INTEGER", nullable: true),
                    return_id = table.Column<int>(type: "INTEGER", nullable: true),
                    adjustment_id = table.Column<int>(type: "INTEGER", nullable: true),
                    movement_description = table.Column<string>(type: "TEXT", nullable: true),
                    user_id = table.Column<int>(type: "INTEGER", nullable: false),
                    created_at = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_movements", x => x.movement_id);
                    table.CheckConstraint("ck_stock_movements_type", "movement_type IN ('add','sale','return','recount','correction','defect','lost','found')");
                    table.ForeignKey(
                        name: "fk_stock_movements_adjustment_id",
                        column: x => x.adjustment_id,
                        principalTable: "stock_adjustments",
                        principalColumn: "adjustment_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movements_location_id",
                        column: x => x.location_id,
                        principalTable: "locations",
                        principalColumn: "location_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movements_return_id",
                        column: x => x.return_id,
                        principalTable: "returns",
                        principalColumn: "return_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movements_sale_id",
                        column: x => x.sale_id,
                        principalTable: "sales",
                        principalColumn: "sale_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movements_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_stock_movements_variant_id",
                        column: x => x.variant_id,
                        principalTable: "product_variants",
                        principalColumn: "variant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "return_items",
                columns: table => new
                {
                    return_item_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    return_id = table.Column<int>(type: "INTEGER", nullable: false),
                    variant_id = table.Column<int>(type: "INTEGER", nullable: false),
                    sale_item_id = table.Column<int>(type: "INTEGER", nullable: true),
                    return_quantity = table.Column<int>(type: "INTEGER", nullable: false),
                    unit_price = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_return_items", x => x.return_item_id);
                    table.ForeignKey(
                        name: "fk_return_items_return_id",
                        column: x => x.return_id,
                        principalTable: "returns",
                        principalColumn: "return_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_return_items_sale_item_id",
                        column: x => x.sale_item_id,
                        principalTable: "sale_items",
                        principalColumn: "sale_item_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_return_items_variant_id",
                        column: x => x.variant_id,
                        principalTable: "product_variants",
                        principalColumn: "variant_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "number_counters",
                columns: new[] { "counter_name", "last_value" },
                values: new object[,]
                {
                    { "receipt", 0L },
                    { "return", 0L }
                });

            migrationBuilder.InsertData(
                table: "payment_methods",
                columns: new[] { "payment_method_id", "is_active", "method_code", "sort_order" },
                values: new object[,]
                {
                    { 1, true, "Cash", 1 },
                    { 2, true, "Card", 2 },
                    { 3, true, "Transfer", 3 },
                    { 4, true, "Zelle", 4 },
                    { 5, true, "Usdt", 5 },
                    { 6, true, "MobilePayment", 6 },
                    { 7, true, "PayPal", 7 },
                    { 8, true, "Other", 8 }
                });

            migrationBuilder.CreateIndex(
                name: "ix_audit_logs_approver_user_id",
                table: "audit_logs",
                column: "approver_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_audit_logs_created_at",
                table: "audit_logs",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_audit_logs_entity_name_entity_key",
                table: "audit_logs",
                columns: new[] { "entity_name", "entity_key" });

            migrationBuilder.CreateIndex(
                name: "ix_audit_logs_user_id",
                table: "audit_logs",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ux_brands_brand_name",
                table: "brands",
                column: "brand_name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_brands_sku_code",
                table: "brands",
                column: "sku_code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_categories_category_name",
                table: "categories",
                column: "category_name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_colors_color_name",
                table: "colors",
                column: "color_name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_currencies_currency_code",
                table: "currencies",
                column: "currency_code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_exchange_rates_currency_id_effective_at",
                table: "exchange_rates",
                columns: new[] { "currency_id", "effective_at" });

            migrationBuilder.CreateIndex(
                name: "ix_exchange_rates_user_id",
                table: "exchange_rates",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ux_locations_location_code",
                table: "locations",
                column: "location_code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_notifications_created_at",
                table: "notifications",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ux_payment_methods_method_code",
                table: "payment_methods",
                column: "method_code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payments_currency_id",
                table: "payments",
                column: "currency_id");

            migrationBuilder.CreateIndex(
                name: "ix_payments_payment_method_id",
                table: "payments",
                column: "payment_method_id");

            migrationBuilder.CreateIndex(
                name: "ix_payments_return_id",
                table: "payments",
                column: "return_id");

            migrationBuilder.CreateIndex(
                name: "ix_payments_sale_id",
                table: "payments",
                column: "sale_id");

            migrationBuilder.CreateIndex(
                name: "ix_product_types_default_category_id",
                table: "product_types",
                column: "default_category_id");

            migrationBuilder.CreateIndex(
                name: "ux_product_types_sku_code",
                table: "product_types",
                column: "sku_code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_product_types_type_name",
                table: "product_types",
                column: "type_name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_product_variants_color_id",
                table: "product_variants",
                column: "color_id");

            migrationBuilder.CreateIndex(
                name: "ix_product_variants_product_id",
                table: "product_variants",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "ix_product_variants_size_id",
                table: "product_variants",
                column: "size_id");

            migrationBuilder.CreateIndex(
                name: "ix_product_variants_supplier_barcode",
                table: "product_variants",
                column: "supplier_barcode");

            migrationBuilder.CreateIndex(
                name: "ux_product_variants_internal_barcode",
                table: "product_variants",
                column: "internal_barcode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_product_variants_sku",
                table: "product_variants",
                column: "sku",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_products_category_id",
                table: "products",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_products_product_name",
                table: "products",
                column: "product_name");

            migrationBuilder.CreateIndex(
                name: "ix_products_product_type_id",
                table: "products",
                column: "product_type_id");

            migrationBuilder.CreateIndex(
                name: "ux_products_brand_id_product_type_id_model_label",
                table: "products",
                columns: new[] { "brand_id", "product_type_id", "model_label" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_return_items_return_id",
                table: "return_items",
                column: "return_id");

            migrationBuilder.CreateIndex(
                name: "ix_return_items_sale_item_id",
                table: "return_items",
                column: "sale_item_id");

            migrationBuilder.CreateIndex(
                name: "ix_return_items_variant_id",
                table: "return_items",
                column: "variant_id");

            migrationBuilder.CreateIndex(
                name: "ix_returns_sale_id",
                table: "returns",
                column: "sale_id");

            migrationBuilder.CreateIndex(
                name: "ix_returns_user_id",
                table: "returns",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ux_returns_return_number",
                table: "returns",
                column: "return_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sale_items_sale_id",
                table: "sale_items",
                column: "sale_id");

            migrationBuilder.CreateIndex(
                name: "ix_sale_items_variant_id",
                table: "sale_items",
                column: "variant_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_approver_user_id",
                table: "sales",
                column: "approver_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_currency_id",
                table: "sales",
                column: "currency_id");

            migrationBuilder.CreateIndex(
                name: "ix_sales_sold_at",
                table: "sales",
                column: "sold_at");

            migrationBuilder.CreateIndex(
                name: "ix_sales_user_id_sold_at",
                table: "sales",
                columns: new[] { "user_id", "sold_at" });

            migrationBuilder.CreateIndex(
                name: "ux_sales_receipt_number",
                table: "sales",
                column: "receipt_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_sizes_product_type_id_size_name",
                table: "sizes",
                columns: new[] { "product_type_id", "size_name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stock_adjustments_user_id",
                table: "stock_adjustments",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_adjustment_id",
                table: "stock_movements",
                column: "adjustment_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_created_at",
                table: "stock_movements",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_location_id",
                table: "stock_movements",
                column: "location_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_return_id",
                table: "stock_movements",
                column: "return_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_sale_id",
                table: "stock_movements",
                column: "sale_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_user_id",
                table: "stock_movements",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_stock_movements_variant_id_created_at",
                table: "stock_movements",
                columns: new[] { "variant_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_store_settings_user_id",
                table: "store_settings",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ux_users_email",
                table: "users",
                column: "email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_users_user_code",
                table: "users",
                column: "user_code",
                unique: true);

            // Append-only tables: history is never changed or deleted (docs/technical/data-layer.md).
            migrationBuilder.Sql("CREATE TRIGGER stock_movements_no_update BEFORE UPDATE ON stock_movements BEGIN SELECT RAISE(ABORT, 'stock_movements is append-only'); END;");
            migrationBuilder.Sql("CREATE TRIGGER stock_movements_no_delete BEFORE DELETE ON stock_movements BEGIN SELECT RAISE(ABORT, 'stock_movements is append-only'); END;");
            migrationBuilder.Sql("CREATE TRIGGER exchange_rates_no_update BEFORE UPDATE ON exchange_rates BEGIN SELECT RAISE(ABORT, 'exchange_rates is append-only'); END;");
            migrationBuilder.Sql("CREATE TRIGGER exchange_rates_no_delete BEFORE DELETE ON exchange_rates BEGIN SELECT RAISE(ABORT, 'exchange_rates is append-only'); END;");
            migrationBuilder.Sql("CREATE TRIGGER audit_logs_no_update BEFORE UPDATE ON audit_logs BEGIN SELECT RAISE(ABORT, 'audit_logs is append-only'); END;");
            migrationBuilder.Sql("CREATE TRIGGER audit_logs_no_delete BEFORE DELETE ON audit_logs BEGIN SELECT RAISE(ABORT, 'audit_logs is append-only'); END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS stock_movements_no_update;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS stock_movements_no_delete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS exchange_rates_no_update;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS exchange_rates_no_delete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS audit_logs_no_update;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS audit_logs_no_delete;");
            migrationBuilder.DropTable(
                name: "audit_logs");

            migrationBuilder.DropTable(
                name: "discounts");

            migrationBuilder.DropTable(
                name: "exchange_rates");

            migrationBuilder.DropTable(
                name: "notifications");

            migrationBuilder.DropTable(
                name: "number_counters");

            migrationBuilder.DropTable(
                name: "payments");

            migrationBuilder.DropTable(
                name: "return_items");

            migrationBuilder.DropTable(
                name: "stock_movements");

            migrationBuilder.DropTable(
                name: "store_settings");

            migrationBuilder.DropTable(
                name: "user_preferences");

            migrationBuilder.DropTable(
                name: "payment_methods");

            migrationBuilder.DropTable(
                name: "sale_items");

            migrationBuilder.DropTable(
                name: "stock_adjustments");

            migrationBuilder.DropTable(
                name: "locations");

            migrationBuilder.DropTable(
                name: "returns");

            migrationBuilder.DropTable(
                name: "product_variants");

            migrationBuilder.DropTable(
                name: "sales");

            migrationBuilder.DropTable(
                name: "colors");

            migrationBuilder.DropTable(
                name: "products");

            migrationBuilder.DropTable(
                name: "sizes");

            migrationBuilder.DropTable(
                name: "users");

            migrationBuilder.DropTable(
                name: "currencies");

            migrationBuilder.DropTable(
                name: "brands");

            migrationBuilder.DropTable(
                name: "product_types");

            migrationBuilder.DropTable(
                name: "categories");
        }
    }
}
