using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InternalManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMolySubjectCodeAndVipGrantLogs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "moly_subject_code",
                table: "csca_classes",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "moly_vip_grant_logs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    student_email = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    student_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    granted_subjects_json = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "[]"),
                    tier = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "vip"),
                    duration_days = table.Column<int>(type: "integer", nullable: false),
                    fixed_expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "GrantedImmediate"),
                    source_class_codes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    moly_user_id = table.Column<int>(type: "integer", nullable: true),
                    moly_pending_grant_ids_json = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    moly_expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    performed_by = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    error_message = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_moly_vip_grant_logs", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_moly_vip_grant_logs_company_id_created_at",
                table: "moly_vip_grant_logs",
                columns: new[] { "company_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_moly_vip_grant_logs_student_email",
                table: "moly_vip_grant_logs",
                column: "student_email");

            migrationBuilder.Sql(@"
                UPDATE csca_classes
                SET moly_subject_code = CASE
                    WHEN LOWER(name) LIKE '%xã hội%' OR LOWER(name) LIKE '%xa hoi%' OR LOWER(name) LIKE '%ttxh%' THEN 'CHINESE_SOC'
                    WHEN LOWER(name) LIKE '%tự nhiên%' OR LOWER(name) LIKE '%tu nhien%' OR LOWER(name) LIKE '%tttn%' THEN 'CHINESE_SCI'
                    WHEN LOWER(name) LIKE '%toán%' OR LOWER(name) LIKE '%toan%' OR LOWER(name) LIKE '%math%' THEN 'MATH'
                    WHEN LOWER(name) LIKE '%vật lý%' OR LOWER(name) LIKE '%vat ly%' OR LOWER(name) LIKE '%vật lí%' OR LOWER(name) LIKE '%physics%' THEN 'PHYSICS'
                    WHEN LOWER(name) ~ '(^|[^a-zà-ỹ])(hóa|hoá|chemistry)([^a-zà-ỹ]|$)' THEN 'CHEMISTRY'
                    ELSE NULL
                END
                WHERE moly_subject_code IS NULL;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "moly_vip_grant_logs");

            migrationBuilder.DropColumn(
                name: "moly_subject_code",
                table: "csca_classes");
        }
    }
}
