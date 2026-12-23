# Màn hình Hôm nay của MOLY

Mở **Dashboard**, chọn **Toàn công ty**, **Giáo dục** hoặc **Thời trang**. Khối **Hôm nay** luôn dùng ngày hiện tại ở Việt Nam kể cả khi xem biểu đồ của năm cũ. Bấm **Làm mới** sau khi thu tiền, chốt điểm danh hoặc duyệt lương.

## Kiểm tra đầu ngày

1. Xem tổng quỹ. Bấm **Số dư các quỹ** rồi chọn một quỹ để xem các giao dịch gắn trực tiếp với quỹ hôm nay. Số dư lấy từ sổ quỹ nội bộ. Các khoản đã ghi nhận nhưng chưa gắn quỹ chỉ xuất hiện trong danh sách thu chi.
2. Mở **Dòng tiền ròng** để xem khoản thu mang dấu dương, khoản chi mang dấu âm. Tìm theo nội dung hoặc mã. Tổng ở bên phải thay đổi theo danh sách đang lọc. Dòng tiền không phải lợi nhuận.
3. Mở **Học phí quá hạn**, chọn người cần liên hệ, nhập ngày hẹn và ghi chú rồi bấm **Lưu ghi chú**. Hẹn đến hạn hiện trên thẻ. Những dòng có hẹn xếp trước theo ngày. Xóa nội dung và ngày rồi lưu để bỏ hẹn. Ghi chú được bảo vệ bằng Windows DPAPI theo người dùng và công ty, chỉ có trên máy này. Không tự gửi tin nhắn.
4. Kiểm tra lương đã duyệt chưa chi, khoản phải trả nhà cung cấp, sai lệch bút toán, sao kê, điểm danh và đồng bộ. Bấm thẻ để xem danh sách, chọn một dòng để xem nội dung và sao chép mã. **Mở phân hệ** chuyển đến màn hình nghiệp vụ tương ứng. Tìm theo mã nếu cần thao tác sửa.
5. Sau khi xử lý, làm mới để kiểm tra kết quả. Đọc thông báo hay lưu ghi chú không xóa công nợ. Thẻ chỉ loại dòng khi điều kiện nghiệp vụ đã thay đổi.

## Cách tính và giới hạn

- Thực thu và thực chi lấy từ giao dịch tài chính đã ghi đến thời điểm tải, không cộng thêm sao kê. Bỏ qua điều chỉnh số dư và giao dịch có loại tham chiếu `InternalTransfer` hoặc `CashTransfer`. Hai giao dịch nhập tay không có nhãn chuyển nội bộ vẫn được tính. Thẻ lệch bút toán chỉ so số tiền giao dịch hôm nay với tổng Nợ và Có của bút toán đã ghi. Dùng [báo cáo đối chiếu](BACKUP-RESTORE.md) để rà thiếu, trùng và lịch sử.
- Học phí ưu tiên công nợ đã mở, tính cả tiền hoàn. Hồ sơ cũ dùng học phí lớp trừ giảm giá và tiền thu ròng. Bỏ lớp thử, lớp hủy và ghi danh hủy. Khoảng 7 ngày gồm hôm nay và sáu ngày sau. Khoản nhà cung cấp bao gồm cả quá hạn.
- Kỳ lương chờ duyệt lấy trạng thái `Reviewing`. Khoản đã duyệt chưa trả dùng tổng thực lĩnh của kỳ `Approved`. Buổi thiếu điểm danh là buổi trực tiếp đã hết giờ, chưa hủy, còn học viên thiếu bản ghi.
- Chỉ toàn công ty mới có số dư quỹ và sao kê đã gán cho công ty. Lỗi đồng bộ chỉ hiện với công ty MOLI và tài khoản có quyền quản lý lỗi. Mỗi nhóm yêu cầu quyền nghiệp vụ tương ứng. Nếu dữ liệu không tải được, thẻ được gỡ, dòng trạng thái báo lỗi và hiển thị lần cập nhật thành công gần nhất trong phiên nếu có.
- Hẹn chỉ hiện trên các dòng còn thuộc danh sách hiện tại. Không có tiến trình chạy ngầm để nhắc khi ứng dụng đóng.

## Kết nối

API `GET /api/v1/dashboard/today?scope=company` chấp nhận `company`, `education` và `fashion`. Đáp ứng chứa giờ UTC, phạm vi và nhóm dữ liệu đã lọc quyền. Từng nhóm có `count`, `total` và `rows` để mở chi tiết từ cùng lần tải. Không cần migration mới. Cập nhật API trước Desktop. Máy chủ chưa hỗ trợ đường dẫn mới vẫn phục vụ báo cáo tổng quan cũ.

## Nghiệm thu thủ công

- Thử trên dữ liệu riêng, chọn từng phạm vi và so tổng với các dòng chi tiết. Đối chiếu thêm giao dịch lúc 23:59 và 00:00, khoản hoàn một phần, giao dịch chuyển quỹ có nhãn và khoản chưa ghép.
- Đặt hẹn cho một học viên, khởi động lại bằng cùng người dùng Windows và tài khoản MOLY. Đổi tài khoản để xác nhận không đọc được hẹn cũ. Thu đủ tiền rồi làm mới để kiểm tra khoản nợ rời danh sách.
- Kiểm tra tài khoản không có quyền tài chính và trường hợp mất kết nối. Xác nhận không hiện số 0 thay cho dữ liệu chưa tải.
