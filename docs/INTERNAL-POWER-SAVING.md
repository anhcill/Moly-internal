# Chế độ tiết kiệm tài nguyên cho Moly Internal

## Phạm vi

Desktop và PWA kiểm tra độ sẵn sàng theo nhu cầu. API có công tắc riêng cho bốn worker. Cấu hình mặc định giữ nguyên hoạt động định kỳ hiện có. Ứng dụng không gọi lệnh thay đổi Railway, dừng tiến trình hay tắt PostgreSQL.

## Thử trên máy hoặc staging riêng

- Với API, đặt `PowerSaving__Enabled=true` trong môi trường chạy thử. `PowerSaving__IdleSeconds` mặc định 120, giới hạn 60–600 giây. Không dùng chuỗi kết nối production cho thử nghiệm.
- API chỉ ngủ ở cấp worker. Để giải phóng tài nguyên container, Railway cần bật Serverless riêng sau khi kiểm tra staging. Không đặt lịch gọi health liên tục. Phản hồi mạng của health check vẫn có thể giữ container thức dù không chạy worker.
- Muốn quay lại lịch worker cũ, đặt `PowerSaving__Enabled=false` và khởi động lại API trong môi trường đó. Các cờ Enabled của từng tích hợp vẫn giữ nguyên.
- Không tắt job sao lưu đã được người quản trị bật hoặc việc đối soát thanh toán đang thực hiện.

## Cách hoạt động

- Lúc khởi động, worker chờ yêu cầu thành công dưới /api. Yêu cầu kiểm tra sức khỏe, OPTIONS và lỗi xác thực không đánh thức worker. Sau khoảng nhàn rỗi, các worker đợi tín hiệu trong RAM. Tác vụ đang chạy được phép kết thúc.
- LMS Outbox và phát lại điểm danh tiếp tục xử lý theo lô. Lô đầy và lần thử lại của outbox gia hạn cửa sổ xử lý. Bản ghi còn chờ trong DB được đọc lại khi phiên mới bắt đầu. Sự cố LMS kéo dài hoặc hàng đợi liên tục có thể làm giảm thời gian ngủ.
- Đồng bộ chi phí giáo viên giữ khoảng tra cứu và chu kỳ đã cấu hình. Cảnh báo sau 08:00 giờ Việt Nam có thể đến trễ đến khi có hoạt động trong ngày. Không quét lại từng ngày đã bỏ qua. Nếu cần chạy đúng giờ ngay cả khi không có người dùng, cần tác vụ định giờ độc lập trước khi bật chế độ này.
- Pool PostgreSQL của ứng dụng và health check không giữ kết nối tối thiểu, không gửi keepalive và dọn kết nối nhàn rỗi sau khoảng 30 giây. Không thay đổi số kết nối tối đa hay cấu hình server DB.
- Desktop và PWA kiểm tra readiness sau 4 phút không sử dụng. Các yêu cầu cùng lúc dùng chung lượt kiểm tra thành công. Khi gặp lỗi khởi động tạm thời chỉ GET kiểm tra kết nối được thử lại. Lỗi sau khi gửi giao dịch phải được đối soát trước khi thử lại. Desktop tạm bỏ qua các lần tự đồng bộ VIP và lương giáo viên khi cửa sổ không hoạt động hoặc người dùng không tương tác trong 4 phút.
- PWA gọi /bff/health/upstream để đánh thức cả BFF và API. Không lưu token vào cache trình duyệt. Lượt tải HTML ban đầu vẫn phụ thuộc vào router và nền tảng trước khi mã PWA có thể chạy.

## Kiểm chứng trước khi dùng thật

1. Dùng riêng DB, LMS và webhook thử nghiệm. Khi chỉ gọi health, kiểm tra không xuất hiện truy vấn nền từ bốn worker.
2. Đăng nhập, tạo sự kiện thử, xác nhận outbox và điểm danh được xử lý. Gửi một webhook khi app đã đóng và kiểm tra số lần xử lý, timeout và retry của nhà cung cấp.
3. Để cửa sổ không hoạt động qua ngưỡng nhàn rỗi. Kiểm tra pool DB, lưu lượng giữa các dịch vụ, đồng bộ lại sau khi mở app và các giao dịch chưa hoàn tất.
4. Kiểm tra cold start thật ở staging trước khi chọn cấu hình production. Nếu webhook không chịu được độ trễ khởi động, giữ API chạy liên tục hoặc dùng hàng đợi riêng.
