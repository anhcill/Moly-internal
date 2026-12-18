using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InternalManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSePayTransactionsTwoFactorAndSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "two_factor_enabled",
                table: "users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "two_factor_secret",
                table: "users",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "two_factor_pending_secret",
                table: "users",
                type: "character varying(512)",
                maxLength: 512,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "recovery_codes_hash_json",
                table: "users",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "last_used_at",
                table: "user_refresh_tokens",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "device_name",
                table: "user_refresh_tokens",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "user_agent",
                table: "user_refresh_tokens",
                type: "character varying(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "se_pay_bank_transactions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    se_pay_id = table.Column<long>(type: "bigint", nullable: false),
                    company_id = table.Column<Guid>(type: "uuid", nullable: true),
                    transfer_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    transfer_amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    gateway = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    account_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    reference_code = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    content = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    transaction_date_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    received_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    matched_entity_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    matched_entity_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_se_pay_bank_transactions", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_se_pay_bank_transactions_se_pay_id",
                table: "se_pay_bank_transactions",
                column: "se_pay_id");

            migrationBuilder.CreateIndex(
                name: "ix_se_pay_bank_transactions_reference_code",
                table: "se_pay_bank_transactions",
                column: "reference_code");

            migrationBuilder.CreateIndex(
                name: "ix_se_pay_bank_transactions_transfer_type_received_at_utc",
                table: "se_pay_bank_transactions",
                columns: new[] { "transfer_type", "received_at_utc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "se_pay_bank_transactions");

            migrationBuilder.DropColumn(name: "user_agent", table: "user_refresh_tokens");
            migrationBuilder.DropColumn(name: "device_name", table: "user_refresh_tokens");
            migrationBuilder.DropColumn(name: "last_used_at", table: "user_refresh_tokens");

            migrationBuilder.DropColumn(name: "recovery_codes_hash_json", table: "users");
            migrationBuilder.DropColumn(name: "two_factor_pending_secret", table: "users");
            migrationBuilder.DropColumn(name: "two_factor_secret", table: "users");
            migrationBuilder.DropColumn(name: "two_factor_enabled", table: "users");
        }
    }
}
