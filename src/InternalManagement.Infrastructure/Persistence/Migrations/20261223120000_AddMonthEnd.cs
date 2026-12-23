using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace InternalManagement.Infrastructure.Persistence.Migrations;

[DbContext(typeof(ApplicationDbContext))]
[Migration("20261223120000_AddMonthEnd")]
public sealed class AddMonthEnd : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("snapshot_json", "monthly_closings", type: "text", nullable: true);
        migrationBuilder.AddColumn<Guid>("disbursement_transaction_id", "payroll_periods", type: "uuid", nullable: true);
        migrationBuilder.AddColumn<DateTime>("paid_at", "payroll_periods", type: "timestamp with time zone", nullable: true);
        migrationBuilder.Sql("""
            CREATE UNIQUE INDEX ux_company_month_snapshot ON monthly_closings(company_id,year,month)
                WHERE business_unit_id IS NULL AND is_locked AND snapshot_json IS NOT NULL;

            CREATE FUNCTION moly_assert_open(cid uuid, posted timestamptz) RETURNS void LANGUAGE plpgsql AS $$
            DECLARE local_date date := (posted AT TIME ZONE 'Asia/Ho_Chi_Minh')::date;
            BEGIN
                IF EXISTS (SELECT 1 FROM monthly_closings WHERE company_id = cid AND is_locked
                    AND year = EXTRACT(YEAR FROM local_date) AND month = EXTRACT(MONTH FROM local_date)) THEN
                    RAISE EXCEPTION 'MOLY_MONTH_LOCKED';
                END IF;
            END $$;

            CREATE FUNCTION moly_guard_ledger() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF TG_TABLE_NAME = 'journal_lines' THEN
                    IF TG_OP <> 'INSERT' THEN
                        PERFORM moly_assert_open(company_id,entry_date) FROM journal_entries WHERE id = OLD.journal_entry_id;
                    END IF;
                    IF TG_OP <> 'DELETE' THEN
                        PERFORM moly_assert_open(company_id,entry_date) FROM journal_entries WHERE id = NEW.journal_entry_id;
                    END IF;
                ELSIF TG_TABLE_NAME = 'journal_entries' THEN
                    IF TG_OP <> 'INSERT' THEN PERFORM moly_assert_open(OLD.company_id,OLD.entry_date); END IF;
                    IF TG_OP <> 'DELETE' THEN PERFORM moly_assert_open(NEW.company_id,NEW.entry_date); END IF;
                ELSE
                    IF TG_OP <> 'INSERT' THEN PERFORM moly_assert_open(OLD.company_id,OLD.transaction_date); END IF;
                    IF TG_OP <> 'DELETE' THEN PERFORM moly_assert_open(NEW.company_id,NEW.transaction_date); END IF;
                END IF;
                IF TG_OP = 'DELETE' THEN RETURN OLD; END IF;
                RETURN NEW;
            END $$;

            CREATE TRIGGER guard_month BEFORE INSERT OR UPDATE OR DELETE ON finance_transactions
                FOR EACH ROW EXECUTE FUNCTION moly_guard_ledger();
            CREATE TRIGGER guard_month BEFORE INSERT OR UPDATE OR DELETE ON journal_entries
                FOR EACH ROW EXECUTE FUNCTION moly_guard_ledger();
            CREATE TRIGGER guard_month BEFORE INSERT OR UPDATE OR DELETE ON journal_lines
                FOR EACH ROW EXECUTE FUNCTION moly_guard_ledger();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TRIGGER guard_month ON journal_lines;
            DROP TRIGGER guard_month ON journal_entries;
            DROP TRIGGER guard_month ON finance_transactions;
            DROP FUNCTION moly_guard_ledger();
            DROP FUNCTION moly_assert_open(uuid,timestamptz);
            DROP INDEX ux_company_month_snapshot;
            """);
        migrationBuilder.DropColumn("snapshot_json", "monthly_closings");
        migrationBuilder.DropColumn("disbursement_transaction_id", "payroll_periods");
        migrationBuilder.DropColumn("paid_at", "payroll_periods");
    }
}
