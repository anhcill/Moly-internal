# MOLY 3.1.0 · Đối soát đồng bộ và xử lý sự cố

Mở **Đồng bộ và đối soát → Đối soát 30 ngày** bằng tài khoản chủ MOLY. Màn này yêu cầu quyền xem đồng bộ, giao dịch và báo cáo tài chính toàn công ty. Không có tên, email, số điện thoại hay dữ liệu gốc của học viên trong bảng đối soát.

## Đọc số liệu

- Khoản thu và hoàn gồm thanh toán website theo ngày trả, học phí CSCA và Mock Interview theo lần cập nhật gần nhất hoặc ngày tạo trong 30 ngày. Với dữ liệu lũy kế, đối chiếu tất cả giao dịch liên kết theo mã và chiều tiền. Dữ liệu đầu vào là bản đã đồng bộ về MOLY. Bản ghi chưa từng về hệ thống sẽ không xuất hiện.
- Chênh lệch bằng số ghi sổ giao dịch trừ số tại nguồn. Xem cả các dòng lệch bằng 0 nếu thiếu hoặc trùng bút toán. Dùng **Sao chép mã** để lấy mã nội bộ đầy đủ.
- Khớp ngân hàng là tỷ lệ giao dịch SePay đã ghép trong 30 ngày. Chưa phân loại đếm giao dịch chưa có danh mục. Các chỉ số này độc lập với số lệch thu hoàn.
- Lỗi chưa xử lý gồm toàn bộ hàng đợi hiện tại. Lần thành công gần nhất là lần đồng bộ không có bản ghi lỗi. Độ trễ ghi nhận thời gian chờ của cập nhật tài chính cũ nhất.
- Sàn thương mại điện tử và chỉ số sản xuất thời trang nằm ngoài phạm vi bản này.

## Xử lý sự cố

1. Nếu số lần đồng bộ ngừng tăng, kiểm tra cấu hình kết nối, trạng thái dịch vụ nguồn và nhật ký theo giờ. Chỉ đồng bộ lại nguồn đã được cấu hình. Khi thiếu bộ xử lý của một nguồn thật, hệ thống giữ mốc đọc cũ.
2. Nếu một dòng bị lỗi, kiểm tra mã lỗi, đơn vị, khóa ngoại và kỳ khóa. Sửa nguyên nhân trước khi chọn **Xử lý lại dòng đã chọn**. Thao tác này chạy lại bộ xử lý trên dữ liệu lưu. Khi dữ liệu nguồn đã được sửa, đồng bộ lại từ nguồn. Không sửa trạng thái đã xử lý bằng tay.
3. Nếu hàng đợi báo cáo không giảm, kiểm tra kết nối PostgreSQL và tiến trình API. Sự kiện MOLY_FINANCE lưu cùng giao dịch mới hoặc sửa qua dịch vụ ghi sổ. Tiến trình nền đọc sổ và lưu xác nhận cùng lúc đánh dấu đã xử lý, tối đa 200 mục mỗi lượt, chờ 30 giây khi hết lô. Không phát lại khoản thu chỉ vì báo cáo đang chờ.
4. Nếu chênh lệch tiền, tạm dừng thao tác liên quan và chưa khóa tháng. Kiểm tra chứng từ, giao dịch, nhật ký Nợ/Có rồi tải lại. Với tháng đã khóa, dùng [điều chỉnh kỳ sau](INTERNAL-PHASE-5.md).
5. Nếu nghi mất dữ liệu, cô lập tác vụ ghi, lưu mốc sự cố, phục hồi bản sao vào database riêng theo [quy trình sao lưu](BACKUP-RESTORE.md). Xác minh số giao dịch, số dư, tháng khóa và báo cáo trước khi quyết định chuyển dữ liệu. Không đưa dữ liệu khách hàng vào báo lỗi công khai.

## Quyền riêng tư và lưu trữ

Quyền quản lý bản ghi lỗi điều khiển thao tác thử lại. Quyền riêng `Permissions.SyncSensitiveData.Read` cho phép xem mã nguồn và mô tả lỗi chi tiết. SuperAdmin có quyền này. Không ghi nội dung thư, mã đặt lại mật khẩu hoặc phản hồi nhà cung cấp vào log.

Chính sách dọn sau 90 ngày mặc định tắt. Chỉ bật `Operations__TrimAfter90Days=true` khi đã xác nhận thời hạn lưu nội bộ. Mỗi giờ hệ thống ẩn nội dung và mã nguồn của tối đa 200 bản ghi lỗi đã giải quyết thuộc các nguồn giáo dục, dọn tối đa 1.000 cặp sự kiện báo cáo tài chính đã giao. Giữ nguyên lỗi chưa giải quyết, sổ tài chính, bản chốt kỳ và hàng đợi LMS.
