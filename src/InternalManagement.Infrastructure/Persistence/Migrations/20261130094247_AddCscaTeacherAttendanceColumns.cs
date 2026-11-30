using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InternalManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCscaTeacherAttendanceColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "actual_duration_minutes",
                table: "csca_teacher_cost_snapshots",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "admin_override_note",
                table: "csca_teacher_cost_snapshots",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "admin_override_status",
                table: "csca_teacher_cost_snapshots",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "attendance_required",
                table: "csca_teacher_cost_snapshots",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "check_in_at",
                table: "csca_teacher_cost_snapshots",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "check_in_status",
                table: "csca_teacher_cost_snapshots",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "check_out_at",
                table: "csca_teacher_cost_snapshots",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "check_out_status",
                table: "csca_teacher_cost_snapshots",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "early_leave_minutes",
                table: "csca_teacher_cost_snapshots",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "late_minutes",
                table: "csca_teacher_cost_snapshots",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "payroll_eligible",
                table: "csca_teacher_cost_snapshots",
                type: "boolean",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "actual_duration_minutes",
                table: "csca_teacher_cost_snapshots");

            migrationBuilder.DropColumn(
                name: "admin_override_note",
                table: "csca_teacher_cost_snapshots");

            migrationBuilder.DropColumn(
                name: "admin_override_status",
                table: "csca_teacher_cost_snapshots");

            migrationBuilder.DropColumn(
                name: "attendance_required",
                table: "csca_teacher_cost_snapshots");

            migrationBuilder.DropColumn(
                name: "check_in_at",
                table: "csca_teacher_cost_snapshots");

            migrationBuilder.DropColumn(
                name: "check_in_status",
                table: "csca_teacher_cost_snapshots");

            migrationBuilder.DropColumn(
                name: "check_out_at",
                table: "csca_teacher_cost_snapshots");

            migrationBuilder.DropColumn(
                name: "check_out_status",
                table: "csca_teacher_cost_snapshots");

            migrationBuilder.DropColumn(
                name: "early_leave_minutes",
                table: "csca_teacher_cost_snapshots");

            migrationBuilder.DropColumn(
                name: "late_minutes",
                table: "csca_teacher_cost_snapshots");

            migrationBuilder.DropColumn(
                name: "payroll_eligible",
                table: "csca_teacher_cost_snapshots");
        }
    }
}
