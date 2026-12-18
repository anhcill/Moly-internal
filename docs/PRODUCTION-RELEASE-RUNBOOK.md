# MOLY ERP v3.0.0 — Production Release, Observability & Backup Runbook

Tài liệu vận hành cho bản nâng cấp hoàn thiện 10 ngày của **MOLY Internal Management ERP** (Backend .NET 10 + PostgreSQL Railway + Desktop WPF + Web/PWA).

---

## 1. Observability & Health Probes

- **Liveness probe**: `GET /health/live` — trả `200 OK` (`Healthy`) khi process ASP.NET Core còn sống.
- **Readiness probe**: `GET /health/ready` — trả JSON chi tiết kiểm tra:
  1. `PostgreSQL`: kết nối thực tế tới database Railway.
  2. `IntegrationOutboxLag`: cảnh báo trạng thái `Degraded` nếu có bản ghi `IntegrationOutbox` (`Pending`/`Failed`) bị kẹt quá **15 phút**, kèm số lượng `unresolvedDeadLetterCount`.
- **Structured Request Correlation**:
  - `RequestObservabilityMiddleware` tự gắn header `X-Correlation-ID` lên mọi response và mở `ILogger` scope gồm `CorrelationId`, `CompanyId`, `UserId`, `RequestMethod`, `RequestPath`.
  - Mọi request chậm (`>= 1500ms`) tự động ghi `LogWarning`; mọi lỗi `5xx` tự ghi `LogError` kèm mã tra cứu.

## 2. Automated Backup & Restore Drill (RPO ≤ 24h, RTO ≤ 30 phút)

- Workflow [.github/workflows/nightly-backup.yml](file:///c:/Users/ducan/Downloads/Moly/Moly-internal/.github/workflows/nightly-backup.yml) chạy tự động **02:00 sáng giờ VN mỗi ngày** (`0 19 * * *` UTC).
- Secrets cần khai báo trong GitHub Repository Settings → Secrets:
  - `PRODUCTION_DATABASE_URL`: PostgreSQL URI (Railway).
  - `BACKUP_ENCRYPTION_KEY`: Khóa mã hóa AES-256-CBC (lưu an toàn tại Password Manager của Admin).
  - `TELEGRAM_BOT_TOKEN` & `TELEGRAM_CHAT_ID` (tùy chọn): Cảnh báo ngay nếu backup lỗi hoặc khi `ScheduledAlertsWorker` phát hiện công nợ quá hạn / tồn kho thấp / hợp đồng sắp hết hạn.
- **Quy trình Restore Drill định kỳ hàng tháng (trên DB Staging)**:
  1. Tải artifact `.sql.gz.enc` mới nhất từ GitHub Actions.
  2. Giải mã: `openssl enc -d -aes-256-cbc -pbkdf2 -in moly-prod-*.sql.gz.enc -out restore.sql.gz -pass env:BACKUP_KEY`
  3. Phục hồi vào DB Staging: `gunzip -c restore.sql.gz | psql "$STAGING_DATABASE_URL"`
  4. Kiểm tra số lượng bản ghi `users`, `csca_classes`, `csca_class_students`, `finance_transactions`, `journal_entries` và ghi biên bản thời gian khôi phục (RTO).

## 3. Quy trình Deploy Production v3.0.0 lên Railway

Toàn bộ **8 migrations** của 10 ngày nâng cấp đều là **additive** (không xóa cột/bảng cũ, an toàn tuyệt đối cho dữ liệu hiện có trên Railway):

1. `20261217003000_AddUserMustChangePasswordAndResetTokens` (Ngày 1 — IAM)
2. `20261217120000_AddMultiTenancySettingsAndModules` (Ngày 2 — Multi-Tenant Settings & Feature Flags)
3. `20261217190000_AddSaasPlansSubscriptionsAndInvoices` (Ngày 3 — Plans/Subscriptions/Invoices)
4. `20261217200000_AddSePayTransactionsTwoFactorAndSessions` (Ngày 4 — SePay DB Persistence, 2FA TOTP & Sessions)
5. `20261217210000_AddAppNotifications` (Ngày 5 — Operational Notifications)
6. `20261217220000_AddCrmLeadsAndActivities` (Ngày 6 — CRM Leads & Activities)
7. `20261217230000_AddHrAdvancedAndVnTaxColumns` (Ngày 7 — Leave/OT/Contracts & BHXH/PIT)
8. `20261217240000_AddAccountingApWarehouseOpsAndIndexes` (Ngày 8–9 — Kế toán TT133, AP Aging, HĐĐT, PO/Transfer/Stocktake & Composite Indexes)

Khi push nhánh `main` lên Railway (Production có `DatabaseStartup:ApplyMigrationsOnStartup = true`), API sẽ tự động chạy lần lượt 8 migration này trước khi nhận traffic.
