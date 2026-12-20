using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InternalManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDashboardAndHotQueryPerformanceIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Composite & covering PostgreSQL indexes targeting hot Dashboard Summary,
            // Finance Ledger / Workspace, CSCA Class listing, Fashion inventory, and Ops queries.
            migrationBuilder.Sql("""
                CREATE INDEX IF NOT EXISTS ix_perf_integration_dead_letters_resolved_created
                    ON integration_dead_letters (resolved, created_at DESC);
                CREATE INDEX IF NOT EXISTS ix_perf_integration_runs_started_at
                    ON integration_runs (started_at DESC);
                CREATE INDEX IF NOT EXISTS ix_perf_finance_transactions_company_date_bu_type
                    ON finance_transactions (company_id, transaction_date, business_unit_id, transaction_type)
                    INCLUDE (amount);
                CREATE INDEX IF NOT EXISTS ix_perf_profit_allocations_company_bu_allocated
                    ON profit_allocations (company_id, business_unit_id, allocated_at DESC);
                CREATE INDEX IF NOT EXISTS ix_perf_order_cost_snapshots_company_bu_snapshotted
                    ON order_cost_snapshots (company_id, business_unit_id, snapshotted_at DESC);
                CREATE INDEX IF NOT EXISTS ix_perf_sales_orders_company_bu_date
                    ON sales_orders (company_id, business_unit_id, order_date DESC);
                CREATE INDEX IF NOT EXISTS ix_perf_csca_classes_company_deleted_created
                    ON csca_classes (company_id, is_deleted, created_at DESC);
                CREATE INDEX IF NOT EXISTS ix_perf_csca_class_students_class_id_amounts
                    ON csca_class_students (class_id)
                    INCLUDE (discount_amount, paid_amount);
                CREATE INDEX IF NOT EXISTS ix_perf_courses_company_deleted_created
                    ON courses (company_id, is_deleted, created_at DESC);
                CREATE INDEX IF NOT EXISTS ix_perf_questions_bank_created
                    ON questions (question_bank_id, created_at DESC);
                CREATE INDEX IF NOT EXISTS ix_perf_ed_tech_customers_company_created
                    ON ed_tech_customers (company_id, created_at DESC);
                CREATE INDEX IF NOT EXISTS ix_perf_employees_company_deleted_status_code
                    ON employees (company_id, is_deleted, status, employee_code);
                CREATE INDEX IF NOT EXISTS ix_perf_payroll_periods_company_start_date
                    ON payroll_periods (company_id, start_date DESC);
                CREATE INDEX IF NOT EXISTS ix_perf_interview_customers_company_bu_created
                    ON interview_customers (company_id, business_unit_id, created_at DESC);
                CREATE INDEX IF NOT EXISTS ix_perf_inventory_balances_company_variant_onhand
                    ON inventory_balances (company_id, product_variant_id)
                    INCLUDE (on_hand_quantity);
                CREATE INDEX IF NOT EXISTS ix_perf_teacher_payment_allocations_company_snapshot
                    ON teacher_payment_allocations (company_id, teacher_cost_snapshot_id)
                    INCLUDE (amount);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP INDEX IF EXISTS ix_perf_integration_dead_letters_resolved_created;
                DROP INDEX IF EXISTS ix_perf_integration_runs_started_at;
                DROP INDEX IF EXISTS ix_perf_finance_transactions_company_date_bu_type;
                DROP INDEX IF EXISTS ix_perf_profit_allocations_company_bu_allocated;
                DROP INDEX IF EXISTS ix_perf_order_cost_snapshots_company_bu_snapshotted;
                DROP INDEX IF EXISTS ix_perf_sales_orders_company_bu_date;
                DROP INDEX IF EXISTS ix_perf_csca_classes_company_deleted_created;
                DROP INDEX IF EXISTS ix_perf_csca_class_students_class_id_amounts;
                DROP INDEX IF EXISTS ix_perf_courses_company_deleted_created;
                DROP INDEX IF EXISTS ix_perf_questions_bank_created;
                DROP INDEX IF EXISTS ix_perf_ed_tech_customers_company_created;
                DROP INDEX IF EXISTS ix_perf_employees_company_deleted_status_code;
                DROP INDEX IF EXISTS ix_perf_payroll_periods_company_start_date;
                DROP INDEX IF EXISTS ix_perf_interview_customers_company_bu_created;
                DROP INDEX IF EXISTS ix_perf_inventory_balances_company_variant_onhand;
                DROP INDEX IF EXISTS ix_perf_teacher_payment_allocations_company_snapshot;
                """);
        }
    }
}
