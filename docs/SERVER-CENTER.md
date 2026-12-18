# Trung tâm máy chủ

Trong ứng dụng Desktop, chọn **Toàn công ty → Trung tâm máy chủ** bằng tài khoản SuperAdmin hoặc SystemAdmin. Dữ liệu thuộc tài khoản Railway CLI của người dùng Windows. Chỉ dùng trên máy quản trị có quyền xem các dự án tương ứng. Phân quyền trong app chỉ giới hạn giao diện, không thu hồi quyền CLI của người dùng máy tính.

Ứng dụng tìm railway.exe trong thư mục cài npm toàn cục mặc định của người dùng, .railway/bin, Scoop hoặc Program Files/Railway. Bản đã thử là CLI 5.81.1. Khi cần đăng nhập lại, dùng `railway login` trên máy đó và kiểm tra bằng `railway whoami`. Không cần liên kết thư mục với một project.

## Cách đọc

- Khi mở tab hoặc bấm **Làm mới**, ứng dụng chạy các lệnh đọc list, status, metrics và usage projects. Khi rời tab, ứng dụng hủy truy vấn và bỏ dữ liệu khỏi giao diện. Không tự động kiểm tra URL dịch vụ.
- Mỗi dòng là một dịch vụ trong một môi trường. Hai dòng cùng tên ở staging và production có chỉ số riêng. Trạng thái triển khai thành công không chứng minh mọi chức năng đang hoạt động.
- **Chỉ cảnh báo** lọc bảng dịch vụ theo lỗi triển khai, phản hồi 5xx trong giờ qua hoặc mức sử dụng CPU, RAM, ổ đĩa từ 85% giới hạn. Các thẻ tổng hợp vẫn tính toàn bộ phạm vi dự án đã chọn.
- Chọn một dịch vụ để xem lịch sử 1 giờ, 6 giờ, 24 giờ hoặc 7 ngày. Khoảng này chỉ áp dụng cho biểu đồ. Mạng vào và ra là lưu lượng công khai do CLI báo cáo. Dấu gạch ngang là thiếu số liệu. Dấu sao đánh dấu tổng chưa đủ dữ liệu.
- Chi phí USD gộp các môi trường của dự án theo chu kỳ Railway. Chọn một dòng chi phí để xem từng dịch vụ. Dự báo lấy chi phí kỳ này chia thời gian đã trôi qua rồi nhân độ dài kỳ, chỉ hiện sau 24 giờ. Đây là mức sử dụng tài nguyên trước phí gói và tín dụng.

Không lưu token vào mã nguồn, cấu hình Desktop hoặc nhật ký. Tab không thực hiện deploy, restart hay thay đổi Serverless.

## Vận hành

Chọn dịch vụ rồi mở **Nhật ký** để đọc tối đa 250 dòng ứng dụng, build hoặc HTTP trong 1 giờ, 24 giờ hoặc 7 ngày. Khả năng xem log cũ phụ thuộc thời gian lưu của Railway. Bộ lọc áp dụng trên các dòng đã tải. Có thể bật tự làm mới 30 giây khi đang xem. Dữ liệu được che theo mẫu, vẫn cần rà soát trước khi chia sẻ.

**Lịch sử deploy** hiển thị tối đa 40 lần triển khai. Chọn một dòng rồi chọn log ứng dụng hoặc build để ghim vào lần triển khai đó. HTTP luôn theo dịch vụ. **Cảnh báo** tổng hợp tất cả dự án ở lần tải gần nhất, gồm lỗi triển khai, 5xx, P95 từ 1 giây, tài nguyên từ 85% và tình trạng bản sao trên máy. Không có tiến trình gửi cảnh báo bên ngoài.

## Điều khiển dịch vụ

Tab **Điều khiển** chỉ hiện với SuperAdmin. Máy phải có phiên Railway CLI được cấp quyền phù hợp. Mặc định nút xác nhận chạy mô phỏng, ghi nhật ký tại `%LOCALAPPDATA%\MolyServerCenter\operations.jsonl`. Đọc trạng thái vẫn cần kết nối Railway. Chỉ khi có kế hoạch vận hành đã duyệt mới đặt biến môi trường **của tiến trình Desktop** `MOLY_RAILWAY_CONTROL=1` trước khi mở ứng dụng. Không đặt biến này trên Railway. Đóng phiên đã bật quyền và mở ứng dụng trong môi trường mặc định để quay về mô phỏng.

1. Chọn đúng dịch vụ và môi trường, mở **Điều khiển → Đọc trạng thái**. Đối chiếu ID, bản deploy mới nhất và commit. Với API hỗ trợ bảo trì, CLI còn đọc biến dịch vụ để kiểm tra cờ. Ứng dụng không ghi giá trị các biến này vào nhật ký.
2. Chọn thao tác, đọc tác động và kiểm tra câu lệnh. Gõ chuỗi xác nhận trong ba phút. Khi bật điều khiển thật, ứng dụng hỏi lại rồi kiểm tra ID và trạng thái bản deploy ngay trước khi gửi. Nếu kết quả chưa rõ, xem lịch sử deploy trước khi thử lại. Lệnh CLI nhắm theo dịch vụ, vẫn có thể có deploy từ bên ngoài ngay sau lần kiểm tra.
3. Sau thao tác thật, làm mới và đối chiếu log, HTTP, bản deploy và các chức năng chính. Nhật ký cục bộ có ID người dùng, dự án, môi trường, dịch vụ, bản deploy và trạng thái yêu cầu. Quyền Railway do tài khoản CLI của Windows quyết định.

| Thao tác | Tác động khi bật điều khiển thật |
| --- | --- |
| Restart | Khởi động lại bản hiện tại, có thể ngắt phiên và kết nối DB. |
| Redeploy | Triển khai lại bản hiện tại, không tải mã nguồn trên máy lên. |
| Rollback mã nguồn | Dùng `redeploy --commit` với SHA đầy đủ của bản cũ cùng kho. Chỉ liệt kê các bản SUCCESS hoặc REMOVED có commit khác trong 40 bản gần nhất. REMOVED không bảo đảm bản cũ đã từng hoạt động tốt. Kiểm tra lịch sử và khả năng tương thích DB. Cấu hình, volume và migration không được hoàn tác. |
| Bảo trì | Đặt `MOLY_MAINTENANCE_MODE` thành 1 hoặc 0 qua CLI, có thể kích hoạt deploy. Phải triển khai mã hỗ trợ trước. |

### Bảo trì API

Áp dụng cho internal-management-api của Moly Internal và backend CSCA-MOLI.STUDIO. Không tự dừng cron, website, PWA, dịch vụ khác hoặc các nguồn ghi độc lập. Trước khi bật, chờ hết phiên thi, đối soát giao dịch và chuẩn bị phát lại webhook. Lưu lại lệnh thoát bảo trì hiển thị trên màn hình trước khi xác nhận vì đăng nhập Internal cũng sẽ nhận 503.

Khi bật, đợi phiên bản cũ dừng hẳn. GET /health trả 200 kèm trạng thái maintenance và header X-Maintenance-Mode bằng 1. API nghiệp vụ trả 503 và Retry-After 300. Với Internal, /health/live cũng trả 200, /health/ready trả 503. Kiểm tra đường dẫn health check của Railway trước khi đổi cờ. Nếu ứng dụng quản trị mất phiên, dùng CLI trong terminal có quyền với các ID đã kiểm tra:

```text
railway variable set -p <project-id> -e <environment-id> -s <service-id> MOLY_MAINTENANCE_MODE=0
```

Sau khi tắt, xác nhận bản deploy mới chạy bình thường, health và worker đã phục hồi. Giá trị cờ chỉ biểu thị cấu hình mong muốn.

## Sao lưu thủ công Moly Internal

1. Đăng nhập SuperAdmin. Chờ tải xong dự án Internal, chọn **Sao lưu Internal về máy** trong phần Vận hành máy chủ.
2. Kiểm tra hộp xác nhận hiển thị **moly_managerment / production / Postgres**. Chọn Có để sao lưu hoặc Không để hủy. Muốn sao lưu staging hoặc dự án khác, dùng danh sách **Database & Backup** và chọn **Sao lưu ngay**.
3. Đợi thông báo thành công. Chọn **Mở thư mục** để xem file .dump và .dump.sha256. Kho nằm ở %LOCALAPPDATA%\MolyBackups\ServerCenter, chia theo ID dự án, môi trường và dịch vụ. Chọn **Lưu bản sao…** để xuất thêm cả hai file, dùng tên mới. Đây là bản sao PostgreSQL một database, không gồm file ngoài DB, role toàn cluster hoặc biến môi trường.
4. Chọn **Kiểm tra toàn vẹn** để so SHA-256 và đọc lại archive. Chọn **Khôi phục thử trên máy** để nạp cấu trúc và dữ liệu vào PostgreSQL tạm dùng mật khẩu ngẫu nhiên trên localhost. Kiểm tra số bảng sau khi nạp. Không phục hồi owner hoặc quyền và không so sánh từng dòng với nguồn. Chỉ thử với file tin cậy vì restore có thể thực thi SQL. Nếu ứng dụng bị đóng đột ngột, kiểm tra thư mục test- trong kho và trạng thái tiến trình PostgreSQL cục bộ.

File không được mã hóa riêng. Giới hạn quyền truy cập thư mục và bảo vệ ổ đĩa chứa bản sao. Bản sao của máy khác, bản dump cũ ngoài kho và snapshot Railway không nằm trong danh sách này.

**Lịch sao lưu** mặc định tắt, bật riêng từng DB trên máy. Khi bật có thể chạy ngay. Trong phiên SuperAdmin Desktop, ứng dụng kiểm tra mỗi 15 phút và tạo bản mới nếu bản gần nhất đã quá 24 giờ. Khi máy tắt, ứng dụng đóng hoặc đã đăng xuất, lịch không chạy. Không tự xóa file cũ. Theo dõi dung lượng ổ đĩa.

Ứng dụng nhận diện dịch vụ có tên chứa Postgres. Thống kê và sao lưu dùng kết nối DATABASE_PUBLIC_URL qua TCP proxy Railway với SSL, có thể phát sinh phí egress. Cần CLI có quyền đọc biến của dịch vụ và bộ công cụ PostgreSQL tương thích gồm pg_dump, pg_restore, psql, initdb, pg_ctl. Ưu tiên PostgreSQL 18 trong Program Files hoặc công cụ trong thư mục tools\pgsql\bin của kho. Chức năng này không tạo snapshot Railway.

## Dịch vụ & AI

SuperAdmin mở **Trung tâm máy chủ → Dịch vụ & AI → Cấu hình kết nối trên máy này**. Có thể kết nối từng dịch vụ độc lập. Nhấn **Lưu cấu hình** rồi **Tải R2, Bunny và Vercel**. Chọn từng dòng để xem chi tiết. Nút **Tải chi phí AI** chạy riêng. Các nguồn này chỉ được đọc khi nhấn nút. Rời tab sẽ hủy lượt tải và xóa dữ liệu đang hiển thị.

| Nguồn | Cần chuẩn bị | Phạm vi và cách tính |
| --- | --- | --- |
| Cloudflare R2 | Account ID và API token có quyền đọc Analytics cấp tài khoản. Khóa S3 không dùng được ở đây. | [GraphQL Analytics](https://developers.cloudflare.com/r2/platform/metrics-analytics/) lấy đỉnh dung lượng từng bucket trong 24 giờ gần nhất và số thao tác từ đầu tháng. Áp [giá Standard](https://developers.cloudflare.com/r2/pricing/) cùng hạn mức miễn phí một lần cho cả tài khoản. Nếu có thao tác chưa phân loại, ứng dụng để trống tổng R2. |
| Bunny Stream | Khóa tài khoản đọc được danh sách thư viện qua [Core API](https://bunny.net/docs/api-reference/core/openapi.json). Khóa của riêng một thư viện không đủ. | Số video, dung lượng hiện tại và lưu lượng tháng theo Bunny. Có thể nhập hai đơn giá trung bình theo hợp đồng. Bỏ trống cả hai nếu chưa rõ. Chưa tính phụ phí và chênh lệch giữa các vùng. |
| Vercel | Team ID và token có quyền xem phí của team | Cộng trường BilledCost theo dịch vụ, giữ cả dòng âm từ [Billing Charges](https://vercel.com/docs/rest-api/billing/list-focus-billing-charges). Chỉ cộng USD. Dữ liệu có thể trễ so với thời điểm tải. |
| AI API | Railway CLI đã đăng nhập và psql trên máy | Đọc PostgreSQL của CSCA Moly qua proxy của Railway. Có thể đánh thức DB và phát sinh lưu lượng. Chỉ truy vấn tổng lượt, token và cost_usd từ ai_token_usage theo provider, model và feature. Không lấy nội dung hội thoại. Một số model đang ghi giá 0 hoặc dùng giá mặc định. Phải đối chiếu với hóa đơn thực tế của router và nhà cung cấp AI. |

Báo cáo tính từ đầu tháng UTC đến lúc tải. Phí lưu trữ R2 và Bunny được ước tính với giả định dung lượng đại diện giữ nguyên từ đầu tháng, nhân với phần tháng đã qua. Kỳ thanh toán và cách đo thực tế có thể khác. Tổng ước tính ghi số nguồn có số liệu trên ba nguồn R2, Bunny và AI. Vercel và Railway được trình bày riêng. Dấu — biểu thị chưa có số liệu.

Cấu hình nằm trong `%LOCALAPPDATA%\MolyServerCenter`, tách theo mã người dùng Internal và mã hóa bằng DPAPI của tài khoản Windows hiện tại. Chỉ dùng máy tin cậy, hạn chế quyền khóa và tránh dùng chung tài khoản Windows. Ô khóa trống giữ nguyên khóa cũ với cùng ID. Để thay khóa, nhập khóa mới và lưu. Để gỡ, đánh dấu **Xóa** trên dòng tương ứng rồi lưu. Gỡ cấu hình cục bộ không thu hồi khóa ở nhà cung cấp.
