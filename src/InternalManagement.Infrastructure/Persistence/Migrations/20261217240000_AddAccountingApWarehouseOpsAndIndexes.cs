using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InternalManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAccountingApWarehouseOpsAndIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "chart_of_accounts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    account_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    account_name = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    account_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    parent_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    is_system = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "text", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table => table.PrimaryKey("pk_chart_of_accounts", x => x.id));

            migrationBuilder.CreateTable(
                name: "journal_entries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    entry_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    entry_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    reference_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    reference_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    total_debit = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    total_credit = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "text", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table => table.PrimaryKey("pk_journal_entries", x => x.id));

            migrationBuilder.CreateTable(
                name: "journal_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    journal_entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    debit_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    credit_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_journal_lines", x => x.id);
                    table.ForeignKey("fk_journal_lines_chart_of_accounts_account_id", x => x.account_id, "chart_of_accounts", "id", onDelete: ReferentialAction.Restrict);
                    table.ForeignKey("fk_journal_lines_journal_entries_journal_entry_id", x => x.journal_entry_id, "journal_entries", "id", onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "supplier_payables",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    purchase_receipt_id = table.Column<Guid>(type: "uuid", nullable: true),
                    purchase_order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    bill_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    bill_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    due_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    total_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    paid_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    payment_reference = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    paid_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "text", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_supplier_payables", x => x.id);
                    table.ForeignKey("fk_supplier_payables_suppliers_supplier_id", x => x.supplier_id, "suppliers", "id", onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "e_invoice_documents",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    provider_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    source_entity_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    source_entity_id = table.Column<Guid>(type: "uuid", nullable: true),
                    invoice_serial = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    invoice_no = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    lookup_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    buyer_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    buyer_tax_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    buyer_email = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: true),
                    sub_total = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    vat_rate = table.Column<decimal>(type: "numeric(6,2)", nullable: false),
                    vat_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    total_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    xml_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    pdf_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    issued_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    cancelled_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "text", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table => table.PrimaryKey("pk_e_invoice_documents", x => x.id));

            migrationBuilder.CreateTable(
                name: "purchase_orders",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    supplier_id = table.Column<Guid>(type: "uuid", nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    order_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    order_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expected_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    total_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    approved_by = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    approved_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "text", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchase_orders", x => x.id);
                    table.ForeignKey("fk_purchase_orders_suppliers_supplier_id", x => x.supplier_id, "suppliers", "id", onDelete: ReferentialAction.Restrict);
                    table.ForeignKey("fk_purchase_orders_warehouses_warehouse_id", x => x.warehouse_id, "warehouses", "id", onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "purchase_order_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    purchase_order_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_variant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ordered_quantity = table.Column<int>(type: "integer", nullable: false),
                    received_quantity = table.Column<int>(type: "integer", nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric(18,2)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_purchase_order_items", x => x.id);
                    table.ForeignKey("fk_purchase_order_items_purchase_orders_purchase_order_id", x => x.purchase_order_id, "purchase_orders", "id", onDelete: ReferentialAction.Cascade);
                    table.ForeignKey("fk_purchase_order_items_product_variants_product_variant_id", x => x.product_variant_id, "product_variants", "id", onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_transfers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    transfer_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    from_warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    to_warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    transfer_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "text", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_transfers", x => x.id);
                    table.ForeignKey("fk_stock_transfers_warehouses_from_warehouse_id", x => x.from_warehouse_id, "warehouses", "id", onDelete: ReferentialAction.Restrict);
                    table.ForeignKey("fk_stock_transfers_warehouses_to_warehouse_id", x => x.to_warehouse_id, "warehouses", "id", onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stock_transfer_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    stock_transfer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_variant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stock_transfer_items", x => x.id);
                    table.ForeignKey("fk_stock_transfer_items_stock_transfers_stock_transfer_id", x => x.stock_transfer_id, "stock_transfers", "id", onDelete: ReferentialAction.Cascade);
                    table.ForeignKey("fk_stock_transfer_items_product_variants_product_variant_id", x => x.product_variant_id, "product_variants", "id", onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stocktakes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    stocktake_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    warehouse_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stocktake_date = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    total_variance_quantity = table.Column<int>(type: "integer", nullable: false),
                    notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "text", nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stocktakes", x => x.id);
                    table.ForeignKey("fk_stocktakes_warehouses_warehouse_id", x => x.warehouse_id, "warehouses", "id", onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "stocktake_items",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    stocktake_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_variant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    system_quantity = table.Column<int>(type: "integer", nullable: false),
                    counted_quantity = table.Column<int>(type: "integer", nullable: false),
                    variance_quantity = table.Column<int>(type: "integer", nullable: false),
                    note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stocktake_items", x => x.id);
                    table.ForeignKey("fk_stocktake_items_stocktakes_stocktake_id", x => x.stocktake_id, "stocktakes", "id", onDelete: ReferentialAction.Cascade);
                    table.ForeignKey("fk_stocktake_items_product_variants_product_variant_id", x => x.product_variant_id, "product_variants", "id", onDelete: ReferentialAction.Restrict);
                });

            // Indexes for new tables
            migrationBuilder.CreateIndex("ix_chart_of_accounts_company_id_account_code", "chart_of_accounts", new[] { "company_id", "account_code" }, unique: true);
            migrationBuilder.CreateIndex("ix_journal_entries_company_id_entry_date", "journal_entries", new[] { "company_id", "entry_date" });
            migrationBuilder.CreateIndex("ix_journal_entries_company_id_reference", "journal_entries", new[] { "company_id", "reference_type", "reference_id" });
            migrationBuilder.CreateIndex("ix_supplier_payables_company_id_supplier_status", "supplier_payables", new[] { "company_id", "supplier_id", "status" });
            migrationBuilder.CreateIndex("ix_supplier_payables_company_id_due_date", "supplier_payables", new[] { "company_id", "due_date" });
            migrationBuilder.CreateIndex("ix_e_invoice_documents_company_id_status_created", "e_invoice_documents", new[] { "company_id", "status", "created_at" });
            migrationBuilder.CreateIndex("ix_purchase_orders_company_id_order_number", "purchase_orders", new[] { "company_id", "order_number" }, unique: true);
            migrationBuilder.CreateIndex("ix_stock_transfers_company_id_transfer_number", "stock_transfers", new[] { "company_id", "transfer_number" }, unique: true);
            migrationBuilder.CreateIndex("ix_stocktakes_company_id_stocktake_number", "stocktakes", new[] { "company_id", "stocktake_number" }, unique: true);

            // Day 9 PostgreSQL composite performance indexes (IF NOT EXISTS safe for production)
            migrationBuilder.Sql("""
                CREATE INDEX IF NOT EXISTS ix_perf_finance_transactions_company_date ON finance_transactions (company_id, transaction_date DESC);
                CREATE INDEX IF NOT EXISTS ix_perf_csca_classes_company_status ON csca_classes (company_id, status);
                CREATE INDEX IF NOT EXISTS ix_perf_csca_classes_company_subject ON csca_classes (company_id, moly_subject_code);
                CREATE INDEX IF NOT EXISTS ix_perf_employees_company_status ON employees (company_id, status);
                CREATE INDEX IF NOT EXISTS ix_perf_audit_logs_company_entity_created ON audit_logs (company_id, entity_name, created_at DESC);
            """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable("stocktake_items");
            migrationBuilder.DropTable("stocktakes");
            migrationBuilder.DropTable("stock_transfer_items");
            migrationBuilder.DropTable("stock_transfers");
            migrationBuilder.DropTable("purchase_order_items");
            migrationBuilder.DropTable("purchase_orders");
            migrationBuilder.DropTable("e_invoice_documents");
            migrationBuilder.DropTable("supplier_payables");
            migrationBuilder.DropTable("journal_lines");
            migrationBuilder.DropTable("journal_entries");
            migrationBuilder.DropTable("chart_of_accounts");
        }
    }
}
