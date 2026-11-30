using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InternalManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCscaTeacherPayrollEditColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "custom_amount",
                table: "csca_teacher_cost_snapshots",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_payable",
                table: "csca_teacher_cost_snapshots",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "salary_visible_to_teacher",
                table: "csca_teacher_cost_snapshots",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "session_override_note",
                table: "csca_teacher_cost_snapshots",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "settlement_notes",
                table: "csca_teacher_cost_snapshots",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "custom_amount",
                table: "csca_teacher_cost_snapshots");

            migrationBuilder.DropColumn(
                name: "is_payable",
                table: "csca_teacher_cost_snapshots");

            migrationBuilder.DropColumn(
                name: "salary_visible_to_teacher",
                table: "csca_teacher_cost_snapshots");

            migrationBuilder.DropColumn(
                name: "session_override_note",
                table: "csca_teacher_cost_snapshots");

            migrationBuilder.DropColumn(
                name: "settlement_notes",
                table: "csca_teacher_cost_snapshots");
        }
    }
}
