using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace InternalManagement.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTeacherPaymentDetailsAndProof : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "bank_account_holder_snapshot",
                table: "teacher_payments",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "bank_account_number_snapshot",
                table: "teacher_payments",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "bank_name_snapshot",
                table: "teacher_payments",
                type: "character varying(150)",
                maxLength: 150,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "bonus_snapshot",
                table: "teacher_payments",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "deduction_snapshot",
                table: "teacher_payments",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "gross_earned_snapshot",
                table: "teacher_payments",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "lms_sync_error",
                table: "teacher_payments",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "lms_sync_status",
                table: "teacher_payments",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "NotLinked");

            migrationBuilder.AddColumn<DateTime>(
                name: "lms_synced_at",
                table: "teacher_payments",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "net_payable_snapshot",
                table: "teacher_payments",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "payment_method",
                table: "teacher_payments",
                type: "character varying(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "BankTransfer");

            migrationBuilder.AddColumn<string>(
                name: "period_label",
                table: "teacher_payments",
                type: "character varying(60)",
                maxLength: 60,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "proof_document_id",
                table: "teacher_payments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "proof_file_name",
                table: "teacher_payments",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "proof_url",
                table: "teacher_payments",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "receipt_code",
                table: "teacher_payments",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "remaining_after_this",
                table: "teacher_payments",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "settled_before_this",
                table: "teacher_payments",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "settlement_status_after",
                table: "teacher_payments",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "paid");

            migrationBuilder.AddColumn<string>(
                name: "transfer_reference",
                table: "teacher_payments",
                type: "character varying(120)",
                maxLength: 120,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "bank_account_holder_snapshot",
                table: "teacher_payments");

            migrationBuilder.DropColumn(
                name: "bank_account_number_snapshot",
                table: "teacher_payments");

            migrationBuilder.DropColumn(
                name: "bank_name_snapshot",
                table: "teacher_payments");

            migrationBuilder.DropColumn(
                name: "bonus_snapshot",
                table: "teacher_payments");

            migrationBuilder.DropColumn(
                name: "deduction_snapshot",
                table: "teacher_payments");

            migrationBuilder.DropColumn(
                name: "gross_earned_snapshot",
                table: "teacher_payments");

            migrationBuilder.DropColumn(
                name: "lms_sync_error",
                table: "teacher_payments");

            migrationBuilder.DropColumn(
                name: "lms_sync_status",
                table: "teacher_payments");

            migrationBuilder.DropColumn(
                name: "lms_synced_at",
                table: "teacher_payments");

            migrationBuilder.DropColumn(
                name: "net_payable_snapshot",
                table: "teacher_payments");

            migrationBuilder.DropColumn(
                name: "payment_method",
                table: "teacher_payments");

            migrationBuilder.DropColumn(
                name: "period_label",
                table: "teacher_payments");

            migrationBuilder.DropColumn(
                name: "proof_document_id",
                table: "teacher_payments");

            migrationBuilder.DropColumn(
                name: "proof_file_name",
                table: "teacher_payments");

            migrationBuilder.DropColumn(
                name: "proof_url",
                table: "teacher_payments");

            migrationBuilder.DropColumn(
                name: "receipt_code",
                table: "teacher_payments");

            migrationBuilder.DropColumn(
                name: "remaining_after_this",
                table: "teacher_payments");

            migrationBuilder.DropColumn(
                name: "settled_before_this",
                table: "teacher_payments");

            migrationBuilder.DropColumn(
                name: "settlement_status_after",
                table: "teacher_payments");

            migrationBuilder.DropColumn(
                name: "transfer_reference",
                table: "teacher_payments");
        }
    }
}
