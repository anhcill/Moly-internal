# MOLY · Nghiệm thu giai đoạn 1

Phạm vi theo [kế hoạch dùng nội bộ](INTERNAL-UPGRADE-PLAN.md). Các thay đổi trong đợt này không yêu cầu migration mới. Chưa triển khai lên môi trường thật.

## Khi sử dụng

| Tình huống | Cách xử lý |
| --- | --- |
| Sửa giao dịch qua luồng ghi sổ tự động | Kiểm tra cả kỳ gốc và kỳ đích. Khi được phép sửa, đối chiếu chứng từ, giao dịch, tổng Nợ/Có và từng dòng bút toán. Nếu có nhiều bút toán cho cùng giao dịch hoặc mẫu không hợp lệ, chuyển sang đối soát thủ công. |
| Nhập danh sách học viên | Tải mẫu, xem trước, kiểm tra dòng lỗi và dòng trùng, sau đó mới xác nhận. Hệ thống gọi quy trình ghi danh theo từng dòng hợp lệ. Nếu gián đoạn, xem trước lại để kiểm tra các dòng đã nhập. |
| Một bản ghi đồng bộ lỗi | Chọn thử lại khi nguyên nhân đã được xử lý. Thao tác này dùng dữ liệu đã lưu. Nếu nguồn đã sửa nội dung hoặc thiếu dữ liệu, chạy đồng bộ từ nguồn và kiểm tra kết quả trước khi xử lý tiếp. |
| Hóa đơn điện tử | Chỉ môi trường kiểm thử tự động có thể mô phỏng phát hành và hủy. Tạo nháp vẫn dùng được. Không dùng mã phát hành thử để xác nhận với khách hàng. |
| Kiểm tra số liệu và bản sao | Theo [hướng dẫn sao lưu và đối chiếu](BACKUP-RESTORE.md). Báo cáo SQL chỉ đọc, không sửa lịch sử. |

## Kết quả trên PostgreSQL cục bộ

- Tạo hai database riêng cho nguồn và bản phục hồi. Dùng [dữ liệu rút gọn](../tests/fixtures/internal-audit.sql), không sao chép dữ liệu thật. Kiểm tra được trường hợp lệnh xuất thất bại khi tên database không tồn tại.
- Xuất SQL bằng `pg_dump --no-owner --no-acl`, phục hồi bằng `psql`. Tệp mẫu 6.896 byte, thời gian nạp khoảng 1 giây. Trước và sau phục hồi đều có 3 giao dịch, tổng ròng 500.000 đ. Kỳ tháng 11/2026 không có ngoại lệ. Kỳ tháng 12/2026 trả về đúng 7 dòng dự kiến, bao gồm cả giao dịch lúc 00:00 giờ Việt Nam. Thời gian này chỉ áp dụng cho bộ dữ liệu mẫu.
- Cơ sở dữ liệu thử thứ hai dùng schema MOLY với 53 migration. Ghi 500.000 đ, gửi lại yêu cầu, sau đó sửa thành 650.000 đ. [Báo cáo đối chiếu](../scripts/audit-internal.sql) không phát hiện ngoại lệ. Phục hồi sang database trống khác cho kết quả một bút toán với tổng Nợ và Có cùng bằng 650.000 đ.
- Kiểm tra hoàn tác bằng cách sửa tiếp thành 700.000 đ và cố tình đặt số bút toán dài hơn giới hạn của PostgreSQL. Sau khi lưu thất bại, đọc lại từ database cho thấy chứng từ, giao dịch và bút toán vẫn là 650.000 đ.

## Kiểm thử tự động

Build Release thành công. Đã chạy 297 kiểm thử đơn vị, 77 kiểm thử tích hợp API dùng database trong bộ nhớ và 109 kiểm thử Desktop. Các nhóm này đều đạt. Máy thử không có Docker nên phần PostgreSQL dùng cụm tạm cục bộ qua `initdb` và `pg_ctl`. Bộ [PostgreSQL Testcontainers](../tests/InternalManagement.IntegrationTests/PostgreSqlIntegrationTests.cs) vẫn cần chạy trên CI, bao gồm ca hoàn tác mới.

## Trước khi đưa vào sử dụng

1. Xác nhận hai secret của workflow sao lưu đã được cấu hình. Tải artifact mã hóa từ lần chạy thành công, kiểm tra SHA-256, thử giải mã, phục hồi trên môi trường riêng rồi mở ứng dụng với các dịch vụ gửi ra ngoài đã tắt. Kiểm tra kênh nhận cảnh báo bằng một lần chạy thử riêng.
2. Dùng tài khoản thử được giới hạn quyền và tài khoản chủ MOLY để kiểm tra nhập Excel, dữ liệu lớp và đồng bộ LMS. Kiểm tra các bản ghi đồng bộ từng được đóng bằng cơ chế cũ bằng cách đối chiếu với nguồn. Bản nâng cấp không tự mở lại các bản ghi đó.
3. Đối chiếu một kỳ đã khóa và một kỳ mở từ bản sao có dữ liệu vận hành. Ghi lại chênh lệch, lý do và người xác nhận. Không sửa hàng loạt, không phát lại khoản thu, không tự gửi thông báo.
4. Nếu có lỗi, tạm ngừng thao tác ghi liên quan. Giữ nhật ký và đối chiếu các giao dịch đã thực hiện trước khi quay lại bản tương thích. Không khôi phục đè lên hệ thống đang hoạt động.
