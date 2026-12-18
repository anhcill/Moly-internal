using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InternalManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCrmLeadsAndActivities : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "crm_leads",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    business_unit_id = table.Column<Guid>(type: "uuid", nullable: true),
                    business_segment = table.Column<int>(type: "integer", nullable: false),
                    party_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lead_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    full_name = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    phone = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    email = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: true),
                    source = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    interest_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    interested_subject_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    stage = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    assigned_employee_id = table.Column<Guid>(type: "uuid", nullable: true),
                    estimated_value = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    next_follow_up_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    lost_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    converted_entity_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    converted_entity_id = table.Column<Guid>(type: "uuid", nullable: true),
                    converted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    commission_amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                    commission_work_entry_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    created_by = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    updated_by = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    deleted_by = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_crm_leads", x => x.id);
                    table.ForeignKey(
                        name: "fk_crm_leads_employees_assigned_employee_id",
                        column: x => x.assigned_employee_id,
                        principalTable: "employees",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_crm_leads_parties_party_id",
                        column: x => x.party_id,
                        principalTable: "parties",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "crm_lead_activities",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: false),
                    lead_id = table.Column<Guid>(type: "uuid", nullable: false),
                    activity_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    content = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    next_follow_up_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_by = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_crm_lead_activities", x => x.id);
                    table.ForeignKey(
                        name: "fk_crm_lead_activities_crm_leads_lead_id",
                        column: x => x.lead_id,
                        principalTable: "crm_leads",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_crm_leads_assigned_employee_id",
                table: "crm_leads",
                column: "assigned_employee_id");

            migrationBuilder.CreateIndex(
                name: "ix_crm_leads_company_id_assigned_employee_id",
                table: "crm_leads",
                columns: new[] { "company_id", "assigned_employee_id" });

            migrationBuilder.CreateIndex(
                name: "ix_crm_leads_company_id_business_segment_stage",
                table: "crm_leads",
                columns: new[] { "company_id", "business_segment", "stage" });

            migrationBuilder.CreateIndex(
                name: "ix_crm_leads_company_id_lead_code",
                table: "crm_leads",
                columns: new[] { "company_id", "lead_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_crm_leads_company_id_next_follow_up_at",
                table: "crm_leads",
                columns: new[] { "company_id", "next_follow_up_at" });

            migrationBuilder.CreateIndex(
                name: "ix_crm_leads_party_id",
                table: "crm_leads",
                column: "party_id");

            migrationBuilder.CreateIndex(
                name: "ix_crm_lead_activities_company_id_created_at",
                table: "crm_lead_activities",
                columns: new[] { "company_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_crm_lead_activities_lead_id_created_at",
                table: "crm_lead_activities",
                columns: new[] { "lead_id", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "crm_lead_activities");
            migrationBuilder.DropTable(name: "crm_leads");
        }
    }
}
