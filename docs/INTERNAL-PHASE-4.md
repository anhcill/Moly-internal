# MOLY · Dự báo dòng tiền 30 ngày

## Xem nhanh

- Trên Desktop, chọn phạm vi trên Dashboard rồi bấm **Dự báo 30 ngày**. Chọn ngày để xem từng khoản. Chọn **Chưa tính** để tìm khoản thiếu ngày và khoản thu đã quá hạn.
- Trên điện thoại, vào **Trang chủ**, **Tài chính → Báo cáo** hoặc **Bảng lương**. Mở **Xem lịch và đặt ngưỡng**, chọn phạm vi, nhập ngưỡng rồi bấm **Tính lại dự báo**. Mở từng ngày để xem nguồn tiền, học viên hoặc kỳ lương.
- Trong hồ sơ học viên, mở **Sổ học phí → Thu và hoàn**. Chỉ các ghi danh cùng mã hồ sơ đã liên kết được tổng hợp. Trong lớp, mở **Công nợ của lớp** để tìm học viên còn phải thu.
- Chọn **Làm mới** khi cần dữ liệu mới. Kiểm tra giờ cập nhật trước khi đối chiếu. Hai màn hình dùng chung API, mỗi lần mở lấy số liệu tại thời điểm đó.

## Đọc các số

Dự báo từ hôm nay đến hết ngày thứ 30 theo giờ Việt Nam. Số đầu kỳ là tổng số dư quỹ hiện tại trong phạm vi toàn công ty khi có quyền xem. Quỹ chưa được chia theo đơn vị. Có thể nhập số dư giả định cho từng phạm vi. Khi thiếu số dư, ứng dụng vẫn hiển thị lịch nhưng để trống các số dư dự báo.

| Kịch bản | Cách tính cuối mỗi ngày |
| --- | --- |
| Thận trọng | Số đầu kỳ trừ lũy kế các khoản chi đến hạn |
| Dự kiến | Số thận trọng cộng lũy kế các khoản thu có lịch |
| Cảnh báo | Ngày đầu tiên số dư cuối ngày thấp hơn ngưỡng đã chọn |

Các khoản chi gồm dư nợ nhà cung cấp, kế hoạch chi còn mở và kỳ lương đã duyệt khi có ngày giả định. Chi quá hạn được đưa vào hôm nay. Học phí còn nợ và kế hoạch thu chỉ tính khi còn lịch hợp lệ. Khoản thiếu ngày hay thu đã quá hạn được tách riêng. Khi tất toán hoặc hủy khoản gốc, làm mới để loại khoản đó. Giao dịch thủ công cùng số tiền chưa đủ để tự tất toán kế hoạch.

**Ngày trả lương** là giả định cho tất cả kỳ lương nhân sự đã duyệt chưa chi trong phạm vi đã chọn. Bỏ trống để giữ trong danh sách chưa tính. Công giáo viên chưa được đưa vào kỳ lương hoặc kế hoạch chi chưa có lịch thanh toán xác nhận. Tránh nhập một khoản lương hoặc học phí hai lần trong kế hoạch. Dự báo không thay đổi ngày chi, số dư hay sổ kế toán. Các tham số giả định chỉ áp dụng trong màn hình hiện tại.

## Ví dụ đối chiếu

| Ngày | Biến động | Thận trọng | Dự kiến |
| --- | --- | ---: | ---: |
| 20/12 | Số dư quỹ | 20.000.000 đ | 20.000.000 đ |
| 21/12 | Hẹn thu học phí 8.000.000 đ | 20.000.000 đ | 28.000.000 đ |
| 25/12 | Giả định trả lương 25.000.000 đ | −5.000.000 đ | 3.000.000 đ |

Nếu đặt ngưỡng 4.000.000 đ, cả hai kịch bản đều cảnh báo ngày 25/12. Nếu ngưỡng là 3.000.000 đ, chỉ kịch bản thận trọng cảnh báo.

## Mất mạng khi ghi tiền

Giữ phiếu đang mở. Khi có mạng, bấm **Kiểm tra phiếu**. Nếu máy chủ đã ghi nhận mã đó, ứng dụng tải lại dữ liệu. Nếu chưa thấy phiếu, kiểm tra số liệu rồi xác nhận gửi lại cùng mã. Nếu kiểm tra thất bại, cần kiểm tra lại trước khi gửi. Mã được giữ trong bộ nhớ của biểu mẫu hiện tại. Khi đã đóng biểu mẫu hoặc tải lại ứng dụng, đối chiếu sổ giao dịch trước khi lập phiếu mới.

API và PWA phải được cập nhật cùng phiên bản. API tính dự báo qua `POST /api/v1/dashboard/forecast` và kiểm tra mã qua `POST /api/v1/finance/workspace/cash-check`. Hai yêu cầu chỉ đọc. PWA không lưu phản hồi vào bộ nhớ ngoại tuyến và không tự gửi phiếu khi có mạng trở lại. Chưa có bước phát hành lên hệ thống đang chạy.
