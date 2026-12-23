# MOLY · Đối chiếu học phí và lương giáo viên

Trong ứng dụng Desktop, chọn đơn vị giáo dục CSCA và mở phần tài chính. Cập nhật API và Desktop cùng phiên bản. Các số trên cửa sổ đối chiếu phản ánh dữ liệu tại lúc mở. Sau khi ghi nhận giao dịch, tải lại báo cáo rồi mở lại cửa sổ.

## Học phí và hiệu quả lớp

1. Ở **Công nợ học viên**, chọn một dòng rồi mở **Học phí và lớp**. Có thể mở trực tiếp để xem toàn bộ.
2. Tìm theo tên, mã học viên hoặc lớp. Bốn ô số tiền tính trên phạm vi tìm kiếm và lớp đang chọn. Bấm một ô để lọc danh sách, bấm lại để bỏ lọc. Số lượng là số ghi danh. Một người học hai lớp có thể xuất hiện hai lần.
3. Chọn một dòng để xem tiền gốc, giảm giá, đã hoàn và số còn phải thu. **Thu và hoàn** liệt kê phiếu của lớp đang chọn. Số dư chuyển sang là phần đã ghi nhận trước đây nhưng chưa có phiếu chi tiết. Thu ròng đã trừ hoàn tiền. **Các lớp** chỉ gom hồ sơ đã liên kết. Nhấp đúp một lớp để chuyển sang ghi danh đó.
4. Dùng **Kiểm tra hồ sơ trùng** để rà tên, mã, email hoặc điện thoại giống nhau. Ứng dụng không tự gộp người học. Kiểm tra mã và lớp trước khi sao chép lời nhắc.
5. Ở **Liên hệ**, xem trước lời nhắc, sao chép nếu cần, ghi chú và lưu hẹn. Hẹn liên hệ độc lập với hạn đóng tiền. **Đã liên hệ** ghi thời điểm, xóa hẹn đến hạn và giữ hẹn tương lai. Các ghi chú dùng chung với màn hình Hôm nay, được mã hóa theo tài khoản Windows, công ty và người dùng MOLY trên máy hiện tại. Ứng dụng không tự gửi tin nhắn.
6. **Trong 7 ngày** gồm hôm nay và sáu ngày tiếp theo theo giờ Việt Nam. **Lớp cuối khóa còn nợ** gồm cả lớp đã kết thúc. Chọn lớp có dấu chấm để xem số buổi còn lại, thu ròng, chi phí giáo viên và mức hòa vốn. Lọc **Còn thu** để xem những khoản cần xử lý của lớp.

Học phí tính lũy kế theo lớp. Phần chi phí lấy từ báo cáo hòa vốn hiện có, mặc định tối đa 365 ngày. Doanh thu dự kiến tính theo học phí sau giảm giá. Báo cáo cộng chi phí của từng giáo viên và chỉ đếm một lần cho buổi có nhiều người dạy. Nếu thiếu đơn giá, dữ liệu đồng bộ hoặc chi phí chung chưa phân bổ, cần kiểm tra cảnh báo trước khi dùng kết quả.

## Lương giáo viên

Tại **Giáo viên · Ứng & Lương**, chọn giáo viên rồi mở **Đối chiếu tháng**. Tháng ban đầu lấy theo tháng bắt đầu của báo cáo. Dùng hai nút tháng để chuyển kỳ.

- Bảng trên tính theo ngày dạy tại Việt Nam. Một buổi đổi lịch giữ nguyên mã LMS chỉ xuất hiện ở kỳ của lịch mới nhất. Buổi hủy có giá trị bằng 0. Xem vai trò, điểm danh, tiền điều chỉnh và ghi chú khi chọn buổi.
- Bảng dưới liệt kê phiếu chi trong tháng và phiếu khác tháng có phân bổ cho các buổi đang xem. Bật **Chỉ phiếu của buổi đã chọn** để truy từng khoản. Chọn dòng có chứng từ rồi bấm **Xem chứng từ**. Có thể bổ sung chứng từ tại **Lịch sử chuyển lương**.
- Lương còn trả theo buổi bằng phát sinh trừ phần đã quyết toán. Không cộng trùng xác nhận đã trả từ LMS với khoản đã phân bổ. Phần thưởng và khấu trừ lũy kế của giáo viên được ghi riêng ở đầu cửa sổ.
- Mở **Chi tiết kỳ** để xem chi tiền, cấn ứng, phần phân bổ cho kỳ này và khoản đã trả khác kỳ. Nếu có chênh với LMS, kiểm tra liên kết phiếu và xác nhận nguồn trước khi chi tiếp.

## Mẫu kiểm tra

| Tình huống | Kết quả cần thấy |
| --- | --- |
| Học phí 500.000 đ, giảm 100.000 đ, thu 300.000 đ khi nhập CSV | Còn 100.000 đ trong đúng đơn vị giáo dục |
| Hai lớp có dư nợ 1.250.000 đ và 600.000 đ, người trùng tên nợ 900.000 đ | Hồ sơ thứ nhất còn 1.850.000 đ, người trùng tên vẫn tách riêng |
| Tháng 10 có buổi dạy thay 400.000 đ, buổi hủy và bản ghi trước khi đổi lịch | Phát sinh 400.000 đ |
| Tháng 11 chi 250.000 đ và cấn ứng 50.000 đ cho buổi tháng 10 | Tháng 10 đã quyết toán 300.000 đ, còn trả 100.000 đ. Phiếu mang nhãn khác tháng |
