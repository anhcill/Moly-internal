# MOLY Internal Management — Backup và Restore PostgreSQL

## Bản sao theo lịch GitHub Actions

[Nightly backup](../.github/workflows/nightly-backup.yml) chạy lúc 02:00 giờ Việt Nam và giữ artifact 30 ngày. Cần cả `PRODUCTION_DATABASE_URL` và `BACKUP_ENCRYPTION_KEY`. Thiếu một trong hai sẽ làm job thất bại. Lưu khóa ứng với từng đợt sao lưu trong kho bí mật riêng. Nếu có cấu hình Telegram, job thử gửi cảnh báo khi lỗi. Kiểm tra thêm trạng thái job trên GitHub.

Bản theo lịch là SQL nén gzip và mã hóa, khác với tệp custom `.dump` của PowerShell bên dưới. Tải và giải nén artifact từ lần chạy thành công. Trong thư mục chứa đúng một tệp `.sql.gz.enc` cùng `SHA256SUMS`, dùng Bash với PostgreSQL client tương thích trên máy thử cô lập. Chỉ dùng database mới tạo, trống. Nạp khóa và thông tin đăng nhập thử từ kho bí mật. Không dùng URL production để phục hồi.

```bash
set -euo pipefail
: "${BACKUP_KEY:?Missing backup key}"
: "${EMPTY_DRILL_DATABASE_URL:?Missing isolated restore target}"
sha256sum -c SHA256SUMS
openssl enc -d -aes-256-cbc -pbkdf2 -in ./*.sql.gz.enc -pass env:BACKUP_KEY \
  | gzip -dc | psql -X --single-transaction -v ON_ERROR_STOP=1 --dbname="$EMPTY_DRILL_DATABASE_URL" -f -
```

Nếu phục hồi thất bại, giữ nhật ký không chứa dữ liệu cá nhân, kiểm tra phiên bản client, khóa và tệp. Dùng database trống khác cho lần thử tiếp theo. Tắt worker, webhook và email ra ngoài khi kiểm tra bản phục hồi. Ghi thời điểm chụp dữ liệu, thời gian phục hồi, số giao dịch, tổng thu chi, số học viên và kết quả mở ứng dụng. Kiểm tra giải mã trong workflow chỉ xác nhận cấu trúc tệp.

### Đối chiếu sau phục hồi

Chạy bằng tài khoản chỉ đọc, thay `COMPANY_ID` bằng UUID công ty và chọn ngày đầu tháng theo giờ Việt Nam.

```bash
psql -X -q --csv --dbname="$EMPTY_DRILL_DATABASE_URL" \
  -v company_id="$COMPANY_ID" -v month=2026-12-01 \
  -f scripts/audit-internal.sql > exceptions.csv
```

[Báo cáo](../scripts/audit-internal.sql) trả về mã bản ghi, mã chứng từ nếu có, số tiền và lý do. Phạm vi gồm giao dịch phát sinh, sao kê đã gán công ty và học viên ghi danh trong tháng. Các tham chiếu lặp có thể là khoản trả nhiều đợt hợp lệ. Một bản ghi có thể có nhiều dấu hiệu. Đối chiếu từng dòng trước khi kết luận. Không tự sửa dữ liệu hoặc phát lại thanh toán từ báo cáo.

Để thử báo cáo với [dữ liệu giả lập](../tests/fixtures/internal-audit.sql), nạp riêng tệp đó bằng `psql -X -v ON_ERROR_STOP=1 -f tests/fixtures/internal-audit.sql` vào **database thử mới, chưa có schema ứng dụng**. Đặt UUID công ty là `11111111-1111-1111-1111-111111111111`. Tháng 11/2026 có 0 dòng, tháng 12 có 7 dòng gồm 1 khoản lệch, 1 thiếu bút toán, 1 thiếu liên kết học viên, 2 dòng cùng tham chiếu ngân hàng và 2 dòng chưa ghép. Tổng ròng hai tháng là 500.000 đ. Đây là dữ liệu thử rút gọn, không dùng để khởi động ứng dụng.

## Backup

Khởi động PostgreSQL trước:

```powershell
docker compose -f docker/docker-compose.yml up -d postgres
```

Tạo file backup dạng PostgreSQL custom format:

```powershell
powershell -ExecutionPolicy Bypass -File docker/backup.ps1
```

Có thể chỉ định thư mục lưu riêng, tránh đưa dữ liệu nhạy cảm vào source:

```powershell
powershell -ExecutionPolicy Bypass -File docker/backup.ps1 `
  -OutputDirectory C:\MOLY-Backups
```

Script trả về đường dẫn file, kích thước và SHA-256 để lưu vào nhật ký vận hành.

## Restore

Restore có `--clean --if-exists`, nghĩa là dữ liệu hiện tại trong database sẽ bị thay thế bởi backup. Hãy kiểm tra đúng file và giữ lại backup hiện tại trước khi chạy.

```powershell
powershell -ExecutionPolicy Bypass -File docker/restore.ps1 `
  -BackupFile C:\MOLY-Backups\moli-20260819-120000.dump `
  -ConfirmRestore
```

Không ghi mật khẩu vào command line. Script lấy `POSTGRES_USER`, `POSTGRES_PASSWORD` và `POSTGRES_DB` từ biến môi trường; nếu không có sẽ dùng giá trị mặc định của `docker-compose.yml`.

## Kiểm thử tự động

Test backup/restore thật chạy trong PostgreSQL Testcontainer và mặc định không chạy khi chưa bật Docker:

```powershell
$env:RUN_POSTGRES_TESTS = "true"
dotnet test tests/InternalManagement.IntegrationTests/InternalManagement.IntegrationTests.csproj `
  --filter FullyQualifiedName~PostgreSqlIntegrationTests
```

Test sẽ chạy migration, ghi dữ liệu đánh dấu, backup bằng `pg_dump`, xóa dữ liệu, restore bằng `pg_restore` rồi xác nhận bản ghi quay lại.
