using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InternalManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFaceAttendanceAndPerformanceIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Face ID / LMS synchronization metadata on attendance_records
            migrationBuilder.Sql("""
                ALTER TABLE attendance_records
                    ADD COLUMN IF NOT EXISTS source character varying(32) NOT NULL DEFAULT 'Manual',
                    ADD COLUMN IF NOT EXISTS late_minutes integer NOT NULL DEFAULT 0,
                    ADD COLUMN IF NOT EXISTS early_leave_minutes integer NOT NULL DEFAULT 0,
                    ADD COLUMN IF NOT EXISTS actual_duration_minutes integer NULL,
                    ADD COLUMN IF NOT EXISTS face_confidence_score numeric(5,2) NULL,
                    ADD COLUMN IF NOT EXISTS verification_provider character varying(40) NULL,
                    ADD COLUMN IF NOT EXISTS session_count integer NOT NULL DEFAULT 0,
                    ADD COLUMN IF NOT EXISTS notes character varying(500) NULL,
                    ADD COLUMN IF NOT EXISTS synced_at timestamp with time zone NULL;
                ALTER TABLE attendance_records
                    ALTER COLUMN work_hours TYPE numeric(5,2);
                """);

            // 2. Face ID verification scores & provider on csca_teacher_cost_snapshots
            migrationBuilder.Sql("""
                ALTER TABLE csca_teacher_cost_snapshots
                    ADD COLUMN IF NOT EXISTS check_in_liveness_score numeric(5,2) NULL,
                    ADD COLUMN IF NOT EXISTS check_in_face_similarity numeric(5,2) NULL,
                    ADD COLUMN IF NOT EXISTS check_in_provider character varying(40) NULL,
                    ADD COLUMN IF NOT EXISTS check_out_liveness_score numeric(5,2) NULL,
                    ADD COLUMN IF NOT EXISTS check_out_face_similarity numeric(5,2) NULL,
                    ADD COLUMN IF NOT EXISTS check_out_provider character varying(40) NULL;
                """);

            // 3. Performance composite indexes eliminating hot sequential scans
            migrationBuilder.Sql("""
                CREATE INDEX IF NOT EXISTS ix_integration_inboxes_source_status_event_received
                    ON integration_inboxes (source_system, status, event_type, received_at);
                CREATE INDEX IF NOT EXISTS ix_integration_inboxes_status_received
                    ON integration_inboxes (status, received_at);
                CREATE INDEX IF NOT EXISTS ix_csca_teacher_cost_snapshots_company_source_current_start
                    ON csca_teacher_cost_snapshots (company_id, source_system, is_current, start_time);
                CREATE INDEX IF NOT EXISTS ix_csca_teacher_cost_snapshots_company_employee_current_start
                    ON csca_teacher_cost_snapshots (company_id, employee_id, is_current, start_time);
                CREATE INDEX IF NOT EXISTS ix_profit_allocations_company_ref_type_ref_id
                    ON profit_allocations (company_id, reference_type, reference_id);
                CREATE INDEX IF NOT EXISTS ix_csca_classes_company_bu_deleted
                    ON csca_classes (company_id, business_unit_id, is_deleted);
                CREATE INDEX IF NOT EXISTS ix_csca_class_students_class_payment_status
                    ON csca_class_students (class_id, payment_status);
                CREATE INDEX IF NOT EXISTS ix_csca_class_students_email
                    ON csca_class_students (email);
                CREATE INDEX IF NOT EXISTS ix_csca_class_staffs_employee_class
                    ON csca_class_staffs (employee_id, class_id);
                CREATE INDEX IF NOT EXISTS ix_attendance_records_company_date
                    ON attendance_records (company_id, date);
                CREATE INDEX IF NOT EXISTS ix_attendance_records_company_bu_date
                    ON attendance_records (company_id, business_unit_id, date);
                CREATE INDEX IF NOT EXISTS ix_attendance_records_company_source_date
                    ON attendance_records (company_id, source, date);
                CREATE INDEX IF NOT EXISTS ix_employees_company_deleted_bu
                    ON employees (company_id, is_deleted, business_unit_id);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP INDEX IF EXISTS ix_integration_inboxes_source_status_event_received;
                DROP INDEX IF EXISTS ix_integration_inboxes_status_received;
                DROP INDEX IF EXISTS ix_csca_teacher_cost_snapshots_company_source_current_start;
                DROP INDEX IF EXISTS ix_csca_teacher_cost_snapshots_company_employee_current_start;
                DROP INDEX IF EXISTS ix_profit_allocations_company_ref_type_ref_id;
                DROP INDEX IF EXISTS ix_csca_classes_company_bu_deleted;
                DROP INDEX IF EXISTS ix_csca_class_students_class_payment_status;
                DROP INDEX IF EXISTS ix_csca_class_students_email;
                DROP INDEX IF EXISTS ix_csca_class_staffs_employee_class;
                DROP INDEX IF EXISTS ix_attendance_records_company_date;
                DROP INDEX IF EXISTS ix_attendance_records_company_bu_date;
                DROP INDEX IF EXISTS ix_attendance_records_company_source_date;
                DROP INDEX IF EXISTS ix_employees_company_deleted_bu;
                """);

            migrationBuilder.Sql("""
                ALTER TABLE attendance_records
                    DROP COLUMN IF EXISTS source,
                    DROP COLUMN IF EXISTS late_minutes,
                    DROP COLUMN IF EXISTS early_leave_minutes,
                    DROP COLUMN IF EXISTS actual_duration_minutes,
                    DROP COLUMN IF EXISTS face_confidence_score,
                    DROP COLUMN IF EXISTS verification_provider,
                    DROP COLUMN IF EXISTS session_count,
                    DROP COLUMN IF EXISTS notes,
                    DROP COLUMN IF EXISTS synced_at;
                ALTER TABLE csca_teacher_cost_snapshots
                    DROP COLUMN IF EXISTS check_in_liveness_score,
                    DROP COLUMN IF EXISTS check_in_face_similarity,
                    DROP COLUMN IF EXISTS check_in_provider,
                    DROP COLUMN IF EXISTS check_out_liveness_score,
                    DROP COLUMN IF EXISTS check_out_face_similarity,
                    DROP COLUMN IF EXISTS check_out_provider;
                """);
        }
    }
}
