# Kế hoạch nâng cấp MOLY cho chủ doanh nghiệp

**Mục tiêu đề xuất** là trong 5 phút đầu ngày, chủ MOLY biết tiền đang ở đâu, khoản nào cần kiểm tra, lớp nào cần can thiệp và việc nào phải giải quyết hôm nay. Cuối tháng, có thể truy từ tổng thu, chi và lương về chứng từ gốc.

Kế hoạch này ưu tiên một doanh nghiệp dùng nội bộ. Giả định chủ MOLY trực tiếp theo dõi giáo dục và tài chính, dùng Desktop để xử lý chi tiết và điện thoại để kiểm tra nhanh. Giữ mảng thời trang trong báo cáo chung và cho phép chọn phạm vi mặc định. Giữ phân quyền nhân viên, nhật ký và ranh giới dữ liệu hiện có. Tạm hoãn bán gói SaaS, tính phí thuê bao, mở rộng hạ tầng nhiều máy chủ và AI.

## Thứ tự triển khai

Ước lượng cho một người phát triển toàn thời gian, gồm viết kiểm thử và nghiệm thu trên môi trường thử riêng. Chốt lại sau hai ngày đầu khi biết mức chênh dữ liệu thực tế. Thời gian chờ nhà cung cấp, xử lý dữ liệu lịch sử lớn và tích hợp hóa đơn thật nằm ngoài ước lượng.

| Đợt | Công sức dự kiến | Kết quả chủ MOLY có thể dùng |
| --- | ---: | --- |
| 1. Đảm bảo số liệu và khôi phục | 7–10 ngày | Biết khoản nào lệch, nhập học viên nhất quán, lỗi đồng bộ có thể xử lý lại, bản sao có thể phục hồi |
| 2. Màn hình Hôm nay | 4–6 ngày | Từ tổng tiền và việc tồn mở được đúng giao dịch, học viên hoặc kỳ lương |
| 3. Học phí, lớp và lương | 6–9 ngày | Chốt nợ theo lớp, kiểm tra lãi lỗ, đối chiếu số buổi với khoản đã trả |
| 4. Điện thoại và dự báo | 4–6 ngày | Kiểm tra nhanh từ PWA và nhìn trước nhu cầu tiền 30 ngày |

**Tổng dự kiến 21–31 ngày công.** Có thể đưa từng phần đã nghiệm thu vào sử dụng. Nếu chỉ dành khoảng hai tuần, hoàn tất đợt 1 trước, sau đó làm danh sách khoản tiền cần kiểm tra của đợt 2.

## Đợt 1 · Đảm bảo số liệu và khôi phục

### Hai ngày đầu

1. Tạo bộ dữ liệu thử đã ẩn thông tin cá nhân cho một kỳ đã chốt và một kỳ đang mở. Gồm một lớp có giảm giá, đóng nhiều lần, hoàn tiền, một giáo viên dạy nhiều lớp, một giao dịch ngân hàng trùng và một giao dịch chưa ghép. Ghi số đúng kỳ vọng từ chứng từ mẫu trước khi so với phần mềm.
2. Kiểm tra bản sao gần nhất và diễn tập phục hồi vào PostgreSQL riêng. Ghi thời điểm bản sao, thời gian khôi phục, số bản ghi và tổng tiền đối chiếu. Nếu chưa phục hồi được, ưu tiên khắc phục trước mọi chỉnh sửa dữ liệu cũ.
3. Lập báo cáo chỉ đọc theo công ty, kỳ và mã chứng từ cho các khoản thiếu bút toán, lệch tiền, trùng tham chiếu và học viên thiếu liên kết. Xuất danh sách ngoại lệ, chưa tự sửa lịch sử.

### Các việc cần làm và cách nghiệm thu

| Mức | Việc cần làm | Điều kiện hoàn tất |
| --- | --- | --- |
| P0 | [Backup hằng đêm](../.github/workflows/nightly-backup.yml) phải báo lỗi khi thiếu cấu hình bắt buộc, lệnh xuất dữ liệu thất bại hoặc không có tệp hợp lệ. Tách hướng dẫn phục hồi tệp SQL nén, mã hóa khỏi [quy trình dùng tệp .dump](BACKUP-RESTORE.md). | Thử một lần lỗi có cảnh báo và một lần thành công. Tải đúng bản sao do lịch tạo ra, giải mã, phục hồi trên máy thử, mở được ứng dụng và khớp tổng kiểm tra. |
| P0 | [Ghi nhận giao dịch](../src/InternalManagement.Infrastructure/Services/FinancePostingService.cs) đang cho sửa số tiền trong khi [dịch vụ kế toán](../src/InternalManagement.Infrastructure/Services/AccountingAndApService.cs) có thể trả lại bút toán cũ. Kiểm tra kết quả hạch toán, lưu đồng thời hoặc hoàn tác. Chặn sửa kỳ khóa và giữ dấu vết điều chỉnh. | Ghi 500.000 đ, gửi lại, rồi sửa thành 650.000 đ. Tổng giao dịch và bút toán sau điều chỉnh cùng bằng 650.000 đ, Nợ bằng Có. Thử lại với kỳ khóa và lỗi giữa chừng, dữ liệu gốc giữ nguyên. |
| P0 | [Nhập Excel](../src/InternalManagement.Infrastructure/Services/BulkImportService.cs) dùng chung quy tắc với [ghi danh thủ công](../src/InternalManagement.Infrastructure/Services/CscaService.Students.cs). Kiểm tra quyền theo loại tệp, giới hạn giảm giá và số đã đóng. Đồng bộ hồ sơ, quyền LMS và phân bổ lợi nhuận theo cùng quy trình. | Xem trước không ghi dữ liệu. Nhập lại cùng tệp không tạo thêm học viên, khoản thu hoặc yêu cầu LMS. Hai cách nhập cho kết quả tương đương. Dòng vượt học phí báo rõ lý do. |
| P0 | [Thử lại đồng bộ](../src/InternalManagement.Infrastructure/Integration/DeadLetterService.cs) hiện đánh dấu đã xử lý ngay. Chỉ đóng lỗi sau khi xử lý thành công. Nếu thiếu dữ liệu để chạy lại, giữ trạng thái chờ và chỉ rõ cách lấy lại từ nguồn. | Khi nguồn còn lỗi, bản ghi vẫn hiện. Khi nguồn hồi phục, thử lại hai lần chỉ tạo một kết quả nghiệp vụ. Cập nhật cả kiểm thử cũ đang chỉ kiểm tra trạng thái. |
| P0 nếu đang dùng hóa đơn | [Bộ kết nối Viettel](../src/InternalManagement.Infrastructure/Services/ViettelSInvoiceProvider.cs) đang tự sinh mã và báo thành công. Tách chế độ thử, chặn phát hành và hủy trên môi trường thật khi chưa có kết nối thật. | Không thể hiển thị hóa đơn thử như đã được nhà cung cấp xác nhận. Nếu MOLY chưa dùng tính năng này, ẩn thao tác phát hành và hoãn tích hợp. |

**Chốt đợt** khi các ca trên đạt và mọi chênh lệch từ bộ dữ liệu mẫu đã được giải thích. Dữ liệu cũ cần sửa phải có danh sách trước/sau, bản sao khôi phục được và xác nhận riêng trước khi ghi. Không tự gửi lại thông báo hoặc tạo lại khoản thanh toán khi sửa lịch sử.

## Đợt 2 · Màn hình Hôm nay

Mở rộng [Dashboard hiện tại](../InternalManagement.Desktop/Views/DashboardView.xaml) và [dịch vụ tổng hợp](../src/InternalManagement.Infrastructure/Services/DashboardSummaryService.cs). Giữ biểu đồ tháng, bộ lọc toàn công ty, giáo dục và thời trang. Đưa ba nhóm thông tin dưới đây lên đầu.

| Câu hỏi | Hiển thị | Khi bấm vào |
| --- | --- | --- |
| Hôm nay còn bao nhiêu tiền? | Số dư theo quỹ và tài khoản, thực thu, thực chi, chênh lệch ròng, thời điểm cập nhật | Mở sổ quỹ theo đúng tài khoản và ngày, tách giao dịch chưa đối soát |
| Cần thu và chi gì? | Nợ quá hạn, khoản đến hạn trong 7 ngày, lương đã duyệt chưa trả, khoản chưa có hạn | Mở danh sách người, lớp hoặc chứng từ cấu thành tổng |
| Việc nào cần xử lý trước? | Khoản lệch tiền, sao kê chưa ghép, lỗi đồng bộ, lớp thiếu điểm danh, kỳ lương chờ duyệt | Mở đúng bản ghi, cho ghi chú hoặc hẹn xử lý. Chỉ tự đóng khi dữ liệu nguồn đã thay đổi phù hợp |

### Quy ước để đọc đúng số

- Tính ngày theo giờ Việt Nam, dùng cùng phạm vi và thời điểm chốt trên Desktop và PWA. Khi nguồn chưa tải được, hiện thời điểm cập nhật gần nhất và trạng thái thiếu dữ liệu. Không hiển thị 0 thay cho dữ liệu chưa có.
- Chỉ tính một lần khi sao kê đã ghép với phiếu thu hoặc chi. Chuyển tiền giữa hai quỹ nội bộ làm thay đổi số dư từng quỹ, không làm tăng tổng thu chi toàn công ty. Tách hoàn tiền khỏi giảm giá.
- Dòng tiền ròng bằng thực thu trừ thực chi. Lợi nhuận theo kỳ dùng doanh thu và chi phí đã ghi nhận. Gắn nhãn tạm tính nếu thiếu lương, giá vốn hoặc chi phí phân bổ.
- Dùng [thông báo hiện có](../src/InternalManagement.Infrastructure/Services/NotificationService.cs) cho nợ học phí, tồn kho thấp và lương chờ duyệt. Tách số tiền, số lượng toàn bộ khỏi danh sách ví dụ bị giới hạn. Đánh dấu đã đọc vẫn giữ khoản nợ trong danh sách đến khi tất toán.

**Nghiệm thu** bằng một phiên dùng thử 5 phút. Từ trang đầu tìm số dư, một khoản chưa ghép, một học viên quá hạn và kỳ lương chờ duyệt. Mỗi tổng mở được danh sách trong tối đa hai thao tác. Đổi phạm vi rồi kiểm tra tổng chi tiết, quyền xem và giao dịch sát nửa đêm.

## Đợt 3 · Học phí, lớp và lương

[Hướng dẫn đối chiếu trên Desktop và dữ liệu mẫu](INTERNAL-PHASE-3.md)

| Luồng | Thay đổi ưu tiên | Kiểm tra thực tế |
| --- | --- | --- |
| Học viên | Gom các lớp theo hồ sơ đã xác nhận. Hiện học phí gốc, giảm giá, lịch sử thu và hoàn, dư nợ, hạn và lần liên hệ gần nhất. Đưa hồ sơ nghi trùng vào danh sách kiểm tra. | Một người học hai lớp, đóng ba lần, hoàn một phần. Tổng còn phải thu khớp từng lớp. Hai người cùng tên vẫn tách riêng. |
| Nhắc nợ | Tách sắp đến hạn, quá hạn và thiếu hạn. Cho chủ MOLY ghi ngày hẹn, xem trước nội dung và đánh dấu đã liên hệ. Mặc định chỉ nhắc nội bộ. | Sau khi thanh toán đủ, khoản đó biến mất khỏi danh sách cần thu. Mở lại ứng dụng không sinh nhắc trùng hay tự gửi cho học viên. |
| Hiệu quả lớp | Dùng lại [tính hòa vốn](../src/InternalManagement.Infrastructure/Services/CscaService.BreakEven.cs). So sánh sĩ số, số buổi còn lại, tiền đã thu, chi phí giáo viên, lãi lỗ dự kiến và thực tế. | Đổi sĩ số hoặc chi phí một buổi và kiểm tra lại kết quả. Lớp thiếu chi phí có cảnh báo, lớp sắp kết thúc còn nợ mở được danh sách cần thu. |
| Lương giáo viên | Cho truy từ kỳ lương về lớp, buổi dạy, đơn giá, điều chỉnh, xác nhận chi và bằng chứng thanh toán. Đánh dấu buổi hủy, dạy thay và chưa chốt điểm danh. | Đổi lịch một buổi, hủy một buổi, dạy thay một buổi. Không tính trùng. Giao dịch ngân hàng gửi lại không tạo lần trả thứ hai. |

**Chốt đợt** bằng cách đối chiếu trọn một kỳ trên dữ liệu mẫu. Chênh lệch giữa lương phát sinh và lương đã chi phải giải thích được bằng các khoản còn phải trả hoặc khác kỳ.

## Đợt 4 · Điện thoại và dự báo 30 ngày

[Hướng dẫn xem dự báo và đối chiếu phiếu trên điện thoại](INTERNAL-PHASE-4.md)

1. Dùng lại các trang `HomePage`, `FinancePage`, `StudentDetailPage`, `ClassDetailPage` và `PayrollPage` trong dự án riêng `Moly-internal-pwa`. Đối chiếu [kế hoạch PWA](PWA-UPGRADE-PLAN.md) với phiên bản đang chạy. Dùng chung API và quy tắc tính của Desktop.
2. Ưu tiên xem nhanh, lọc và mở chi tiết. Khi mạng yếu, hiển thị rõ trạng thái cập nhật. Với thao tác ghi tiền, kiểm tra kết quả lần trước trước khi cho gửi lại. Không lưu dữ liệu tài chính nhạy cảm vào bộ nhớ ngoại tuyến.
3. Hiển thị số dư đầu kỳ, khoản phải chi đã xác nhận và khoản dự kiến thu theo ngày. Kịch bản thận trọng chỉ trừ khoản chắc chắn phải chi. Kịch bản dự kiến cộng thêm khoản có lịch thu. Khoản thiếu ngày nằm riêng, giao dịch đã thanh toán rời dự báo.
4. Cảnh báo ngày đầu tiên số dư dự kiến xuống dưới ngưỡng do chủ MOLY chọn. Tận dụng [chế độ tiết kiệm tài nguyên](INTERNAL-POWER-SAVING.md), cập nhật khi mở ứng dụng và cho làm mới thủ công.

**Nghiệm thu** trên điện thoại và Desktop cùng tài khoản, phạm vi, ngày và thời điểm chốt. Các tổng phải khớp. Với số dư 20 triệu, lương đến hạn 25 triệu và học phí dự kiến thu trước đó 8 triệu, sau ngày trả lương hai kịch bản lần lượt là âm 5 triệu và dương 3 triệu.

## Đợt 5 · Chi phí nhân sự và đóng kỳ

Triển khai trên Desktop và API theo giai đoạn 5 của [kế hoạch hệ thống](SYSTEM_UPGRADE_PLAN.md).
Xem [cách đối soát, khóa tháng và ghi điều chỉnh](INTERNAL-PHASE-5.md).

## Đợt 6 · Vận hành nội bộ và đối soát đồng bộ

Xem [hướng dẫn đối soát và xử lý sự cố](INTERNAL-PHASE-6.md). Phạm vi hiện tại gồm website giáo dục, CSCA và Mock Interview. Hoãn các nguồn sàn, đối chiếu đơn thời trang và tỷ lệ giá vốn thực tế.

## Kiểm thử, phát hành và đánh giá

- Mỗi đợt chạy các bộ kiểm thử liên quan theo [README](../README.md) và [quy tắc kiến trúc](ARCHITECTURE.md). Bổ sung ca hồi quy vào `FinancePostingServiceTests`, `DeadLetterServiceTests`, `Day8To10EnterpriseTests`, `DashboardSummaryServiceTests` và kiểm thử giao diện tương ứng. Dùng PostgreSQL thật trên môi trường thử cho giao dịch đồng thời, migration và phục hồi.
- Thử bằng hai vai trò chủ doanh nghiệp và nhân viên giới hạn quyền. Kiểm tra cả danh sách, số tổng và liên kết mở chi tiết. Tắt gửi tin ra ngoài và giao dịch ngân hàng thật khi thử.
- Phát hành từng đợt theo [hướng dẫn vận hành](PRODUCTION-RELEASE-RUNBOOK.md). Nếu lệch tiền hoặc xuất hiện giao dịch trùng, dừng luồng ghi liên quan, giữ bằng chứng và quay về phiên bản tương thích. Chỉ phục hồi dữ liệu sau khi đánh giá giao dịch phát sinh từ thời điểm sao lưu.
- Sau 7 ngày sử dụng, so với tuần trước về thời gian kiểm tra buổi sáng, số giao dịch chưa ghép quá 24 giờ, số khoản nợ thiếu hạn và số lần phải sửa bảng lương. Sau một kỳ lương, chọn việc tiếp theo dựa trên thao tác còn tốn thời gian nhất.

**Để sau khi có nhu cầu thực tế** gồm tự gửi Zalo/email cho học viên, dự báo 90 ngày, CRM nâng cao, tự động đặt hàng thời trang và trợ lý AI. Các tính năng cũ vẫn giữ nguyên cho đến khi xác định rõ phần nào có thể ẩn hoặc bỏ.
