using InternalManagement.Desktop.Services;

namespace InternalManagement.Desktop.ViewModels;

public sealed record SyncIssue(ApiClient.DeadLetterItem Record, string Title, string Check, string Fix, string Prevent)
{
    public string Reference => Record.EntityType == "LmsAccessGrant" ? "Mã học viên" :
        Record.ErrorCode?.StartsWith("LMS_OUTBOX_", StringComparison.Ordinal) == true ? "Mã lệnh gửi" : "Mã nguồn";

    public static SyncIssue Describe(ApiClient.DeadLetterItem row)
    {
        var text = row.ErrorMessage ?? "";
        bool Has(string token) => text.Contains(token, StringComparison.OrdinalIgnoreCase);
        switch (row.ErrorCode)
        {
            case "LMS_EMAIL_REQUIRED":
                return new(row, "Thiếu email học viên",
                    "Hệ thống không tìm thấy email để cấp hoặc thu hồi quyền học. Đối chiếu mã học viên trong hồ sơ lớp CSCA và tài khoản trên Web.",
                    "Xác nhận email với học viên, cập nhật đúng hồ sơ rồi kiểm tra lại quyền truy cập trên Web CSCA Course.",
                    "Kiểm tra email trước khi xếp lớp hoặc thay đổi quyền học. Không dùng email tạm.");
            case "LMS_PARTY_IDENTITY_CONFLICT":
                return new(row, "Tài khoản đang liên kết với hồ sơ khác",
                    "So sánh mã học viên, email và hồ sơ đã liên kết với tài khoản Web.",
                    "Nhờ quản trị viên xác minh chủ tài khoản trước khi sửa liên kết. Giữ nguyên quyền học trong lúc đối chiếu.",
                    "Tìm hồ sơ hiện có trước khi tạo tài khoản mới.");
            case "LMS_COURSE_MAPPING_MISSING":
                return new(row, "Khóa học chưa liên kết với Web",
                    "Mở Đồng bộ Web CSCA và kiểm tra mã khóa nội bộ với mã khóa trên Web.",
                    "Liên kết đúng hai khóa, sau đó kiểm tra quyền học của lớp bị ảnh hưởng.",
                    "Kiểm tra liên kết khóa trước khi thêm học viên.");
            case "LMS_OUTBOX_FAILED":
            case "LMS_OUTBOX_MANUAL_REVIEW":
                var member = Has("class.membership.changed");
                var student = Has("student.provisioned");
                var operation = member ? "cập nhật thành viên lớp" : student ? "cấp tài khoản học viên" : "đồng bộ dữ liệu";
                var title = Has("từ chối") ? $"Web từ chối {operation}" : $"Chưa hoàn tất việc {operation}";
                var check = member ? "Đối chiếu mã lớp, khóa học và tài khoản học viên trên Web."
                    : student ? "Đối chiếu email, mã học viên và tài khoản đã có trên Web."
                    : "Đối chiếu mã lệnh và phản hồi của Web trong nhật ký gửi.";
                return new(row, title, check + " Xem phản hồi gốc bên dưới để xác định nguyên nhân.",
                    "Sau khi sửa nguyên nhân, vào Đồng bộ Web CSCA → Nhật ký gửi. Đối chiếu đúng lệnh trước khi chọn “Thử lại dòng đã chọn”, rồi kiểm tra kết quả trên Web.",
                    "Nếu nhiều lệnh cùng lỗi, kiểm tra liên kết và cấu hình chung trước khi gửi lại từng lệnh.");
            default:
                return new(row, "Chưa xác định được nguyên nhân",
                    "Xem nội dung gốc, mã nguồn và thời điểm phát sinh trong nhật ký.",
                    "Gửi mã lỗi và mã nguồn cho quản trị viên xác minh trước khi xử lý.",
                    "Đối chiếu các bản ghi có cùng mã lỗi để tìm nguyên nhân chung.");
        }
    }
}
