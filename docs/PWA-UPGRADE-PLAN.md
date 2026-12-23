# KẾ HOẠCH NÂNG CẤP MOLY INTERNAL PWA (MOBILE & WEB)

> **Mục tiêu cốt lõi:** Biến `Moly-internal-pwa` thành ứng dụng di động/web **nhanh – đủ dữ liệu – nhìn tiền cực rõ**, tập trung sâu vào **3 trụ cột vận hành hàng ngày**:
> 1. **Học sinh** (hồ sơ gom lớp, học phí, lịch sử thu/hoàn, công nợ quá hạn, trạng thái VIP Moly, chuyên cần)
> 2. **Lớp học** (phân môn rõ ràng Toán / Lý / Hóa / Tiếng Trung TN / Tiếng Trung XH, đợt tự động `Tháng MM/YYYY`, tạo lớp/khóa thông minh, sĩ số, lịch học, điểm danh, lãi/lỗ & hòa vốn lớp)
> 3. **Xem tiền & Tài chính** (biểu đồ dòng tiền 12 tháng tự chuyển năm, biểu đồ tròn cơ cấu thu/chi, số dư quỹ, thu/chi chi tiết, công nợ học viên, lương giáo viên + VietQR/SePay, sao kê biến động SePay realtime, báo cáo P&L rút gọn)
>
> **Nguyên tắc thiết kế (Giữ app nhẹ):** **KHÔNG** nhồi các nghiệp vụ nặng của Desktop (Kho thời trang, PO/Chuyển kho/Kiểm kê, Import Excel hàng loạt, Kế toán kép TT133, Xuất hóa đơn VAT, Quản trị phân quyền/Tenant) vào PWA.

---

## PHẦN 1. KẾT QUẢ KIỂM TOÁN HIỆN TRẠNG `Moly-internal-pwa`

Kiểm tra trực tiếp toàn bộ mã nguồn `Moly-internal-pwa` (`server/app.ts`, `src/types/api.ts`, `src/pages/*`, `src/components/*`, `src/styles/*`) và đối chiếu 1–1 với Backend `.NET API` + `InternalManagement.Desktop`:

### 1.1. Các lỗ hổng Dữ liệu & UI ở mục **Lớp học**

| Hạng mục | Hiện trạng trên PWA (`Moly-internal-pwa`) | Backend / Desktop đã có | Mức độ ảnh hưởng |
|---|---|---|---|
| **Phân loại theo Môn học (`molySubjectCode`)** | `src/types/api.ts` **thiếu trường `molySubjectCode`**. `ClassesPage.tsx` chỉ có 3 tab `LIVE / Record / Học thử`, không lọc được theo môn. | Backend đã lưu & trả `molySubjectCode`; Desktop (`CscaCatalogHelper.cs`) tách rõ 5 môn: **Toán · Vật lý · Hóa học · Tiếng Trung Tự nhiên · Tiếng Trung Xã hội**. | **Rất cao** |
| **Đợt tuyển sinh & Tạo lớp/khóa thông minh** | `QuickCreateClassSheet.tsx:261` bắt gõ tay `Đợt / Batch`, không có chọn môn, không tự sinh tên lớp/khóa, không tự điền học phí theo khóa học. `ClassDetailPage.tsx` sửa lớp cũng thiếu chọn môn & dropdown Đợt. | Desktop tự sinh danh sách `Tháng MM/YYYY` (-6 đến +18 tháng), tự gợi ý tên lớp (`Toán CSCA - Tháng 01/2027 - Lớp 01`), tự gợi ý tên & mô tả khóa học. | **Rất cao** |
| **Lãi/lỗ & Hòa vốn lớp học** | `ClassDetailPage.tsx` chỉ hiện `Đã thu / Dự kiến` và `Công nợ`. Bỏ qua `totalStaffExpense`, `projectedStaffExpense`, `netProfit`, `profitMarginPercent`, `paidStudents`. BFF **chưa proxy** `/api/v1/csca/classes/{id}/break-even`. | Backend có đủ trong `ClassFinancialSummaryDto` + `GET /api/v1/csca/classes/{id}/break-even` (`ClassBreakEvenAnalysisDto`). | **Cao** |
| **Báo cáo Điểm danh tổng hợp của lớp** | Chỉ chấm điểm danh từng buổi lẻ (`SessionAttendancePage.tsx`), không xem được tỷ lệ chuyên cần `%` toàn lớp và từng học sinh. BFF **chưa proxy** `/api/v1/csca/classes/{id}/attendance-report`. | Backend đã có `GET /api/v1/csca/classes/{id}/attendance-report` (`CscaClassAttendanceReportDto`). | **Trung bình – Cao** |
| **Rủi ro mất dữ liệu khi > 100 lớp** | `ClassesPage.tsx:32`, `HomePage.tsx:50`, `EnrollStudentPage.tsx:68` gọi cứng `pageSize: 100` và không phân trang. | API hỗ trợ phân trang `totalCount` / `totalPages`. | **Cao** |
| **Phân biệt Record & Thời gian lớp** | Card lớp ngoài danh sách gộp chung badge `Record` (không ghi rõ `Record kế thừa LIVE xxx` vs `Record độc lập`), không hiện ngày khai giảng – kết thúc (`startDate`/`endDate`), không lọc theo Đợt hoặc Trạng thái `Active/Completed`. | Backend đã trả đủ `recordingContentMode`, `sourceClassCode`, `startDate`, `endDate`, `status`. | **Trung bình** |
| **Phòng học trong Lịch tuần** | `ClassDetailPage.tsx` không có danh mục phòng học (`GET /api/v1/csca/classrooms` chưa proxy trên BFF). | Backend có `GET /api/v1/csca/classrooms`. | **Thấp – Trung bình** |

---

### 1.2. Các lỗ hổng Dữ liệu & UI ở mục **Học sinh**

| Hạng mục | Hiện trạng trên PWA (`Moly-internal-pwa`) | Backend / Desktop đã có | Mức độ ảnh hưởng |
|---|---|---|---|
| **Trùng lặp thẻ khi 1 học sinh học nhiều lớp** | `StudentsPage.tsx` hiển thị danh sách phẳng theo từng bản ghi ghi danh. Học sinh học 3 lớp hiện 3 thẻ tách biệt; `HomePage.tsx` đếm sai sĩ số (đếm lượt ghi danh thay vì tách rõ **X học sinh / Y lượt học**). Đáng chú ý: `tuition.ts` đã có sẵn `buildUniqueStudentProfiles()` nhưng không được dùng trên `StudentsPage`. | Desktop & `tuition.ts` đã có chuẩn gom theo `studentCode` → `email` → `phone`. | **Rất cao** |
| **Thiếu lọc nâng cao & Summary strip** | Chỉ lọc 6 trạng thái cơ bản. Không lọc theo **Lớp học**, **Môn học**, **Đợt (`Tháng MM/YYYY`)**, **Quá hạn trả nợ (`overdue`)**, **Có giảm giá**; không sắp xếp theo mức nợ/hạn nợ; không hiện tổng tiền (Phải thu / Đã thu / Còn nợ) của danh sách đang lọc. | Toàn bộ dữ liệu đã sẵn có ở client/API. | **Cao** |
| **Thiếu hoàn toàn trạng thái VIP Moly** | BFF `server/app.ts` **chưa proxy** `/api/v1/csca/moly-vip/*`. Mở hồ sơ học sinh trên điện thoại không biết học sinh đã có tài khoản VIP Moly chưa, còn hạn đến ngày nào, thiếu môn nào, và không thể duyệt cấp VIP nhanh sau khi thu tiền. | Backend có đầy đủ `CscaMolyVipController` (`/live-students`, `/grant`, `/revoke`, `/history`). | **Cao** |
| **Thiếu lịch sử thu/hoàn chi tiết & chuyên cần của học sinh** | `StudentDetailPage.tsx` chỉ hiện con số tổng (`Đã thu ròng`, `Tổng đã hoàn`), không hiện từng lần đóng tiền (ngày nào, bao nhiêu, ai thu) và không hiện tỷ lệ đi học/vắng. | Có thể lấy từ `/api/v1/finance/transactions?referenceType=...` + `/api/v1/csca/classes/{id}/attendance-report`. | **Cao** |
| **Thiếu thao tác nhanh trên mobile** | Chưa có nút **Copy mẫu nhắc học phí** (tên, lớp, số tiền còn nợ, hạn đóng) gửi qua Zalo/Messenger trong 1 chạm, chưa có chế độ xem **Tổng hợp 1 học sinh** (tổng nợ của tất cả các lớp học sinh đang theo học). | Nhu cầu thực tế dùng điện thoại hàng ngày. | **Trung bình** |

---

### 1.3. Các lỗ hổng Dữ liệu & UI ở mục **Xem tiền & Tài chính**

| Hạng mục | Hiện trạng trên PWA (`Moly-internal-pwa`) | Backend / Desktop đã có | Mức độ ảnh hưởng |
|---|---|---|---|
| **Trang chủ (`HomePage.tsx`) KHÔNG hiện tiền** | Mở PWA lên chỉ thấy số học viên, số lớp và công nợ. Không thấy **Quỹ tiền hiện tại**, **Thu / Chi tháng này**, **Lãi ròng**, **Công GV chưa trả**. | Desktop `DashboardView` hiển thị ngay Thực thu, Chi phí, Lợi nhuận, Quỹ tiền. | **Rất cao** |
| **KHÔNG có bất kỳ biểu đồ nào** | Toàn bộ PWA hiện 0 biểu đồ (chỉ toàn text & card). Thiếu **Biểu đồ cột dòng tiền 12 tháng (Thu / Chi + đường Ròng + chọn năm tự động chuyển năm mới)** và **Biểu đồ tròn (Donut)** cơ cấu doanh thu theo khóa/mảng & chi phí theo danh mục. | Desktop có đủ biểu đồ 12 tháng (`DashboardViewModel.cs`) + Donut chart. | **Rất cao** |
| **Chọn kỳ báo cáo bị bó cứng & dự báo ngắn** | `FinancePage.tsx` chỉ có `Tháng này / Quý này / Năm nay` — **không chọn được tháng bất kỳ (VD Tháng 11, Tháng 10) hay năm trước**. `workspaceQuery` gọi cứng `horizonMonths: 4`. | Backend hỗ trợ tham số `from`, `to`, `horizonMonths=12`. | **Rất cao** |
| **Sổ Thu/Chi thiếu tìm kiếm, phân trang & tổng kết** | `tab === 'ledger'` gọi cứng `pageSize: 50` (quá 50 phiếu trong quý/năm bị mất không xem được), không có tìm kiếm theo học sinh/diễn giải, không lọc theo Quỹ tiền/Danh mục, không có thanh tổng `Tổng Thu · Tổng Chi · Ròng` của kỳ đang lọc. | Backend `GET /api/v1/finance/transactions` hỗ trợ đầy đủ phân trang + filter. | **Cao** |
| **Thiếu danh sách Công nợ Học viên ngay trong Tài chính** | `FinancePage.tsx` chỉ hiện 1 ô tổng `Công nợ học viên`, bấm vào không mở được danh sách chi tiết công nợ để lọc quá hạn và bấm thu nhanh. | BFF đã có sẵn `/bff/finance/workspace/receivables` và `ReceivableActionSheet`. | **Cao** |
| **Thiếu Sao kê biến động SePay & VietQR trả lương GV** | BFF **chưa proxy** `/api/v1/bank-reconciliation` và `/api/v1/finance/workspace/sepay-outgoing-match`. Trên mobile không xem được biến động tiền vào/ra ngân hàng SePay, không bấm gạch nợ nhanh 1 chạm, và khi trả lương GV không hiện mã **VietQR** quét app ngân hàng. | Backend đã có `BankReconciliationController` + `SePayWebhookController` (lưu bền PostgreSQL). | **Cao** |
| **Thiếu Báo cáo Lãi/Lỗ (P&L) rút gọn** | BFF **chưa proxy** `/api/v1/finance/pnl-statement`. | Backend đã có sẵn `GET /api/v1/finance/pnl-statement?year=&month=`. | **Trung bình** |
| **Lỗi tiềm ẩn múi giờ UTC trên biểu đồ tháng** | `FinancePage.tsx:55` `formatMonthVi` dùng `new Date(iso).getMonth()` trực tiếp; nếu backend trả mốc đầu tháng UTC có thể lệch tháng hoặc trùng nhãn (từng gặp ở Desktop và đã fix `+7h` ở `DashboardViewModel.cs:196`). | Desktop đã chuẩn hóa bucket 12 tháng (T1..T12) không bao giờ trùng nhãn. | **Cao** |

---

### 1.4. Các lỗ hổng UI/UX nền tảng trên PWA

1. **Chưa có Dark Mode / Chuyển đổi Giao diện Sáng–Tối**: `tokens.css` chỉ có 1 bộ màu sáng `#f4fafe`, chưa đồng bộ cảm giác hiện đại như MOLY Desktop Dark Mode.
2. **Khóa khung hẹp `max-width: 430px` (`global.css:49`)**: Mở trên iPad, máy tính bảng hoặc trình duyệt laptop bị kẹp thành 1 cột nhỏ giữa màn hình — rất khó xem biểu đồ 12 tháng, bảng thu/chi và danh sách học viên. Cần responsive layout (Mobile `<= 640px` 1 cột + BottomNav; Tablet/Desktop `>= 768px` mở rộng `max-width: 960px–1120px`, grid 2–3 cột cho thẻ tiền & biểu đồ).
3. **Trang chủ bị loãng mục phụ**: Đang để lẫn `EdTech/Câu hỏi/Kho tài liệu`, `System Sync/Dead Letter`, `CRM`, `Self-Service` vào ngay trang chủ. Nên gom các mục phụ vào một khu **"Tiện ích khác"** cuối trang hoặc trong tab **Tài khoản**, nhường 100% không gian vàng phía trên cho **Tiền – Lớp học – Học sinh – Công nợ quá hạn**.
4. **Trải nghiệm tải & làm mới**: Thiếu **Skeleton loading cards** và nút **Làm mới dữ liệu (Refresh)** trên topbar để cập nhật ngay sau khi SePay báo tiền vào.

---

## PHẦN 2. KIẾN TRÚC & NGUYÊN TẮC NÂNG CẤP

1. **Giữ nguyên kiến trúc BFF an toàn (`server/app.ts`)**: Mọi endpoint mới từ `.NET API` đều đi qua Fastify BFF allowlist (`/bff/...`), giữ nguyên Cookie `HttpOnly` + WebAuthn FaceID/TouchID, tuyệt đối không lộ JWT ra trình duyệt.
2. **Biểu đồ siêu nhẹ không làm phình bundle**: Xây dựng bộ component SVG thuần chuẩn responsive (`CashFlow12MonthChart.tsx`, `DonutBreakdownChart.tsx`) kích thước `< 8 KB` thay vì kéo thư viện nặng hàng trăm KB, hỗ trợ **chạm vào từng tháng để xem popup Thu / Chi / Ròng chi tiết**.
3. **Đồng bộ quy tắc nghiệp vụ 100% với Desktop**: Port `CscaCatalogHelper.cs` sang `src/lib/cscaCatalog.ts` để danh mục 5 môn học, chuẩn hóa đợt `Tháng MM/YYYY`, sinh tên lớp/khóa tự động khớp tuyệt đối giữa Mobile PWA và Desktop.
4. **Không phá vỡ tính năng đang chạy tốt**: Giữ nguyên `Vitest` unit/component test hiện có (`EnrollStudentPage.test.tsx`, `FinancePage.test.tsx`, `StudentDetailPage.test.tsx`, `SessionAttendancePage.test.tsx`, `server/app.test.ts`) và bổ sung test cho mọi luồng mới.

---

## PHẦN 3. LỘ TRÌNH TRIỂN KHAI CHI TIẾT (4 GIAI ĐOẠN — 5 NGÀY)

### Giai đoạn 1 (Ngày 1): Nối BFF, Đồng bộ DTO & Nền tảng UI (Responsive + Dark Mode + Biểu đồ SVG)

**Mục tiêu:** Đảm bảo tầng dữ liệu PWA không còn thiếu trường nào so với Backend, đồng thời dựng sẵn nền UI gọn đẹp (Light/Dark + Responsive + Biểu đồ).

1. **Cập nhật BFF `Moly-internal-pwa/server/app.ts` (thêm 8 allowlist route cốt lõi):**
   - `GET /bff/csca/classes/:id/break-even` → `/api/v1/csca/classes/:id/break-even`
   - `GET /bff/csca/classes/:id/attendance-report` → `/api/v1/csca/classes/:id/attendance-report`
   - `GET /bff/csca/classrooms` → `/api/v1/csca/classrooms`
   - `GET /bff/csca/moly-vip/live-students` → `/api/v1/csca/moly-vip/live-students`
   - `POST /bff/csca/moly-vip/grant` → `/api/v1/csca/moly-vip/grant`
   - `GET /bff/bank-reconciliation` → `/api/v1/bank-reconciliation`
   - `POST /bff/bank-reconciliation/:id/apply-match` → `/api/v1/bank-reconciliation/:id/apply-match`
   - `GET /bff/finance/pnl-statement` → `/api/v1/finance/pnl-statement`
   - `GET /bff/finance/workspace/sepay-outgoing-match` → `/api/v1/finance/workspace/sepay-outgoing-match`
   - *(Đảm bảo `GET /bff/finance/transactions` hỗ trợ thêm query `search`, `cashAccountId`, `categoryId` nếu Backend hỗ trợ; nếu chưa, bổ sung filter nhẹ ở backend hoặc BFF).*
2. **Đồng bộ TypeScript DTOs (`src/types/api.ts`) & API client (`src/lib/apiClient.ts`):**
   - Bổ sung đầy đủ các trường còn thiếu vào `CscaClassDto`, `CscaClassDetailDto`, `CreateCscaClassRequest`, `ClassFinancialSummaryDto`:
     - `molySubjectCode`, `sourceClassCode`, `sourceClassName`, `totalStaffExpense`, `projectedStaffExpense`, `netProfit`, `profitMarginPercent`, `staffExpenseSource`.
   - Thêm DTO mới: `ClassBreakEvenAnalysisDto`, `CscaClassAttendanceReportDto`, `CscaClassroomDto`, `MolyVipLiveStudentDto`, `MolyVipLiveStudentsResponseDto`, `BankReconciliationSummaryDto`, `PnlStatementDto`.
   - Sửa lỗi giới hạn `100` lớp: viết helper `getAllClasses()` tự động tải đủ trang nếu `totalPages > 1`.
3. **Tạo `src/lib/cscaCatalog.ts`** (port 1–1 từ `InternalManagement.Desktop/Services/CscaCatalogHelper.cs`):
   - 5 môn chuẩn + màu badge (`MATH` Toán, `PHYSICS` Vật lý, `CHEMISTRY` Hóa học, `CHINESE_SCI` Tiếng Trung Tự nhiên, `CHINESE_SOC` Tiếng Trung Xã hội, `ALL` Tổng hợp).
   - `buildBatchOptions()` tự sinh danh sách `Tháng MM/YYYY` (không nhập tay), `normalizeBatchLabel()`, `generateClassName()`, `generateCourseTitle()`, `generateCourseDescription()`, `inferSubjectCode()`.
4. **Nâng cấp UI nền tảng (`tokens.css`, `global.css`, `ThemeContext.tsx`):**
   - Thêm **Dark Mode** (`[data-theme="dark"]` đồng bộ bảng màu Slate/Indigo/Emerald với MOLY Desktop) + nút bật/tắt nhanh ở Topbar hoặc Tài khoản (mặc định nhớ theo `localStorage` / hệ thống).
   - Mở rộng layout **Responsive**: Mobile `<= 640px` giữ trải nghiệm native gọn 1 cột; Tablet/Desktop `>= 768px` mở rộng `max-width: 1024px`, thẻ KPI tự giãn 4 cột, biểu đồ 2 cột song song.
   - Tạo 2 component biểu đồ SVG siêu nhẹ:
     - `src/components/charts/CashFlow12MonthChart.tsx`: Biểu đồ 12 tháng (`T1`–`T12`) 2 cột Thu (xanh ngọc) / Chi (cam/đỏ) + đường nét đứt Dòng tiền Ròng + nút `< 2026 >` chọn năm (tự động cập nhật sang năm mới khi sang ngày 01/01) + chạm vào cột tháng để hiện tooltip số chi tiết.
     - `src/components/charts/DonutBreakdownChart.tsx`: Biểu đồ tròn rỗng giữa hiển thị tổng số ở tâm + chú giải % và số tiền bên dưới/bên cạnh.

**Tiêu chí nghiệm thu Giai đoạn 1:** `npm run typecheck && npm run build && npm test` pass 100%, không lỗi BFF test.

---

### Giai đoạn 2 (Ngày 2): Nâng cấp Trụ cột **XEM TIỀN & TÀI CHÍNH** (`HomePage` + `FinancePage`)

**Mục tiêu:** Mở PWA là thấy ngay bức tranh tiền bạc toàn diện, trực quan như app ngân hàng + ERP quản trị.

1. **Làm mới Trang chủ (`HomePage.tsx`) thành Bảng điều khiển "Tiền – Lớp – Học viên":**
   - **Hero Money Card** (nếu user có quyền `FinanceReportsView`):
     - Hiển thị nổi bật **Quỹ tiền hiện tại**, **Thu tháng này**, **Chi tháng này**, **Ròng tháng này**, **Công nợ học viên**, **Công GV chưa trả** (mỗi ô bấm vào nhảy thẳng tới tab tương ứng).
   - **Biểu đồ Dòng tiền 12 tháng (`CashFlow12MonthChart`)** đặt ngay dưới Hero Card:
     - Chọn năm `< 2025 | 2026 | 2027 >`, tự chuyển năm mới.
     - Chuẩn hóa ngày giờ `+7h` (VN) theo đúng logic `DashboardViewModel.cs` để không bao giờ bị trùng tháng hay lệch năm.
     - Hiện rõ tổng kết cả năm: `Tổng Thu · Tổng Chi · Ròng năm YYYY`.
   - **Biểu đồ Tròn (`DonutBreakdownChart`)** chuyển đổi nhanh giữa: *Cơ cấu học viên theo môn/khóa* và *Cơ cấu doanh thu theo mảng*.
   - **Khu vực hành động ưu tiên**:
     - Thông báo vận hành chưa đọc (nếu có).
     - Danh sách **Top 5 Công nợ học viên quá hạn / sắp đến hạn** (kèm nút **Thu nhanh** ngay tại chỗ).
     - **Lớp đang mở mới nhất** (kèm badge Môn học + LIVE/Record + sĩ số).
   - **Thu gọn mục phụ**: Gộp *Nhân sự / Lương HR / CRM / Cá nhân / Đồng bộ LMS / Khác* vào 1 khối thu gọn **"Tiện ích mở rộng"** ở cuối trang thay vì dàn trải chiếm chỗ.
2. **Nâng cấp toàn diện `FinancePage.tsx` (tái cấu trúc thành 5 tab tinh gọn dễ xem tiền):**
   - **Tab 1 — Tổng quan & Biểu đồ (`report`)**:
     - Bộ chọn kỳ linh hoạt: `Tháng này`, `Tháng trước`, **Picker chọn bất kỳ Tháng/Năm (`T01/2026`..`T12/2026`)**, `Quý này`, `Cả năm`.
     - 4 KPI chính (Quỹ hiện tại · Tổng Thu kỳ · Tổng Chi kỳ · Lãi ròng kỳ) + thanh cảnh báo công nợ/quỹ.
     - **Biểu đồ 12 tháng Thu/Chi/Ròng** + **Báo cáo P&L rút gọn** (`/bff/finance/pnl-statement`: Doanh thu – Giá vốn – Chi phí vận hành = Lợi nhuận ròng & Biên lợi nhuận %).
     - **Biểu đồ tròn** Tổng hợp theo mảng (Công nghệ – Giáo dục vs Thời trang vs Toàn công ty).
     - Bảng dòng tiền dự báo **6–12 tháng** + Kế hoạch Thu/Chi (Settle / Hủy).
   - **Tab 2 — Sổ Thu / Chi (`ledger`)**:
     - Thanh cuộn ngang **Số dư từng Quỹ / Tài khoản ngân hàng** (bấm vào 1 quỹ để lọc luôn giao dịch của quỹ đó!).
     - Thanh tìm kiếm + lọc Loại (`Tất cả / Thu / Chi`) + lọc Danh mục.
     - **Summary Bar động**: `Tổng Thu: +X đ · Tổng Chi: -Y đ · Ròng: Z đ (N phiếu)`.
     - Nút **Xem thêm / Phân trang** (không còn bị cắt mất sau 50 phiếu!).
   - **Tab 3 — Công nợ Học viên (`receivables`)** *(MỚI trong FinancePage)*:
     - Hiển thị toàn bộ danh sách công nợ từ `/bff/finance/workspace/receivables` kèm Summary: `Tổng phải thu · Đã thu · Còn nợ · Quá hạn`.
     - Bộ lọc: `Tất cả còn nợ`, `Quá hạn`, `Sắp đến hạn (7 ngày)`, `Đã đóng đủ`, `Đã hủy`.
     - Bấm vào từng dòng mở ngay `ReceivableActionSheet` để **Thu thêm / Hẹn nợ / Hoàn tiền** trong 2 chạm.
   - **Tab 4 — Sao kê SePay (`bank`)** *(MỚI)*:
     - Gọi `/bff/bank-reconciliation`: Xem trực tiếp **biến động tiền vào (`in`) / tiền ra (`out`)** từ ngân hàng SePay realtime.
     - Hiện rõ trạng thái: `Đã đối soát`, `Gợi ý khớp (điểm tin cậy %)`, `Chưa khớp`.
     - Nút **1 chạm "Áp dụng khớp / Gạch nợ"** (`POST /bff/bank-reconciliation/:id/apply-match`) cho phép gạch nợ học sinh tự động ngay khi nhận tiền chuyển khoản trên điện thoại!
   - **Tab 5 — Lương Giáo viên CSCA (`teachers`)**:
     - Giữ toàn bộ tính năng đang có (Trả công, Chỉnh lương, Tạm ứng, Hoàn ứng, Upload bill Cloudinary, Retry LMS).
     - **Bổ sung mã VietQR chuyển khoản nhanh** trong `FinanceActionSheet` (`mode === 'payTeacher'`): tự sinh ảnh QR VietQR từ `teacher.bankName`, `teacher.bankAccountNumber`, `teacher.bankAccountHolder`, số tiền chi và mã tham chiếu `MOLYPAY...` + nút kiểm tra tự động khớp SePay (`/bff/finance/workspace/sepay-outgoing-match`)!
     - Hiển thị bảng tóm tắt số buổi dạy & giờ dạy chi tiết ngay trong card giáo viên (mở rộng/thu gọn).
   - *(Đưa tab `Audit` ít dùng thành nút phụ nhỏ ở góc hoặc link lịch sử trong Sổ Thu/Chi để thanh tab không bị chật).*

**Tiêu chí nghiệm thu Giai đoạn 2:**
- Mở `HomePage` thấy ngay Quỹ tiền + Thu/Chi tháng + Biểu đồ 12 tháng + Top nợ quá hạn.
- Chạm vào từng cột tháng T1..T12 hiển thị đúng Thu/Chi/Ròng không lệch tháng UTC.
- Xem được danh sách Công nợ học viên, Sao kê SePay và mã VietQR trả lương giáo viên.

---

### Giai đoạn 3 (Ngày 3): Nâng cấp Trụ cột **LỚP HỌC** (`ClassesPage` + `ClassDetailPage` + `QuickCreateClassSheet`)

**Mục tiêu:** Quản lý lớp học trên điện thoại thông minh, tự động và đầy đủ số liệu lãi/lỗ như Desktop.

1. **Nâng cấp `ClassesPage.tsx`:**
   - **Hàng Tab 1 (Loại lớp):** `Tất cả`, `LIVE`, `Record`, `Học thử` (kèm số đếm).
   - **Hàng Chip 2 (Môn học — giống Desktop):** `Tất cả môn`, `Toán`, `Vật lý`, `Hóa học`, `Tiếng Trung TN`, `Tiếng Trung XH`, `Tổng hợp` — mỗi môn có chấm màu riêng theo `cscaCatalog.ts`.
   - **Bộ lọc bổ sung gọn nhẹ:** Dropdown lọc theo **Đợt (`Tháng MM/YYYY`)** và **Trạng thái (`Đang mở / Đã xong / Tất cả`)**.
   - **Thanh tóm tắt nhanh theo bộ lọc:** `N lớp · X lượt HV · Đã thu A đ · Còn nợ B đ`.
   - **Thẻ Lớp giàu dữ liệu hơn:**
     - Badge phân biệt rõ: `LIVE`, `Record kế thừa (CSCA-xx)`, `Record độc lập`, `Học thử` + badge **Môn học** có màu.
     - Hiện rõ `Đợt Tháng MM/YYYY`, khoảng thời gian `dd/MM → dd/MM`, sĩ số, tiến độ thu học phí (thanh progress bar nhỏ `Đã thu / Dự kiến`) và **Lãi ròng dự kiến** (với người có quyền xem tài chính).
   - Tải toàn bộ trang lớp học (`getAllClasses()`) để không bao giờ bị hụt khi vượt quá 100 lớp.
2. **Nâng cấp `QuickCreateClassSheet.tsx` & Form Sửa lớp trong `ClassDetailPage.tsx`:**
   - **Chế độ tạo lớp thông minh (hạn chế tối đa nhập tay):**
     - Chọn **Môn học** (`Toán / Vật lý / Hóa / Tiếng Trung TN / Tiếng Trung XH / Tổng hợp`).
     - Chọn **Đợt tuyển sinh** từ dropdown tự động `Tháng MM/YYYY` (mặc định thông minh theo ngày hiện tại).
     - Chọn **Khóa học** → tự động điền **Học phí mặc định** theo giá khóa.
     - Tự động gợi ý **Tên lớp** (`Toán CSCA - Tháng 01/2027 - Lớp 01`) khi đổi Môn / Đợt / Loại lớp (vẫn cho sửa tay nếu muốn).
     - Gửi đầy đủ `molySubjectCode` lên API khi Tạo và Sửa lớp.
   - **Chế độ tạo khóa học thông minh:**
     - Chọn Loại khóa (`LIVE / RECORD / TRIAL / COMBO`) + Môn học + Đợt → tự động điền **Tên khóa học** & **Mô tả khóa học** chuẩn theo `cscaCatalog.ts`.
3. **Nâng cấp `ClassDetailPage.tsx`:**
   - **Card Tài chính & Hòa vốn lớp học (nâng cấp mạnh):**
     - Hiện đầy đủ 6 chỉ số: `Đã thu / Dự kiến`, `Công nợ lớp`, `Chi phí GV (thực tế / dự kiến)`, `Lợi nhuận ròng & Biên %`, `Sĩ số đã đóng đủ (paidStudents/totalStudents)`.
     - Nút mở rộng **"Phân tích hòa vốn"** gọi `/bff/csca/classes/:id/break-even`: hiện số học viên cần để hòa vốn (`breakEvenStudents`), đang vượt/thiếu bao nhiêu học viên, số buổi đã dạy / tổng buổi (`completedSessionsCount/totalSessionsCount`).
   - **Thêm Sub-tab thứ 4 (cho lớp LIVE): `Chuyên cần` (`attendance-report`):**
     - Gọi `/bff/csca/classes/:id/attendance-report`: hiện tỷ lệ đi học toàn lớp (`%`), bảng chuyên cần của từng học viên (Có mặt / Muộn / Vắng / Phép + `%`), giúp quản lý phát hiện ngay học sinh nghỉ nhiều.
   - **Tab `Học viên` trong lớp:** Thêm ô tìm nhanh & lọc nhanh `Tất cả / Còn nợ / Đã đóng đủ`, hiển thị badge giảm giá nếu có, bấm 1 chạm để thu tiền hoặc mở hồ sơ.
   - **Tab `Lịch tuần`:** Hiển thị tên phòng học (`classroomName`) và hỗ trợ chọn phòng học từ `/bff/csca/classrooms`.

**Tiêu chí nghiệm thu Giai đoạn 3:**
- Lọc được lớp theo đủ 5 môn + Đợt `Tháng MM/YYYY` + Loại lớp.
- Tạo lớp mới chỉ cần chọn Môn + Đợt + Khóa là tự sinh đủ Mã lớp, Tên lớp, Học phí; lưu xong đồng bộ đúng môn sang Desktop.
- Xem được Hòa vốn và Báo cáo chuyên cần ngay trong `ClassDetailPage`.

---

### Giai đoạn 4 (Ngày 4–5): Nâng cấp Trụ cột **HỌC SINH** (`StudentsPage` + `StudentDetailPage`) & Kiểm thử hoàn thiện

**Mục tiêu:** Quản lý danh bạ học sinh chính xác (không trùng đếm), đủ lịch sử tiền, trạng thái VIP Moly và thao tác chăm sóc/thu nợ cực nhanh trên mobile.

1. **Nâng cấp `StudentsPage.tsx`:**
   - **2 chế độ xem chuyển đổi 1 chạm:**
     - **Theo học sinh (mặc định — gom lớp):** Dùng `buildUniqueStudentProfiles()` đã có trong `tuition.ts`. Mỗi học sinh là 1 thẻ duy nhất, hiển thị rõ **tất cả các lớp đang học** dưới dạng chip (`CSCA-01 Toán`, `CSCA-02 Lý`), **tổng đã đóng**, và **tổng nợ tất cả các lớp**!
     - **Theo từng lượt ghi danh:** Xem chi tiết từng dòng học sinh–lớp như cũ để lọc theo trạng thái thanh toán của từng lớp.
   - **Bộ lọc đầy đủ & Sắp xếp:**
     - Chip trạng thái: `Tất cả`, `Quá hạn nợ`, `Còn nợ`, `Đã đóng đủ`, `Chưa đóng`, `Học thử`, `Đã hủy`.
     - Thanh lọc nâng cao (thu gọn/mở rộng): Lọc theo **Lớp học**, **Môn học**, **Đợt tuyển sinh**, **Sắp xếp** (`Hạn nợ gần nhất`, `Nợ nhiều nhất`, `Mới ghi danh`, `Tên A-Z`).
   - **Summary Strip động phía trên danh sách:**
     - Hiển thị rõ: `X học viên (Y lượt lớp) · Tổng đã thu A đ · Còn nợ B đ`.
2. **Nâng cấp `StudentDetailPage.tsx`:**
   - **Thanh thao tác nhanh 1 chạm trên mobile:**
     - `Gọi điện` (`tel:`), `Nhắn Zalo` (`https://zalo.me/...`), `Copy tin nhắc học phí` (tự sinh tin nhắn tiếng Việt lịch sự kèm tên học sinh, lớp, số tiền còn nợ, ngày hẹn).
   - **Card Trạng thái VIP Moly (MỚI):**
     - Đối chiếu học sinh theo email qua `/bff/csca/moly-vip/live-students?search=...`:
     - Hiển thị trạng thái VIP (`Đang VIP đến dd/MM/yyyy` / `Chờ kích hoạt` / `Thiếu môn` / `Chưa cấp`), danh sách môn đang có vs môn còn thiếu.
     - Nút **"Cấp VIP Moly nhanh"** (với user có quyền `CscaStudentsManage`) gọi `POST /bff/csca/moly-vip/grant` cho đúng học sinh đó ngay sau khi xác nhận đã đóng tiền!
   - **Card Lịch sử Thu / Hoàn chi tiết (MỚI):**
     - Lọc các giao dịch liên quan từ `/bff/finance/transactions` theo tên/mã học sinh hoặc sổ công nợ, hiển thị dòng thời gian từng lần nộp tiền / hoàn tiền (Ngày · Số tiền · Diễn giải · Quỹ nhận).
   - **Card Chuyên cần học viên (MỚI):**
     - Lấy dòng tổng hợp của học sinh từ `/bff/csca/classes/:id/attendance-report` để biết học sinh đi học bao nhiêu buổi / vắng bao nhiêu buổi / tỷ lệ `%`.
   - **Khối "Tổng hợp toàn bộ các lớp của học viên":**
     - Hiển thị tổng hợp tài chính cộng dồn của tất cả các lớp học sinh đang học (`Tổng học phí`, `Tổng giảm giá`, `Tổng đã đóng`, `Tổng nợ chung`) ngay trên đầu danh sách các lớp khác.
3. **Kiểm thử & Bàn giao (Ngày 5):**
   - Viết/cập nhật test `Vitest` cho:
     - `cscaCatalog.test.ts` (suy luận 5 môn, chuẩn hóa đợt, tự sinh tên lớp/khóa).
     - `CashFlow12MonthChart` bucket 12 tháng không lệch múi giờ UTC.
     - `server/app.test.ts` cho toàn bộ 9 BFF proxy route mới.
     - `StudentsPage`, `ClassesPage`, `FinancePage`, `HomePage` render không lỗi.
   - Kiểm tra thực tế giao diện trên cả **Mobile viewport (`390×844`)** và **Desktop/Tablet viewport (`1024×768`)**, cả **Light Mode** và **Dark Mode**.
   - Chạy `npm run typecheck && npm test && npm run build` đạt **0 lỗi**.

---

## PHẦN 4. DANH SÁCH FILE SẼ THÊM / SỬA TRONG `Moly-internal-pwa`

### Backend BFF (`Moly-internal-pwa/server/`)
- `server/app.ts` — Thêm 9 route proxy allowlist (Break-even, Attendance Report, Classrooms, Moly VIP, Bank Reconciliation, P&L Statement, SePay Outgoing Match).
- `server/app.test.ts` — Bổ sung unit test cho các route BFF mới.

### Shared Lib, Types & UI Components (`Moly-internal-pwa/src/`)
- `src/types/api.ts` — Bổ sung các trường & DTO thiếu (`molySubjectCode`, `ClassBreakEvenAnalysisDto`, `CscaClassAttendanceReportDto`, `MolyVip*`, `BankReconciliation*`, `PnlStatementDto`).
- `src/lib/apiClient.ts` — Bổ sung hàm gọi BFF mới + `getAllClasses()` tự tải đủ trang.
- `src/lib/cscaCatalog.ts` *(MỚI)* — Port 1–1 danh mục 5 môn, dropdown Đợt tự động, tự sinh tên lớp/khóa.
- `src/context/ThemeContext.tsx` *(MỚI)* — Quản lý Dark/Light mode.
- `src/styles/tokens.css` & `src/styles/global.css` — Thêm biến màu Dark Mode + Responsive layout cho Tablet/Web + style biểu đồ & progress bar.
- `src/components/charts/CashFlow12MonthChart.tsx` *(MỚI)* — Biểu đồ cột Thu/Chi + đường Ròng 12 tháng + chọn năm.
- `src/components/charts/DonutBreakdownChart.tsx` *(MỚI)* — Biểu đồ tròn cơ cấu doanh thu / sĩ số.
- `src/components/QuickCreateClassSheet.tsx` — Nâng cấp tạo lớp/khóa thông minh (chọn Môn + Đợt tự động + auto-fill tên & học phí).
- `src/components/FinanceActionSheet.tsx` — Bổ sung mã VietQR + check khớp SePay tự động khi trả công giáo viên.

### Các trang chính (`Moly-internal-pwa/src/pages/`)
- `src/pages/HomePage.tsx` — Bổ sung Hero Money Card, Biểu đồ 12 tháng, Biểu đồ tròn, Top nợ quá hạn có nút thu nhanh, gom mục phụ.
- `src/pages/FinancePage.tsx` — Nâng cấp chọn kỳ linh hoạt (tháng/năm bất kỳ), Biểu đồ 12 tháng + P&L, Sổ Thu/Chi có tìm kiếm & phân trang, Tab Công nợ học viên, Tab Sao kê SePay + gạch nợ 1 chạm.
- `src/pages/ClassesPage.tsx` — Lọc theo 5 Môn học + Đợt + Trạng thái + Loại lớp, hiện đầy đủ Record kế thừa/độc lập, tiến độ thu phí & lãi lớp.
- `src/pages/ClassDetailPage.tsx` — Bổ sung Lãi/lỗ lớp, Phân tích hòa vốn (`break-even`), Sub-tab Chuyên cần (`attendance-report`), chọn Phòng học, sửa Môn/Đợt.
- `src/pages/StudentsPage.tsx` — Gom nhóm 1 học viên nhiều lớp, lọc đa chiều (Lớp/Môn/Đợt/Quá hạn), Summary strip tổng tiền.
- `src/pages/StudentDetailPage.tsx` — Thêm Trạng thái & nút cấp VIP Moly, Lịch sử thu/hoàn chi tiết, Chuyên cần học viên, tổng hợp nợ đa lớp & nút Copy nhắc nợ/Zalo.
- `src/pages/AccountPage.tsx` — Thêm nút chuyển Light/Dark mode + gom lối tắt vào các công cụ phụ (Đồng bộ LMS, Vận hành nội bộ).

---

## PHẦN 5. PHẠM VI LOẠI TRỪ (GIỮ PWA GỌN NHẸ)

Những chức năng sau **được giữ nguyên chỉ trên MOLY Desktop**, KHÔNG đưa lên PWA:
- Quản trị Kho thời trang (PO, Nhập kho, Chuyển kho nội bộ, Kiểm kê cân bằng kho, Sản xuất gia công).
- Kế toán chuyên sâu (Sổ cái bút toán kép, Bảng cân đối phát sinh TT133, Khóa sổ kế toán tháng, Hóa đơn điện tử VAT).
- Import Excel 500 dòng hàng loạt (Dry-run / Commit).
- Quản trị hệ thống SaaS (Tenant, Phân quyền chi tiết RBAC, Feature Flags, Cấu hình 2FA server-admin).
