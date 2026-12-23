# Đóng kỳ tháng trên MOLY Desktop

Trong **Tài chính công ty**, chọn **Đóng kỳ tháng**. Mặc định mở tháng trước theo giờ Việt Nam. Phạm vi là toàn công ty, độc lập với khoảng ngày ở màn hình tổng hợp. Chỉ khóa sau khi kết thúc tháng. PWA giữ nguyên.

## Trước khi sử dụng

- Sao lưu cơ sở dữ liệu theo [quy trình phát hành](PRODUCTION-RELEASE-RUNBOOK.md), kiểm thử phục hồi và áp dụng migration `20261223120000_AddMonthEnd` cùng bản API mới trước khi dùng Desktop mới. Migration không tự khóa kỳ và không tự tạo bút toán.
- Người xem cần quyền xem báo cáo tài chính, giao dịch và toàn bộ bảng lương, với phạm vi công ty. Tài khoản gắn đơn vị cần thêm quyền quản lý người dùng như tài khoản quản trị tổng. Thao tác ghi cần cả `Permissions.FinanceMonth.Close` và `Permissions.FinanceTransactions.Manage`. SuperAdmin có sẵn quyền. Đăng nhập lại sau khi cập nhật quyền.
- Các tháng đã khóa từ bản cũ mà thiếu báo cáo lưu sẵn vẫn giữ khóa. Không dựng lại số liệu giả cho các tháng đó.

## Quy trình cuối tháng

1. Chọn tháng, lọc theo nhóm lỗi và dùng **Sao chép mã** để tra nguồn. Kiểm tra các khoản thu, hoàn, học phí, SePay chưa ghép, đơn ghi doanh thu trước khi giao, giá vốn tạm tính, lương đã trả thiếu chứng từ hoặc lệch tiền, bút toán thiếu hay mất cân đối. Sửa tại nghiệp vụ gốc và tải lại. Chỉ dùng **Lập bút toán** sau khi kiểm tra giao dịch gốc và chắc chắn chưa ghi thủ công. Nút này dùng quy tắc hạch toán tự động hiện có.
2. Xem **Phân bổ lương**. Mỗi phiếu lương thuộc một kỳ chi, liên kết một giao dịch và chứng từ chi. Một phiếu nhận một đích là lớp CSCA, khách Mock Interview, lệnh sản xuất hoặc chi phí chung. Mặc định là chi phí chung. **Sao chép mã chi** lấy mã giao dịch. Lựa chọn chỉ lưu khi khóa, tải lại sẽ bỏ lựa chọn chưa lưu. Phân bổ phục vụ phân tích theo nơi nhận, không ghi thêm phiếu chi hay thay đổi giá vốn sản phẩm.
3. Kiểm tra P&L lấy từ sổ đã ghi theo nhóm 511, 632 và 642. Bốn thẻ hiển thị số đang ghi sổ. Trả lương ghi Nợ 334 / Có 112. Tùy chọn ghi chi phí lương Nợ 642 / Có 334 **mặc định tắt**. Số gợi ý tính theo thực lĩnh đã chi trừ tổng phát sinh Có nhóm 334 trong tháng, tối thiểu bằng 0. Đây là ước tính nội bộ, có thể chênh với chi phí lương gộp, ứng trước hoặc khoản đã trích ở kỳ khác. Chỉ chọn nếu đã kiểm tra đúng số còn thiếu. Khi cần phân bổ theo cơ sở dồn tích hoặc số tiền khác, ghi bút toán phù hợp trong sổ trước khi tải lại và giữ tùy chọn tắt.
4. Chọn **Khóa tháng** và đọc số tiền ghi thêm, lợi nhuận dự kiến cùng số phiếu vào chi phí chung. Máy chủ kiểm tra lại số liệu và quyền trong giao dịch. Nếu số đã thay đổi hãy tải lại. Khi lưu thành công, báo cáo, chi tiết phân bổ, thời gian và người khóa được lưu cố định. PostgreSQL chặn thêm, sửa, xóa giao dịch, bút toán và dòng sổ trong kỳ khóa.
5. Để bổ sung sau khi khóa, chọn tháng gốc rồi mở **Điều chỉnh**. Nhập ngày thuộc tháng sau còn mở đến hôm nay, tài khoản Nợ và Có khác nhau, số tiền dương và lý do. Số mới đi vào sổ kỳ sau. Lịch sử hiển thị trên tháng gốc, báo cáo đã khóa giữ nguyên. Không có chức năng mở khóa.

## Kiểm tra kỹ thuật

Các tuyến dùng tiền tố `api/v1/finance/month-end/{year}/{month}`. GET lấy báo cáo và phiên bản. POST `journals/{transactionId}` lập bút toán thiếu, POST `close` kiểm tra phiên bản và chốt, POST `adjustments` nhận mã thao tác để tránh lặp khi thử lại. Trạng thái HTTP 409 yêu cầu xem lại dữ liệu. Việc khóa dùng khóa bảng PostgreSQL trong thời gian ngắn của giao dịch ghi, có thể làm các thao tác ghi khác chờ.

Chạy `MonthEndTests`, `Day1EducationPayrollSyncTests` và `WpfCompositionTests`. Bài `ClosingProtectsLedgerAndPostsCorrectionInLaterMonth` dùng PostgreSQL qua Docker khi đặt `RUN_POSTGRES_TESTS=true`. Không thử khóa trên cơ sở dữ liệu đang dùng.
