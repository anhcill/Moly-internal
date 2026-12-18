using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net;
using System.Text.Json;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient
{
    // ── CSCA & Interview API Calls (Ngày 10) ──

    public async Task<string?> GetNextCscaClassCodeAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync("api/v1/csca/classes/next-code", ct), ct);
            if (!response.IsSuccessStatusCode) return null;
            var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<string>>(_jsonOptions, ct);
            return envelope?.Data;
        }
        catch
        {
            return null;
        }
    }

    public async Task<string?> GetNextCscaClassroomCodeAsync(CancellationToken ct = default)
    {
        try
        {
            using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync("api/v1/csca/classrooms/next-code", ct), ct);
            if (!response.IsSuccessStatusCode) return null;
            var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<string>>(_jsonOptions, ct);
            return envelope?.Data;
        }
        catch
        {
            return null;
        }
    }

    public async Task<PaginatedData<CscaClassItem>?> GetCscaClassesAsync(
        string? search = null,
        string? batch = null,
        int pageIndex = 1,
        int pageSize = 50,
        CancellationToken ct = default)
    {
        var url = $"api/v1/csca/classes?pageIndex={pageIndex}&pageSize={pageSize}";
        if (!string.IsNullOrWhiteSpace(search)) url += $"&search={Uri.EscapeDataString(search)}";
        if (!string.IsNullOrWhiteSpace(batch)) url += $"&batch={Uri.EscapeDataString(batch)}";

        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync(url, ct), ct);
        await EnsureCscaSuccessAsync(response, "Tải danh sách lớp CSCA thất bại", ct);

        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<PaginatedData<CscaClassItem>>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<IReadOnlyList<CscaClassItem>?> GetAllCscaClassesAsync(CancellationToken ct = default)
    {
        const int pageSize = 200;
        var firstPage = await GetCscaClassesAsync(pageIndex: 1, pageSize: pageSize, ct: ct);
        if (firstPage is null) return null;

        var items = firstPage.Items.ToList();
        for (var pageIndex = 2; items.Count < firstPage.TotalCount; pageIndex++)
        {
            var page = await GetCscaClassesAsync(pageIndex: pageIndex, pageSize: pageSize, ct: ct);
            if (page is null || page.Items.Count == 0) break;
            items.AddRange(page.Items);
        }

        return items;
    }

    public async Task<CscaTeacherCostSummaryItem?> GetCscaTeacherCostSummaryAsync(
        DateTime? from = null,
        DateTime? to = null,
        string? classSourceId = null,
        CancellationToken ct = default)
    {
        var query = new List<string> { "includeProjected=true" };
        if (from.HasValue) query.Add($"from={Uri.EscapeDataString(from.Value.ToUniversalTime().ToString("O"))}");
        if (to.HasValue) query.Add($"to={Uri.EscapeDataString(to.Value.ToUniversalTime().ToString("O"))}");
        if (!string.IsNullOrWhiteSpace(classSourceId)) query.Add($"classSourceId={Uri.EscapeDataString(classSourceId)}");
        using var response = await SendWithRefreshAsync(
            () => _httpClient.GetAsync($"api/v1/payroll/csca-teacher-costs?{string.Join("&", query)}", ct), ct);
        await EnsureCscaSuccessAsync(response, "Tải chi phí giáo viên CSCA Course thất bại", ct);

        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<CscaTeacherCostSummaryItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<CscaTeacherCostSummaryItem?> UpdateCscaTeacherSettlementAsync(
        Guid employeeId,
        decimal bonusAmount,
        decimal deductionAmount,
        string paymentStatus,
        string? notes,
        DateTime? paidAt = null,
        string period = "all",
        CancellationToken ct = default)
    {
        var request = new { BonusAmount = bonusAmount, DeductionAmount = deductionAmount, PaymentStatus = paymentStatus, Notes = notes, PaidAt = paidAt, Period = period };
        using var response = await SendWithRefreshAsync(() => _httpClient.PutAsJsonAsync(
            $"api/v1/payroll/csca-teacher-costs/teachers/{employeeId:D}/settlement", request, _jsonOptions, ct), ct);
        await EnsureCscaSuccessAsync(response, "Cập nhật quyết toán lương MolyCourse thất bại", ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<CscaTeacherCostSummaryItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<bool> SyncCscaTeacherCostsForFinanceAsync(CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync(
            "api/v1/payroll/csca-teacher-costs/sync-finance",
            new { IncludeProjected = true },
            _jsonOptions,
            ct), ct);
        return await EnsureCscaSuccessAsync(response, "Đồng bộ bảng lương từ MolyCourse thất bại", ct);
    }

    public async Task<CscaTeacherCostSyncResultItem?> SyncCscaTeacherCostsForPayrollAsync(
        DateTime? from = null,
        DateTime? to = null,
        CancellationToken ct = default)
    {
        var req = new
        {
            From = from?.ToUniversalTime(),
            To = to?.ToUniversalTime(),
            IncludeProjected = true
        };
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync(
            "api/v1/payroll/csca-teacher-costs/sync-payroll",
            req,
            _jsonOptions,
            ct), ct);
        await EnsureCscaSuccessAsync(response, "Đồng bộ bảng lương giảng viên từ MolyCourse thất bại", ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<CscaTeacherCostSyncResultItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<CscaClassBreakEvenItem?> GetCscaClassBreakEvenAsync(
        Guid classId,
        DateTime? from = null,
        DateTime? to = null,
        CancellationToken ct = default)
    {
        var query = new List<string>();
        if (from.HasValue) query.Add($"from={Uri.EscapeDataString(from.Value.ToUniversalTime().ToString("O"))}");
        if (to.HasValue) query.Add($"to={Uri.EscapeDataString(to.Value.ToUniversalTime().ToString("O"))}");
        var suffix = query.Count == 0 ? string.Empty : "?" + string.Join("&", query);
        using var response = await SendWithRefreshAsync(
            () => _httpClient.GetAsync($"api/v1/csca/classes/{classId:D}/break-even{suffix}", ct), ct);
        await EnsureCscaSuccessAsync(response, "Tải phân tích hòa vốn lớp học thất bại", ct);

        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<CscaClassBreakEvenItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<List<CscaStudentDirectoryItem>?> GetCscaStudentDirectoryAsync(string? search = null, CancellationToken ct = default)
    {
        var url = "api/v1/csca/students";
        if (!string.IsNullOrWhiteSpace(search)) url += $"?search={Uri.EscapeDataString(search)}";
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync(url, ct), ct);
        await EnsureCscaSuccessAsync(response, "Tải danh sách học viên CSCA thất bại", ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<List<CscaStudentDirectoryItem>>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<List<CscaOnlineMaterialItem>?> GetCscaOnlineMaterialsAsync(string? search = null, CancellationToken ct = default)
    {
        var url = "api/v1/csca/online/materials?pageSize=100";
        if (!string.IsNullOrWhiteSpace(search)) url += $"&search={Uri.EscapeDataString(search)}";

        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync(url, ct), ct);
        await EnsureCscaSuccessAsync(response, "Tải tài liệu CSCA từ web thất bại", ct);

        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<List<CscaOnlineMaterialItem>>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<List<CscaOnlineVocabularyItem>?> GetCscaOnlineVocabularyAsync(string? search = null, CancellationToken ct = default)
    {
        var url = "api/v1/csca/online/vocabulary?pageSize=100";
        if (!string.IsNullOrWhiteSpace(search)) url += $"&search={Uri.EscapeDataString(search)}";

        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync(url, ct), ct);
        await EnsureCscaSuccessAsync(response, "Tải từ vựng CSCA từ web thất bại", ct);

        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<List<CscaOnlineVocabularyItem>>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<List<CscaOnlinePostItem>?> GetCscaOnlinePostsAsync(string? search = null, CancellationToken ct = default)
    {
        var url = "api/v1/csca/online/posts?pageSize=100";
        if (!string.IsNullOrWhiteSpace(search)) url += $"&search={Uri.EscapeDataString(search)}";

        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync(url, ct), ct);
        await EnsureCscaSuccessAsync(response, "Tải bài cộng đồng CSCA từ web thất bại", ct);

        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<List<CscaOnlinePostItem>>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<CscaClassDetailItem?> GetCscaClassDetailAsync(Guid classId, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync($"api/v1/csca/classes/{classId}", ct), ct);
        await EnsureCscaSuccessAsync(response, "Tải chi tiết lớp CSCA thất bại", ct);

        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<CscaClassDetailItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<CscaClassItem?> CreateCscaClassAsync(string code, string name, string batch, string schedule, decimal tuitionFee, Guid? courseId = null,
        bool isTrial = false, string classType = "LIVE", string? recordingContentMode = null, Guid? sourceClassId = null,
        DateTime? startDate = null, DateTime? endDate = null, string? molySubjectCode = null, CancellationToken ct = default)
    {
        var req = new
        {
            Code = code,
            Name = name,
            Batch = batch,
            Schedule = schedule,
            TuitionFee = isTrial ? 0 : tuitionFee,
            StartDate = startDate,
            EndDate = endDate,
            CourseId = courseId,
            Status = "Active",
            IsTrial = isTrial,
            ClassType = classType,
            RecordingContentMode = recordingContentMode,
            SourceClassId = sourceClassId,
            MolySubjectCode = molySubjectCode
        };
        using var res = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync("api/v1/csca/classes", req, _jsonOptions, ct), ct);
        await EnsureCscaSuccessAsync(res, "Tạo lớp CSCA thất bại", ct);
        var envelope = await res.Content.ReadFromJsonAsync<ApiEnvelope<CscaClassItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<bool> EnrollStudentAsync(Guid classId, string studentName, string email, string phone, decimal paidAmount, CancellationToken ct = default)
    {
        var req = new { StudentName = studentName, Email = email, PhoneNumber = phone, PaidAmount = paidAmount, PaymentStatus = paidAmount > 0 ? 1 : 0 };
        using var res = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync($"api/v1/csca/classes/{classId}/students", req, _jsonOptions, ct), ct);
        return await EnsureCscaSuccessAsync(res, "Ghi danh học viên thất bại", ct);
    }

    private async Task<bool> EnsureCscaSuccessAsync(HttpResponseMessage response, string action, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return true;
        var detail = await TryExtractErrorMessageAsync(response, ct);
        var nextStep = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Đăng nhập lại rồi thử thao tác.",
            HttpStatusCode.Forbidden => "Tài khoản cần được cấp quyền cho thao tác này.",
            HttpStatusCode.Conflict => "Tải lại dữ liệu rồi kiểm tra bản ghi đã thay đổi.",
            HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable => "Kiểm tra kết nối API và dịch vụ liên quan rồi thử lại.",
            _ => null
        };
        var suffix = string.IsNullOrWhiteSpace(detail)
            ? $"API trả HTTP {(int)response.StatusCode} ({response.ReasonPhrase})."
            : $"{detail} (HTTP {(int)response.StatusCode})";
        throw new InvalidOperationException($"{action}: {suffix}{(nextStep is null ? string.Empty : $" {nextStep}")}");
    }

    private async Task<string?> TryExtractErrorMessageAsync(HttpResponseMessage response, CancellationToken ct = default)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            if (string.IsNullOrWhiteSpace(body)) return null;

            using var doc = System.Text.Json.JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return body.Length <= 500 ? body : body[..500] + "…";
            var message = root.TryGetProperty("message", out var msgElem) && msgElem.ValueKind == JsonValueKind.String
                ? msgElem.GetString()
                : root.TryGetProperty("Message", out var msgElemCap) && msgElemCap.ValueKind == JsonValueKind.String
                    ? msgElemCap.GetString() : null;
            if (root.TryGetProperty("errors", out var errElem) || root.TryGetProperty("Errors", out errElem))
            {
                if (errElem.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    var list = errElem.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String)
                        .Select(x => x.GetString()).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
                    if (list.Count > 0) return string.Join("\n", list);
                }
                else if (errElem.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    var list = errElem.EnumerateObject()
                        .Where(p => p.Value.ValueKind == JsonValueKind.Array)
                        .SelectMany(p => p.Value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String)
                            .Select(v => $"{p.Name}: {v.GetString()}"))
                        .Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
                    if (list.Count > 0) return string.Join("\n", list);
                }
            }
            if (root.TryGetProperty("detail", out var detailElem) && detailElem.ValueKind == JsonValueKind.String)
            {
                var detail = detailElem.GetString();
                if (!string.IsNullOrWhiteSpace(detail))
                {
                    var suggestion = root.TryGetProperty("suggestion", out var suggestionElem) &&
                        suggestionElem.ValueKind == JsonValueKind.String ? suggestionElem.GetString() : null;
                    var correlationId = root.TryGetProperty("correlationId", out var correlationElem) &&
                        correlationElem.ValueKind == JsonValueKind.String ? correlationElem.GetString() : null;
                    return detail +
                        (string.IsNullOrWhiteSpace(suggestion) ? string.Empty : $" Cách xử lý: {suggestion}") +
                        (string.IsNullOrWhiteSpace(correlationId) ? string.Empty : $" Mã yêu cầu: {correlationId}");
                }
            }
            if (!string.IsNullOrWhiteSpace(message)) return message;
            if (root.TryGetProperty("title", out var titleElem) && titleElem.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                return titleElem.GetString();
            }
        }
        catch (JsonException)
        {
            // Proxy and gateway failures may return plain text instead of the API envelope.
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!string.IsNullOrWhiteSpace(body) && !body.TrimStart().StartsWith('<'))
                return body.Length <= 500 ? body.Trim() : body[..500].Trim() + "…";
        }
        return null;
    }

    public async Task<bool> EnrollCscaStudentAsync(
        Guid classId, string studentName, string email, string phone, int? age,
        string hometown, decimal paidAmount, int paymentStatus, string notes, DateTime? debtDueDate = null,
        decimal discountAmount = 0, string? discountNote = null, string? studentCode = null, CancellationToken ct = default)
    {
        var req = new
        {
            StudentName = studentName,
            Email = email,
            PhoneNumber = phone,
            Age = age,
            Hometown = hometown,
            PaidAmount = paidAmount,
            PaymentStatus = paymentStatus,
            DiscountAmount = discountAmount,
            DiscountNote = discountNote,
            Notes = notes,
            DebtDueDate = debtDueDate,
            StudentCode = studentCode
        };
        using var res = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync($"api/v1/csca/classes/{classId}/students", req, _jsonOptions, ct), ct);
        return await EnsureCscaSuccessAsync(res, "Thêm học viên vào lớp thất bại", ct);
    }

    public async Task<bool> UpdateCscaClassAsync(
        Guid classId, string name, string batch, string schedule, decimal tuitionFee,
        DateTime? startDate, DateTime? endDate, string status, Guid? courseId = null, bool? isTrial = null,
        string? classType = null, string? recordingContentMode = null, Guid? sourceClassId = null,
        string? molySubjectCode = null, CancellationToken ct = default)
    {
        var req = new
        {
            Name = name,
            Batch = batch,
            Schedule = schedule,
            TuitionFee = isTrial == true ? 0 : tuitionFee,
            StartDate = startDate,
            EndDate = endDate,
            CourseId = courseId,
            Status = status,
            IsTrial = isTrial,
            ClassType = classType,
            RecordingContentMode = recordingContentMode,
            SourceClassId = sourceClassId,
            MolySubjectCode = molySubjectCode
        };
        using var res = await SendWithRefreshAsync(() => _httpClient.PutAsJsonAsync($"api/v1/csca/classes/{classId}", req, _jsonOptions, ct), ct);
        return await EnsureCscaSuccessAsync(res, "Cập nhật lớp CSCA thất bại", ct);
    }

    public async Task<bool> DeleteCscaClassAsync(Guid classId, CancellationToken ct = default)
    {
        using var res = await SendWithRefreshAsync(() => _httpClient.DeleteAsync($"api/v1/csca/classes/{classId}", ct), ct);
        return await EnsureCscaSuccessAsync(res, "Xóa lớp CSCA thất bại", ct);
    }

    public async Task<bool> UpdateCscaStudentAsync(
        Guid classId, Guid studentId, string studentName, string? email, string? phone,
        int? age, string? hometown, decimal paidAmount, int paymentStatus, string? notes, DateTime? debtDueDate = null,
        decimal discountAmount = 0, string? discountNote = null, string? studentCode = null, CancellationToken ct = default)
    {
        var req = new
        {
            StudentName = studentName,
            Email = email,
            PhoneNumber = phone,
            Age = age,
            Hometown = hometown,
            PaidAmount = paidAmount,
            PaymentStatus = paymentStatus,
            DiscountAmount = discountAmount,
            DiscountNote = discountNote,
            Notes = notes,
            DebtDueDate = debtDueDate,
            StudentCode = studentCode
        };
        using var res = await SendWithRefreshAsync(() => _httpClient.PutAsJsonAsync($"api/v1/csca/classes/{classId}/students/{studentId}/payment", req, _jsonOptions, ct), ct);
        return await EnsureCscaSuccessAsync(res, "Cập nhật học viên và học phí thất bại", ct);
    }

    public async Task<bool> RemoveCscaStudentAsync(Guid classId, Guid studentId, CancellationToken ct = default)
    {
        using var res = await SendWithRefreshAsync(() => _httpClient.DeleteAsync($"api/v1/csca/classes/{classId}/students/{studentId}", ct), ct);
        return await EnsureCscaSuccessAsync(res, "Xóa học viên khỏi lớp thất bại", ct);
    }

    public async Task<bool> RemoveCscaStaffAsync(Guid classId, Guid staffId, CancellationToken ct = default)
    {
        using var res = await SendWithRefreshAsync(() => _httpClient.DeleteAsync($"api/v1/csca/classes/{classId}/staff/{staffId}", ct), ct);
        return await EnsureCscaSuccessAsync(res, "Hủy phân công nhân sự thất bại", ct);
    }

    public async Task<bool> AssignStaffAsync(Guid classId, Guid employeeId, string roleInClass, decimal compensationRate, string? notes = null, CancellationToken ct = default)
    {
        var req = new { EmployeeId = employeeId, RoleInClass = roleInClass, CompensationRate = compensationRate, Notes = notes };
        using var res = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync($"api/v1/csca/classes/{classId}/staff", req, _jsonOptions, ct), ct);
        return await EnsureCscaSuccessAsync(res, "Phân công nhân sự thất bại", ct);
    }

    public async Task<bool> UpdateCscaStaffAsync(Guid classId, Guid staffId, string roleInClass, decimal compensationRate, string? notes = null, CancellationToken ct = default)
    {
        var req = new { RoleInClass = roleInClass, CompensationRate = compensationRate, Notes = notes };
        using var res = await SendWithRefreshAsync(() => _httpClient.PutAsJsonAsync($"api/v1/csca/classes/{classId}/staff/{staffId}", req, _jsonOptions, ct), ct);
        return await EnsureCscaSuccessAsync(res, "Cập nhật phân công thất bại", ct);
    }

    public async Task<bool> AddCscaScheduleAsync(Guid classId, int dayOfWeek, TimeSpan startTime, TimeSpan endTime, string? room, string? meetingUrl, string? notes, Guid? classroomId = null, CancellationToken ct = default)
    {
        var req = new { DayOfWeek = dayOfWeek, StartTime = startTime, EndTime = endTime, Room = room, MeetingUrl = meetingUrl, Notes = notes, ClassroomId = classroomId };
        using var res = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync($"api/v1/csca/classes/{classId}/schedules", req, _jsonOptions, ct), ct);
        return await EnsureCscaSuccessAsync(res, "Tạo khung giờ cố định thất bại", ct);
    }

    public async Task<bool> UpdateCscaScheduleAsync(Guid classId, Guid scheduleId, int dayOfWeek, TimeSpan startTime, TimeSpan endTime, string? room, string? meetingUrl, string? notes, Guid? classroomId = null, CancellationToken ct = default)
    {
        var req = new { DayOfWeek = dayOfWeek, StartTime = startTime, EndTime = endTime, Room = room, MeetingUrl = meetingUrl, Notes = notes, ClassroomId = classroomId };
        using var res = await SendWithRefreshAsync(() => _httpClient.PutAsJsonAsync($"api/v1/csca/classes/{classId}/schedules/{scheduleId}", req, _jsonOptions, ct), ct);
        return await EnsureCscaSuccessAsync(res, "Cập nhật khung giờ cố định thất bại", ct);
    }

    public async Task<bool> RemoveCscaScheduleAsync(Guid classId, Guid scheduleId, CancellationToken ct = default)
    {
        using var res = await SendWithRefreshAsync(() => _httpClient.DeleteAsync($"api/v1/csca/classes/{classId}/schedules/{scheduleId}", ct), ct);
        return await EnsureCscaSuccessAsync(res, "Xóa khung giờ cố định thất bại", ct);
    }

    public async Task<IReadOnlyList<CscaClassroomItem>?> GetCscaClassroomsAsync(bool includeInactive = false, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync($"api/v1/csca/classrooms?includeInactive={includeInactive}", ct), ct);
        await EnsureCscaSuccessAsync(response, "Tải danh sách phòng học thất bại", ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<List<CscaClassroomItem>>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<bool> CreateCscaClassroomAsync(string code, string name, int? capacity, string? location, bool isActive, CancellationToken ct = default)
    {
        var req = new { Code = code, Name = name, Capacity = capacity, Location = location, IsActive = isActive };
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync("api/v1/csca/classrooms", req, _jsonOptions, ct), ct);
        return await EnsureCscaSuccessAsync(response, "Tạo phòng học thất bại", ct);
    }

    public async Task<bool> UpdateCscaClassroomAsync(Guid classroomId, string name, int? capacity, string? location, bool isActive, CancellationToken ct = default)
    {
        var req = new { Name = name, Capacity = capacity, Location = location, IsActive = isActive };
        using var response = await SendWithRefreshAsync(() => _httpClient.PutAsJsonAsync($"api/v1/csca/classrooms/{classroomId}", req, _jsonOptions, ct), ct);
        return await EnsureCscaSuccessAsync(response, "Cập nhật phòng học thất bại", ct);
    }

    public async Task<bool> RemoveCscaClassroomAsync(Guid classroomId, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.DeleteAsync($"api/v1/csca/classrooms/{classroomId}", ct), ct);
        return await EnsureCscaSuccessAsync(response, "Xóa phòng học thất bại", ct);
    }

    public async Task<IReadOnlyList<CscaLessonSessionItem>?> GetCscaLessonSessionsAsync(Guid classId, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync($"api/v1/csca/classes/{classId}/sessions", ct), ct);
        await EnsureCscaSuccessAsync(response, "Tải các buổi học thất bại", ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<List<CscaLessonSessionItem>>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<bool> CreateCscaLessonSessionAsync(Guid classId, DateOnly lessonDate, TimeSpan startTime, TimeSpan endTime, Guid? classroomId, string? meetingUrl, string? notes, string status = "Scheduled", string sessionKind = "Supplemental", Guid? replacementForSessionId = null, string curriculumAction = "Append", CancellationToken ct = default)
    {
        var req = new { LessonDate = lessonDate, StartTime = startTime, EndTime = endTime, ClassroomId = classroomId, MeetingUrl = meetingUrl, Notes = notes, Status = status, SessionKind = sessionKind, ReplacementForSessionId = replacementForSessionId, CurriculumAction = curriculumAction };
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync($"api/v1/csca/classes/{classId}/sessions", req, _jsonOptions, ct), ct);
        return await EnsureCscaSuccessAsync(response, "Tạo buổi học thất bại", ct);
    }

    public async Task<bool> CancelCscaLessonSessionAsync(Guid classId, Guid sessionId, string reason, bool shiftCurriculum = true, bool extendCourse = true, CancellationToken ct = default)
    {
        var req = new { Reason = reason, ShiftCurriculum = shiftCurriculum, ExtendCourse = extendCourse };
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync($"api/v1/csca/classes/{classId}/sessions/{sessionId}/cancel", req, _jsonOptions, ct), ct);
        return await EnsureCscaSuccessAsync(response, "Hủy buổi học thất bại", ct);
    }

    public async Task<bool> UpdateCscaLessonSessionAsync(Guid classId, Guid sessionId, DateOnly lessonDate, TimeSpan startTime, TimeSpan endTime, Guid? classroomId, string? meetingUrl, string? notes, string status, string? changeReason = null, CancellationToken ct = default)
    {
        var req = new { LessonDate = lessonDate, StartTime = startTime, EndTime = endTime, ClassroomId = classroomId, MeetingUrl = meetingUrl, Notes = notes, Status = status, ChangeReason = changeReason };
        using var response = await SendWithRefreshAsync(() => _httpClient.PutAsJsonAsync($"api/v1/csca/classes/{classId}/sessions/{sessionId}", req, _jsonOptions, ct), ct);
        return await EnsureCscaSuccessAsync(response, "Cập nhật buổi học thất bại", ct);
    }

    public async Task<bool> RemoveCscaLessonSessionAsync(Guid classId, Guid sessionId, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.DeleteAsync($"api/v1/csca/classes/{classId}/sessions/{sessionId}", ct), ct);
        return await EnsureCscaSuccessAsync(response, "Xóa buổi học thất bại", ct);
    }

    public async Task<int?> GenerateCscaLessonSessionsAsync(Guid classId, DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        var req = new { FromDate = fromDate, ToDate = toDate };
        using var response = await SendWithRefreshAsync(() => _httpClient.PostAsJsonAsync($"api/v1/csca/classes/{classId}/sessions/generate", req, _jsonOptions, ct), ct);
        await EnsureCscaSuccessAsync(response, "Tạo buổi học từ lịch cố định thất bại", ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<int>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<IReadOnlyList<CscaLessonAttendanceItem>?> GetCscaLessonAttendanceAsync(Guid classId, Guid sessionId, CancellationToken ct = default)
    {
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync($"api/v1/csca/classes/{classId}/sessions/{sessionId}/attendance", ct), ct);
        await EnsureCscaSuccessAsync(response, "Tải điểm danh buổi học thất bại", ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<List<CscaLessonAttendanceItem>>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<CscaClassAttendanceReportItem?> GetCscaAttendanceReportAsync(
        Guid classId, DateOnly? fromDate = null, DateOnly? toDate = null, CancellationToken ct = default)
    {
        var url = $"api/v1/csca/classes/{classId}/attendance-report";
        var parameters = new List<string>();
        if (fromDate.HasValue) parameters.Add($"fromDate={fromDate.Value:yyyy-MM-dd}");
        if (toDate.HasValue) parameters.Add($"toDate={toDate.Value:yyyy-MM-dd}");
        if (parameters.Count > 0) url += "?" + string.Join("&", parameters);
        using var response = await SendWithRefreshAsync(() => _httpClient.GetAsync(url, ct), ct);
        await EnsureCscaSuccessAsync(response, "Tải báo cáo điểm danh từ web thất bại", ct);
        var envelope = await response.Content.ReadFromJsonAsync<ApiEnvelope<CscaClassAttendanceReportItem>>(_jsonOptions, ct);
        return envelope?.Data;
    }

    public async Task<bool> UpsertCscaLessonAttendanceAsync(
        Guid classId,
        Guid sessionId,
        Guid studentId,
        string status,
        string? notes = null,
        DateTime? checkInAt = null,
        CancellationToken ct = default)
    {
        var req = new { StudentId = studentId, Status = status, CheckInAt = checkInAt, Notes = notes };
        using var response = await SendWithRefreshAsync(() => _httpClient.PutAsJsonAsync($"api/v1/csca/classes/{classId}/sessions/{sessionId}/attendance", req, _jsonOptions, ct), ct);
        return await EnsureCscaSuccessAsync(response, "Lưu điểm danh thất bại", ct);
    }

}
