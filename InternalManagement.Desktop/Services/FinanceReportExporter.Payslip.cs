using System.Globalization;
using System.Text;

namespace InternalManagement.Desktop.Services;

public static partial class FinanceReportExporter
{
    public static string BuildTeacherStatementHtml(ApiClient.FinanceTeacherCostItem teacher, DateTime? asOf = null) =>
        BuildTeacherStatementHtml(teacher, asOf, sessionDetails: null, periodStart: null, periodEnd: null, companyTitle: null);

    public static string BuildTeacherStatementHtml(
        ApiClient.FinanceTeacherCostItem teacher,
        DateTime? asOf,
        IReadOnlyList<ApiClient.FinanceMolyTeacherSessionItem>? sessionDetails,
        DateTime? periodStart = null,
        DateTime? periodEnd = null,
        string? companyTitle = null)
    {
        ArgumentNullException.ThrowIfNull(teacher);

        var company = string.IsNullOrWhiteSpace(companyTitle) ? DefaultCompanyTitle : companyTitle.Trim();
        var reportDate = asOf.HasValue ? ToDisplayTime(asOf.Value) : DateTime.Now;
        var docCode = $"PL-{reportDate:yyyyMMdd}-{Math.Abs(teacher.EmployeeId.GetHashCode()) % 10000:D4}";
        var hasPeriod = periodStart.HasValue && periodEnd.HasValue;
        var periodLabel = hasPeriod
            ? $"Tháng {ToDisplayTime(periodStart!.Value):MM/yyyy} ({FormatDate(ToDisplayTime(periodStart.Value))} – {FormatDate(ToDisplayTime(periodEnd!.Value.AddTicks(-1)))})"
            : $"Quyết toán lũy kế đến ngày {FormatDate(reportDate)}";

        var sessions = (sessionDetails ?? [])
            .OrderBy(x => x.StartTime)
            .ThenBy(x => x.ClassTitle)
            .ToList();

        var periodSessions = hasPeriod
            ? sessions.Where(x => x.StartTime >= periodStart!.Value && x.StartTime < periodEnd!.Value).ToList()
            : sessions;

        var completedCount = sessions.Count > 0 ? sessions.Count(x => x.IsCompleted) : teacher.CompletedSessionCount;
        var totalCount = sessions.Count > 0 ? sessions.Count : teacher.TotalSessionCount;
        var completedHours = sessions.Count > 0 ? sessions.Where(x => x.IsCompleted).Sum(x => x.DurationHours) : teacher.CompletedHours;

        var body = new StringBuilder();
        AppendEnterpriseTeacherProfileSection(body, teacher, completedCount, totalCount, completedHours, periodLabel);
        AppendEnterpriseKpiStrip(body, teacher);
        AppendSettlementBreakdownTable(body, teacher, periodSessions, hasPeriod, periodStart);
        AppendClassBreakdownSection(body, sessions);
        AppendSessionAttendanceLogSection(body, sessions, periodStart, periodEnd);
        AppendAdvanceAndPaymentLedgersSection(body, teacher);

        return BuildEnterprisePayslipDocument(
            pageTitle: $"Phiếu lương - {teacher.TeacherName}",
            companyTitle: company,
            docCode: docCode,
            periodLabel: periodLabel,
            statusLabel: teacher.PaymentStatusLabel,
            lmsId: teacher.TeacherLmsId,
            reportDate: reportDate,
            bodyHtml: body.ToString());
    }

    private static void AppendEnterpriseTeacherProfileSection(
        StringBuilder body,
        ApiClient.FinanceTeacherCostItem teacher,
        int completedCount,
        int totalCount,
        decimal completedHours,
        string periodLabel)
    {
        var employeeIds = new List<string>();
        if (!string.IsNullOrWhiteSpace(teacher.EmployeeCode))
            employeeIds.Add(teacher.EmployeeCode!);
        if (teacher.TeacherLmsId.HasValue)
            employeeIds.Add($"LMS #{teacher.TeacherLmsId.Value}");
        var codeText = employeeIds.Count > 0 ? string.Join(" · ", employeeIds) : "—";

        var contactParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(teacher.Phone)) contactParts.Add(teacher.Phone!);
        if (!string.IsNullOrWhiteSpace(teacher.Email)) contactParts.Add(teacher.Email!);
        var contactText = contactParts.Count > 0 ? string.Join(" · ", contactParts) : "—";

        var bankName = string.IsNullOrWhiteSpace(teacher.BankName) ? "Chưa cập nhật" : teacher.BankName!;
        var accountInfo = !string.IsNullOrWhiteSpace(teacher.BankAccountNumber)
            ? (string.IsNullOrWhiteSpace(teacher.BankAccountHolder)
                ? teacher.BankAccountNumber!
                : $"{teacher.BankAccountNumber} ({teacher.BankAccountHolder})")
            : "Chưa cập nhật";

        var workloadText = totalCount > 0
            ? $"{completedCount}/{totalCount} buổi đã dạy · {completedHours:0.##} giờ"
            : "Tổng hợp từ bảng quyết toán";

        body.AppendLine("<section class=\"v-section\">");
        body.AppendLine("<table class=\"info-grid\"><tbody>");
        body.Append("<tr>")
            .Append("<td class=\"lbl\">Họ và tên giáo viên</td><td class=\"val strong\">").Append(Enc(teacher.TeacherName)).Append("</td>")
            .Append("<td class=\"lbl\">Mã nhân sự / LMS</td><td class=\"val\">").Append(Enc(codeText)).AppendLine("</td></tr>");
        body.Append("<tr>")
            .Append("<td class=\"lbl\">Chức danh / Vai trò</td><td class=\"val\">").Append(Enc(string.IsNullOrWhiteSpace(teacher.Position) ? "Giảng viên đào tạo" : teacher.Position)).Append("</td>")
            .Append("<td class=\"lbl\">Liên hệ</td><td class=\"val\">").Append(Enc(contactText)).AppendLine("</td></tr>");
        body.Append("<tr>")
            .Append("<td class=\"lbl\">Ngân hàng thụ hưởng</td><td class=\"val\">").Append(Enc(bankName)).Append("</td>")
            .Append("<td class=\"lbl\">Số tài khoản</td><td class=\"val mono\">").Append(Enc(accountInfo)).AppendLine("</td></tr>");
        body.Append("<tr>")
            .Append("<td class=\"lbl\">Khối lượng đối soát</td><td class=\"val\">").Append(Enc(workloadText)).Append("</td>")
            .Append("<td class=\"lbl\">Kỳ / Trạng thái</td><td class=\"val\">").Append(Enc($"{periodLabel} · {teacher.PaymentStatusLabel}")).AppendLine("</td></tr>");
        body.AppendLine("</tbody></table></section>");
    }

    private static void AppendEnterpriseKpiStrip(StringBuilder body, ApiClient.FinanceTeacherCostItem teacher)
    {
        var netClass = teacher.UnpaidEarned > 0 ? "pay-due" : "pay-clear";
        body.AppendLine("<section class=\"summary-strip\">");
        AppendSummaryCell(body, "(A) Công thực tế ròng", Money(teacher.EarnedAmount), "Công đã dạy + Thưởng − Khấu trừ", "v-neutral");
        AppendSummaryCell(body, "(B) Đã trả &amp; cấn trừ", Money(teacher.SettledAmount), $"Tiền đã chi + cấn ứng ({Money(teacher.AdvancesApplied)})", "v-pos");
        AppendSummaryCell(body, "(C) Tạm ứng còn dư", Money(teacher.RemainingAdvance), $"Đã ứng {Money(teacher.AdvancesIssued)} · Đã hoàn {Money(teacher.AdvancesReturned)}", teacher.RemainingAdvance > 0 ? "v-warn" : "v-neutral");
        AppendSummaryCell(body, "(D) Tiền mặt còn phải chuyển", Money(teacher.UnpaidEarned), "Số tiền thực tế chi chuyển khoản", netClass, isPrimary: true);
        body.AppendLine("</section>");

        body.Append("<div class=\"words-box\"><strong>Số tiền còn chuyển (bằng chữ):</strong> <span>")
            .Append(Enc(VietnameseNumberToWords.ToVndWords(teacher.UnpaidEarned)))
            .AppendLine("</span></div>");
    }

    private static void AppendSummaryCell(
        StringBuilder body,
        string label,
        string value,
        string note,
        string toneClass,
        bool isPrimary = false)
    {
        var cls = isPrimary ? "sum-cell primary" : "sum-cell";
        body.Append("<div class=\"").Append(cls).Append("\">")
            .Append("<div class=\"sum-lbl\">").Append(label).Append("</div>")
            .Append("<div class=\"sum-val ").Append(toneClass).Append("\">").Append(Enc(value)).Append("</div>")
            .Append("<div class=\"sum-sub\">").Append(Enc(note)).AppendLine("</div></div>");
    }

    private static void AppendSettlementBreakdownTable(
        StringBuilder body,
        ApiClient.FinanceTeacherCostItem teacher,
        IReadOnlyList<ApiClient.FinanceMolyTeacherSessionItem> periodSessions,
        bool hasPeriod,
        DateTime? periodStart)
    {
        body.AppendLine("<section class=\"v-section\">");
        body.AppendLine("<h2>I. Bảng quyết toán thù lao, phụ cấp &amp; tạm ứng</h2>");
        body.AppendLine("<table class=\"voucher-tbl\"><thead><tr>");
        body.AppendLine("<th style=\"width:44px\" class=\"ctr\">STT</th><th>Khoản mục thanh toán</th><th>Căn cứ tính &amp; diễn giải nghiệp vụ</th><th class=\"num\" style=\"width:150px\">Số tiền (VNĐ)</th>");
        body.AppendLine("</tr></thead><tbody>");

        AppendSettlementLine(body, "01", "Công buổi đã dạy", "Tổng thù lao các buổi hoàn thành theo đơn giá Moly Course LMS", Money(teacher.GrossEarnedAmount));
        if (hasPeriod && periodSessions.Count > 0)
        {
            var periodCompleted = periodSessions.Where(x => x.IsCompleted).ToList();
            var periodHours = periodCompleted.Sum(x => x.DurationHours);
            var periodAmount = periodSessions.Sum(x => x.AccruedAmount);
            AppendSettlementLine(
                body,
                "—",
                $"  ↳ Riêng phần phát sinh trong T{ToDisplayTime(periodStart!.Value):MM/yyyy}",
                $"{periodCompleted.Count} buổi hoàn thành · {periodHours:0.##} giờ giảng dạy",
                Money(periodAmount),
                rowClass: "row-indent");
        }

        AppendSettlementLine(body, "02", "Thưởng / Phụ cấp", "Khoản thưởng hiệu suất, phụ cấp bổ sung kỳ đối soát", Money(teacher.BonusAmount), valueClass: teacher.BonusAmount > 0 ? "v-pos" : null);
        AppendSettlementLine(body, "03", "Khấu trừ / Giảm trừ", "Khoản khấu trừ vi phạm hoặc điều chỉnh giảm (nếu có)", Money(teacher.DeductionAmount), valueClass: teacher.DeductionAmount > 0 ? "v-neg" : null);
        AppendSettlementLine(body, "04", "Công thực tế ròng", "Công thức kế toán: (01) + (02) − (03)", Money(teacher.EarnedAmount), rowClass: "row-subtotal", valueClass: "bold");
        AppendSettlementLine(body, "05", "Đã quyết toán", "Tổng đã thanh toán tiền mặt và tạm ứng đã tự động cấn trừ", Money(teacher.SettledAmount), valueClass: "v-pos");
        AppendSettlementLine(body, "5a", "  ↳ Tổng tiền đã ứng cho giáo viên", "Tổng lũy kế các phiếu tạm ứng đã chi", Money(teacher.AdvancesIssued), rowClass: "row-indent");
        AppendSettlementLine(body, "5b", "  ↳ Tiền ứng giáo viên đã hoàn", "Số tiền hoàn ứng bằng tiền mặt/chuyển khoản", Money(teacher.AdvancesReturned), rowClass: "row-indent");
        AppendSettlementLine(body, "5c", "  ↳ Đã cấn trừ ứng vào lương", "Số tiền ứng đã trừ trực tiếp vào công giảng dạy", Money(teacher.AdvancesApplied), rowClass: "row-indent");
        AppendSettlementLine(body, "5d", "  ↳ Ứng còn dư chuyển kỳ sau", "Số tiền đã ứng nhưng chưa khấu trừ hết", Money(teacher.RemainingAdvance), rowClass: "row-indent", valueClass: teacher.RemainingAdvance > 0 ? "v-warn bold" : null);
        AppendSettlementLine(body, "06", "Tiền mặt còn phải chuyển", "Số thực lĩnh chuyển khoản kỳ này: (04) − (05)", Money(teacher.UnpaidEarned), rowClass: "row-grand", valueClass: teacher.UnpaidEarned > 0 ? "pay-due bold" : "v-pos bold");

        if (teacher.FutureProjectedAmount > 0)
        {
            AppendSettlementLine(body, "—", "Dự kiến lịch dạy sắp tới (tham khảo)", "Các buổi chưa diễn ra theo lịch Moly LMS (chưa quyết toán)", Money(teacher.FutureProjectedAmount), rowClass: "row-indent muted");
        }

        body.AppendLine("</tbody></table></section>");
    }

    private static void AppendSettlementLine(
        StringBuilder body,
        string code,
        string item,
        string description,
        string amountText,
        string? rowClass = null,
        string? valueClass = null)
    {
        var trAttr = string.IsNullOrEmpty(rowClass) ? string.Empty : $" class=\"{rowClass}\"";
        var amtCls = string.IsNullOrEmpty(valueClass) ? "num" : $"num {valueClass}";
        body.Append("<tr").Append(trAttr).Append(">")
            .Append("<td class=\"ctr mono\">").Append(Enc(code)).Append("</td>")
            .Append("<td class=\"bold\">").Append(Enc(item)).Append("</td>")
            .Append("<td class=\"desc\">").Append(Enc(description)).Append("</td>")
            .Append("<td class=\"").Append(amtCls).Append("\">").Append(Enc(amountText)).AppendLine("</td></tr>");
    }

    private static void AppendClassBreakdownSection(
        StringBuilder body,
        IReadOnlyList<ApiClient.FinanceMolyTeacherSessionItem> sessions)
    {
        body.AppendLine("<section class=\"v-section\">");
        body.AppendLine("<h2>II. Bảng tổng hợp thù lao theo từng lớp học (Moly Course LMS)</h2>");
        if (sessions.Count == 0)
        {
            body.AppendLine("<p class=\"empty-note\">Chưa có bảng kê theo lớp đồng bộ từ Moly Course LMS cho phiếu này.</p></section>");
            return;
        }

        var groups = sessions
            .GroupBy(x => new { x.ClassTitle, Course = x.CourseTitle ?? string.Empty, Role = x.RoleLabel })
            .OrderBy(g => g.Key.ClassTitle)
            .ThenBy(g => g.Key.Role)
            .ToList();

        body.AppendLine("<table class=\"voucher-tbl\"><thead><tr>");
        body.AppendLine("<th style=\"width:38px\" class=\"ctr\">STT</th><th>Lớp học &amp; khóa học</th><th class=\"ctr\" style=\"width:95px\">Vai trò</th><th class=\"ctr\" style=\"width:95px\">Số buổi</th><th class=\"num\" style=\"width:75px\">Tổng giờ</th><th class=\"num\" style=\"width:110px\">Đơn giá BQ</th><th class=\"num\" style=\"width:125px\">Công đã dạy</th><th class=\"num\" style=\"width:115px\">Dự kiến thêm</th>");
        body.AppendLine("</tr></thead><tbody>");

        var idx = 1;
        decimal sumHours = 0;
        decimal sumAccrued = 0;
        decimal sumFuture = 0;
        foreach (var g in groups)
        {
            var done = g.Count(x => x.IsCompleted);
            var hrs = g.Where(x => x.IsCompleted).Sum(x => x.DurationHours);
            var accrued = g.Sum(x => x.AccruedAmount);
            var future = g.Sum(x => Math.Max(0m, (x.ProjectedAmount ?? x.AccruedAmount) - x.AccruedAmount));
            var avgRate = g.Average(x => x.EffectiveHourlyRate);
            sumHours += hrs;
            sumAccrued += accrued;
            sumFuture += future;

            var classLabel = string.IsNullOrWhiteSpace(g.Key.Course)
                ? g.Key.ClassTitle
                : $"{g.Key.ClassTitle} ({g.Key.Course})";

            body.Append("<tr>")
                .Append("<td class=\"ctr mono\">").Append(idx++).Append("</td>")
                .Append("<td class=\"bold\">").Append(Enc(classLabel)).Append("</td>")
                .Append("<td class=\"ctr\">").Append(Enc(g.Key.Role)).Append("</td>")
                .Append("<td class=\"ctr mono\">").Append($"{done}/{g.Count()}").Append("</td>")
                .Append("<td class=\"num\">").Append($"{hrs:0.##}h").Append("</td>")
                .Append("<td class=\"num\">").Append(Enc(Money(avgRate))).Append("</td>")
                .Append("<td class=\"num bold\">").Append(Enc(Money(accrued))).Append("</td>")
                .Append("<td class=\"num muted\">").Append(Enc(Money(future))).AppendLine("</td></tr>");
        }

        body.AppendLine("</tbody><tfoot><tr>");
        body.Append("<td colspan=\"3\">TỔNG CỘNG THEO LỚP</td>")
            .Append("<td class=\"ctr mono\">").Append($"{sessions.Count(x => x.IsCompleted)}/{sessions.Count}").Append("</td>")
            .Append("<td class=\"num\">").Append($"{sumHours:0.##}h").Append("</td>")
            .Append("<td class=\"num\">—</td>")
            .Append("<td class=\"num\">").Append(Enc(Money(sumAccrued))).Append("</td>")
            .Append("<td class=\"num\">").Append(Enc(Money(sumFuture))).AppendLine("</td>");
        body.AppendLine("</tr></tfoot></table></section>");
    }

    private static void AppendSessionAttendanceLogSection(
        StringBuilder body,
        IReadOnlyList<ApiClient.FinanceMolyTeacherSessionItem> sessions,
        DateTime? periodStart,
        DateTime? periodEnd)
    {
        body.AppendLine("<section class=\"v-section\">");
        body.AppendLine("<h2>III. Bảng kê chi tiết từng buổi dạy &amp; đối soát chấm công thực tế (Moly LMS)</h2>");
        if (sessions.Count == 0)
        {
            body.AppendLine("<p class=\"empty-note\">Chưa có lịch sử từng buổi dạy từ Moly Course LMS.</p></section>");
            return;
        }

        var hasPeriod = periodStart.HasValue && periodEnd.HasValue;
        body.AppendLine("<table class=\"voucher-tbl compact\"><thead><tr>");
        body.AppendLine("<th style=\"width:34px\" class=\"ctr\">STT</th><th class=\"ctr\" style=\"width:78px\">Ngày dạy</th><th class=\"ctr\" style=\"width:82px\">Kế hoạch</th><th class=\"ctr\" style=\"width:88px\">Chấm Vào/Ra</th><th>Lớp học &amp; tên buổi dạy</th><th class=\"ctr\" style=\"width:62px\">Thời lượng</th><th class=\"num\" style=\"width:92px\">Đơn giá</th><th class=\"num\" style=\"width:100px\">Thành tiền</th><th class=\"ctr\" style=\"width:105px\">Trạng thái</th>");
        body.AppendLine("</tr></thead><tbody>");

        var idx = 1;
        decimal totalHours = 0;
        decimal totalAmount = 0;
        foreach (var s in sessions)
        {
            var inSelectedPeriod = hasPeriod && s.StartTime >= periodStart!.Value && s.StartTime < periodEnd!.Value;
            totalHours += s.DurationHours;
            totalAmount += s.EffectiveAmount;

            var statusDetail = s.IsCompleted
                ? $"{s.AttendanceStatusDisplay} · {s.SessionStatusDisplay}"
                : s.SessionStatusDisplay;
            var periodTag = hasPeriod && !inSelectedPeriod ? " [Ngoài kỳ]" : string.Empty;
            var rowCls = hasPeriod && !inSelectedPeriod ? " class=\"row-outside\"" : string.Empty;

            body.Append("<tr").Append(rowCls).Append(">")
                .Append("<td class=\"ctr mono\">").Append(idx++).Append("</td>")
                .Append("<td class=\"ctr mono\">").Append(Enc(s.TeachingDateDisplay)).Append("</td>")
                .Append("<td class=\"ctr mono\">").Append(Enc(s.ScheduleTimeDisplay)).Append("</td>")
                .Append("<td class=\"ctr mono\">").Append(Enc(s.AttendanceTimeDisplay)).Append("</td>")
                .Append("<td><span class=\"bold\">").Append(Enc(s.ClassTitle)).Append("</span>")
                .Append(string.IsNullOrWhiteSpace(s.SessionTitle) ? string.Empty : $" — {Enc(s.SessionTitle)}")
                .Append(string.IsNullOrEmpty(periodTag) ? string.Empty : $"<span class=\"tag-out\">{Enc(periodTag)}</span>")
                .Append("</td>")
                .Append("<td class=\"ctr\">").Append(Enc(s.DurationDisplay)).Append("</td>")
                .Append("<td class=\"num\">").Append(Enc(Money(s.EffectiveHourlyRate))).Append("</td>")
                .Append("<td class=\"num bold\">").Append(Enc(Money(s.EffectiveAmount))).Append("</td>")
                .Append("<td class=\"ctr\">").Append(Enc(statusDetail)).AppendLine("</td></tr>");
        }

        body.AppendLine("</tbody><tfoot><tr>");
        body.Append("<td colspan=\"5\">TỔNG CHI TIẾT ").Append(sessions.Count).Append(" BUỔI (ĐÃ DẠY: ").Append(sessions.Count(x => x.IsCompleted)).Append(" BUỔI)</td>")
            .Append("<td class=\"ctr\">").Append($"{totalHours:0.##}h").Append("</td>")
            .Append("<td class=\"num\">—</td>")
            .Append("<td class=\"num\">").Append(Enc(Money(totalAmount))).Append("</td>")
            .Append("<td class=\"ctr\">Moly LMS</td>");
        body.AppendLine("</tr></tfoot></table></section>");
    }

    private static void AppendAdvanceAndPaymentLedgersSection(StringBuilder body, ApiClient.FinanceTeacherCostItem teacher)
    {
        body.AppendLine("<section class=\"v-section\">");
        body.AppendLine("<h2>IV. Sao kê chi tiết các khoản tạm ứng &amp; lịch sử chuyển lương</h2>");

        if (teacher.Advances is { Count: > 0 })
        {
            body.AppendLine("<h3 class=\"sub-h\">IV.1. Chi tiết tạm ứng lương</h3>");
            body.AppendLine("<table class=\"voucher-tbl\"><thead><tr>");
            body.AppendLine("<th style=\"width:90px\" class=\"ctr\">Ngày ứng</th><th>Diễn giải chứng từ</th><th class=\"num\" style=\"width:115px\">Số tiền ứng</th><th class=\"num\" style=\"width:105px\">Đã hoàn</th><th class=\"num\" style=\"width:110px\">Đã cấn trừ</th><th class=\"num\" style=\"width:110px\">Còn dư</th>");
            body.AppendLine("</tr></thead><tbody>");
            foreach (var adv in teacher.Advances)
            {
                body.Append("<tr>")
                    .Append("<td class=\"ctr mono\">").Append(Enc(FormatDate(ToDisplayTime(adv.IssuedAt)))).Append("</td>")
                    .Append("<td>").Append(Enc(string.IsNullOrWhiteSpace(adv.Description) ? "Tạm ứng thù lao" : adv.Description)).Append("</td>")
                    .Append("<td class=\"num\">").Append(Enc(Money(adv.Amount))).Append("</td>")
                    .Append("<td class=\"num\">").Append(Enc(Money(adv.ReturnedAmount))).Append("</td>")
                    .Append("<td class=\"num\">").Append(Enc(Money(adv.AppliedAmount))).Append("</td>")
                    .Append("<td class=\"num bold\">").Append(Enc(Money(adv.RemainingAmount))).AppendLine("</td></tr>");
            }
            body.AppendLine("</tbody><tfoot><tr>");
            body.Append("<td colspan=\"2\">Tổng tạm ứng</td>")
                .Append("<td class=\"num\">").Append(Enc(Money(teacher.Advances.Sum(x => x.Amount)))).Append("</td>")
                .Append("<td class=\"num\">").Append(Enc(Money(teacher.Advances.Sum(x => x.ReturnedAmount)))).Append("</td>")
                .Append("<td class=\"num\">").Append(Enc(Money(teacher.Advances.Sum(x => x.AppliedAmount)))).Append("</td>")
                .Append("<td class=\"num\">").Append(Enc(Money(teacher.Advances.Sum(x => x.RemainingAmount)))).AppendLine("</td>");
            body.AppendLine("</tr></tfoot></table>");
        }
        else
        {
            body.AppendLine("<p class=\"empty-note\">Không phát sinh khoản tạm ứng nào.</p>");
        }

        if (teacher.Payments is { Count: > 0 })
        {
            body.AppendLine("<h3 class=\"sub-h\" style=\"margin-top:12px\">IV.2. Lịch sử chuyển khoản / chi trả lương đã thực hiện</h3>");
            body.AppendLine("<table class=\"voucher-tbl\"><thead><tr>");
            body.AppendLine("<th style=\"width:90px\" class=\"ctr\">Ngày chi</th><th>Diễn giải thanh toán</th><th class=\"num\" style=\"width:125px\">Tiền chuyển thực</th><th class=\"num\" style=\"width:115px\">Cấn trừ ứng</th><th class=\"num\" style=\"width:125px\">Tổng quyết toán</th>");
            body.AppendLine("</tr></thead><tbody>");
            foreach (var p in teacher.Payments)
            {
                body.Append("<tr>")
                    .Append("<td class=\"ctr mono\">").Append(Enc(FormatDate(ToDisplayTime(p.PaidAt)))).Append("</td>")
                    .Append("<td>").Append(Enc(p.Description)).Append("</td>")
                    .Append("<td class=\"num\">").Append(Enc(Money(p.Amount))).Append("</td>")
                    .Append("<td class=\"num\">").Append(Enc(Money(p.AdvanceAppliedAmount))).Append("</td>")
                    .Append("<td class=\"num bold\">").Append(Enc(Money(p.TotalSettled))).AppendLine("</td></tr>");
            }
            body.AppendLine("</tbody><tfoot><tr>");
            body.Append("<td colspan=\"2\">Tổng đã thanh toán</td>")
                .Append("<td class=\"num\">").Append(Enc(Money(teacher.Payments.Sum(x => x.Amount)))).Append("</td>")
                .Append("<td class=\"num\">").Append(Enc(Money(teacher.Payments.Sum(x => x.AdvanceAppliedAmount)))).Append("</td>")
                .Append("<td class=\"num\">").Append(Enc(Money(teacher.Payments.Sum(x => x.TotalSettled)))).AppendLine("</td>");
            body.AppendLine("</tr></tfoot></table>");
        }

        body.AppendLine("</section>");
    }

    private static string BuildEnterprisePayslipDocument(
        string pageTitle,
        string companyTitle,
        string docCode,
        string periodLabel,
        string statusLabel,
        long? lmsId,
        DateTime reportDate,
        string bodyHtml) => $$"""
<!DOCTYPE html>
<html lang="vi">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<title>{{Enc(pageTitle)}}</title>
<style>
  @page { size: A4; margin: 11mm 12mm; }
  * { box-sizing: border-box; }
  body { margin: 0; padding: 18px; background: #eef2f7; color: #0f172a; font-family: 'Segoe UI', Tahoma, Arial, sans-serif; font-size: 11.8px; line-height: 1.42; -webkit-print-color-adjust: exact; print-color-adjust: exact; }
  .print-bar { max-width: 900px; margin: 0 auto 12px; display: flex; justify-content: space-between; align-items: center; gap: 12px; background: #fff; border: 1px solid #cbd5e1; padding: 9px 14px; }
  .print-hint { font-size: 11.5px; color: #334155; }
  .print-btn { background: #0f172a; color: #fff; border: 1px solid #0f172a; padding: 8px 16px; font-size: 12px; font-weight: 700; cursor: pointer; }
  .print-btn:hover { background: #1e3a8a; border-color: #1e3a8a; }
  .voucher-sheet { max-width: 900px; margin: 0 auto; background: #fff; border: 1.5px solid #0f172a; padding: 22px 26px; box-shadow: 0 6px 20px rgba(15,23,42,.08); }
  .corp-head { display: flex; justify-content: space-between; align-items: flex-start; border-bottom: 2px solid #0f172a; padding-bottom: 10px; margin-bottom: 12px; gap: 16px; }
  .corp-unit { font-size: 12px; font-weight: 800; color: #0f172a; text-transform: uppercase; letter-spacing: .04em; }
  .corp-dept { font-size: 11px; color: #334155; margin-top: 2px; font-weight: 600; }
  .corp-source { font-size: 10.5px; color: #64748b; margin-top: 2px; }
  .voucher-meta { border: 1px solid #cbd5e1; padding: 6px 10px; font-size: 10.8px; min-width: 245px; background: #f8fafc; }
  .voucher-meta div { display: flex; justify-content: space-between; gap: 10px; line-height: 1.5; }
  .voucher-meta .k { color: #475569; }
  .voucher-meta .v { font-weight: 700; color: #0f172a; font-variant-numeric: tabular-nums; }
  .title-block { text-align: center; margin: 10px 0 14px; }
  .title-block h1 { margin: 0; font-size: 16.5px; font-weight: 800; letter-spacing: .04em; color: #0f172a; text-transform: uppercase; }
  .title-sub { font-size: 11.5px; color: #334155; margin-top: 3px; font-weight: 600; }
  .stamp { display: inline-block; margin-left: 8px; padding: 1px 7px; border: 1.2px solid #0f172a; font-size: 10px; font-weight: 800; text-transform: uppercase; letter-spacing: .05em; background: #f8fafc; }
  .v-section { margin-bottom: 14px; }
  .v-section h2 { font-size: 12px; font-weight: 800; text-transform: uppercase; color: #0f172a; margin: 0 0 6px; padding: 4px 8px; background: #f1f5f9; border-left: 3px solid #0f172a; border-bottom: 1px solid #cbd5e1; }
  .sub-h { font-size: 11.2px; font-weight: 700; color: #1e293b; margin: 4px 0; }
  .info-grid { width: 100%; border-collapse: collapse; border: 1px solid #cbd5e1; font-size: 11.3px; }
  .info-grid td { border: 1px solid #cbd5e1; padding: 5px 8px; }
  .info-grid .lbl { width: 17%; background: #f8fafc; color: #475569; font-weight: 600; }
  .info-grid .val { width: 33%; color: #0f172a; }
  .info-grid .strong { font-weight: 800; font-size: 12px; }
  .summary-strip { display: grid; grid-template-columns: repeat(4, 1fr); border: 1.2px solid #0f172a; margin-bottom: 8px; }
  .sum-cell { padding: 8px 10px; border-right: 1px solid #cbd5e1; background: #fff; }
  .sum-cell:last-child { border-right: none; }
  .sum-cell.primary { background: #f8fafc; }
  .sum-lbl { font-size: 9.8px; text-transform: uppercase; font-weight: 700; color: #475569; }
  .sum-val { font-size: 14.5px; font-weight: 800; margin: 3px 0 2px; font-variant-numeric: tabular-nums; }
  .sum-sub { font-size: 10px; color: #64748b; }
  .words-box { border: 1px dashed #94a3b8; background: #f8fafc; padding: 6px 10px; font-size: 11.5px; margin-bottom: 14px; color: #0f172a; }
  .words-box span { font-style: italic; font-weight: 600; }
  .voucher-tbl { width: 100%; border-collapse: collapse; border: 1px solid #94a3b8; font-size: 11px; }
  .voucher-tbl.compact th, .voucher-tbl.compact td { padding: 4.5px 6px; font-size: 10.6px; }
  .voucher-tbl th, .voucher-tbl td { border: 1px solid #cbd5e1; padding: 5.5px 7px; text-align: left; vertical-align: middle; }
  .voucher-tbl thead th { background: #0f172a; color: #fff; font-weight: 700; font-size: 10.3px; text-transform: uppercase; letter-spacing: .02em; border-color: #0f172a; }
  .voucher-tbl tfoot td { background: #f1f5f9; font-weight: 800; border-top: 1.5px solid #0f172a; color: #0f172a; }
  .voucher-tbl .desc { color: #475569; font-size: 10.6px; }
  .voucher-tbl .row-indent td { background: #fcfdff; color: #475569; }
  .voucher-tbl .row-subtotal td { background: #f8fafc; border-top: 1px solid #64748b; }
  .voucher-tbl .row-grand td { background: #eff6ff; border-top: 1.5px solid #0f172a; border-bottom: 1.5px solid #0f172a; font-size: 11.8px; }
  .voucher-tbl .row-outside td { color: #64748b; background: #fafafa; }
  .tag-out { font-size: 9.5px; font-weight: 700; color: #b45309; }
  .ctr { text-align: center !important; }
  .num { text-align: right !important; font-variant-numeric: tabular-nums; white-space: nowrap; }
  .mono { font-variant-numeric: tabular-nums; }
  .bold { font-weight: 700; }
  .muted { color: #64748b; }
  .v-pos { color: #047857; }
  .v-neg, .pay-due { color: #b91c1c; }
  .pay-clear { color: #047857; }
  .v-warn { color: #b45309; }
  .v-neutral { color: #0f172a; }
  .empty-note { border: 1px dashed #cbd5e1; padding: 8px 10px; color: #64748b; font-style: italic; text-align: center; margin: 0; }
  .sig-date { text-align: right; font-style: italic; font-size: 11px; color: #334155; margin: 16px 8px 6px 0; }
  .signatures { display: grid; grid-template-columns: repeat(3, 1fr); gap: 14px; text-align: center; page-break-inside: avoid; break-inside: avoid; }
  .sig-box { padding-top: 4px; }
  .sig-title { font-weight: 800; font-size: 11.2px; text-transform: uppercase; color: #0f172a; }
  .sig-note { font-size: 10.5px; color: #64748b; font-style: italic; margin-top: 2px; }
  .sig-space { height: 58px; }
  .footer-note { margin-top: 8px; border-top: 1px solid #cbd5e1; padding-top: 6px; font-size: 10px; color: #64748b; display: flex; justify-content: space-between; }
  @media print {
    body { background: #fff; padding: 0; }
    .print-bar { display: none !important; }
    .voucher-sheet { border: 1px solid #0f172a; box-shadow: none; max-width: none; padding: 14px 16px; }
    thead { display: table-header-group; }
    tr, .summary-strip, .info-grid { page-break-inside: avoid; break-inside: avoid; }
  }
</style>
</head>
<body>
<div class="print-bar">
  <span class="print-hint">Chứng từ lương doanh nghiệp chuẩn A4 · Bấm <strong>In / Lưu PDF</strong> để xuất file PDF ký duyệt.</span>
  <button type="button" class="print-btn" onclick="window.print()">In / Lưu PDF (Ctrl+P)</button>
</div>
<main class="voucher-sheet">
  <header class="corp-head">
    <div>
      <div class="corp-unit">{{Enc(companyTitle)}}</div>
      <div class="corp-dept">PHÒNG TÀI CHÍNH – KẾ TOÁN &amp; ĐIỀU PHỐI ĐÀO TẠO</div>
      <div class="corp-source">Chứng từ đối soát từ Sổ Quỹ Nội Bộ &amp; Moly Course LMS</div>
    </div>
    <div class="voucher-meta">
      <div><span class="k">Mẫu chứng từ:</span><span class="v">PL-GV/MOLY</span></div>
      <div><span class="k">Số phiếu:</span><span class="v">{{Enc(docCode)}}</span></div>
      <div><span class="k">Ngày lập:</span><span class="v">{{Enc(FormatDateTime(reportDate))}}</span></div>
      <div><span class="k">Mã LMS:</span><span class="v">{{(lmsId.HasValue ? $"#{lmsId.Value}" : "—")}}</span></div>
    </div>
  </header>
  <section class="title-block">
    <h1>Phiếu thanh toán lương &amp; đối soát công giảng dạy</h1>
    <div class="title-sub">Kỳ đối soát: {{Enc(periodLabel)}} <span class="stamp">{{Enc(statusLabel)}}</span></div>
  </section>
  {{bodyHtml}}
  <div class="sig-date">Ngày {{reportDate.Day:D2}} tháng {{reportDate.Month:D2}} năm {{reportDate.Year}}</div>
  <section class="signatures">
    <div class="sig-box"><div class="sig-title">Giáo viên xác nhận</div><div class="sig-note">(Ký, ghi rõ họ tên)</div><div class="sig-space"></div></div>
    <div class="sig-box"><div class="sig-title">Kế toán thanh toán</div><div class="sig-note">(Ký, ghi rõ họ tên)</div><div class="sig-space"></div></div>
    <div class="sig-box"><div class="sig-title">Giám đốc duyệt</div><div class="sig-note">(Ký, đóng dấu)</div><div class="sig-space"></div></div>
  </section>
  <footer class="footer-note">
    <span>Hệ thống quản trị nội bộ MOLY · Chứng từ kiểm soát nội bộ</span>
    <span>Số phiếu: {{Enc(docCode)}}</span>
  </footer>
</main>
</body>
</html>
""";

    public static string BuildTeacherPayoutVoucherHtml(
        ApiClient.FinanceTeacherPayoutHistoryItem payout,
        IReadOnlyList<ApiClient.FinanceMolyTeacherSessionItem>? sessionDetails = null,
        string? companyTitle = null)
    {
        ArgumentNullException.ThrowIfNull(payout);
        var company = string.IsNullOrWhiteSpace(companyTitle) ? DefaultCompanyTitle : companyTitle.Trim();
        var paidLocal = payout.LocalPaidAt;
        var sessions = (sessionDetails ?? [])
            .Where(x => x.EmployeeId == payout.EmployeeId || (payout.TeacherLmsId.HasValue && x.TeacherLmsId == payout.TeacherLmsId.Value))
            .OrderBy(x => x.StartTime)
            .ToList();

        var bankName = string.IsNullOrWhiteSpace(payout.BankName) ? "Chưa cập nhật" : payout.BankName!;
        var accountInfo = !string.IsNullOrWhiteSpace(payout.BankAccountNumber)
            ? (string.IsNullOrWhiteSpace(payout.BankAccountHolder)
                ? payout.BankAccountNumber!
                : $"{payout.BankAccountNumber} ({payout.BankAccountHolder})")
            : "Chưa cập nhật";
        var idCode = string.Join(" · ", new[]
        {
            string.IsNullOrWhiteSpace(payout.EmployeeCode) ? null : payout.EmployeeCode,
            payout.TeacherLmsId.HasValue ? $"LMS #{payout.TeacherLmsId.Value}" : null
        }.Where(x => !string.IsNullOrWhiteSpace(x)));
        if (string.IsNullOrWhiteSpace(idCode)) idCode = "—";

        var body = new StringBuilder();
        body.AppendLine("<section class=\"v-section\"><table class=\"info-grid\"><tbody>");
        body.Append("<tr><td class=\"lbl\">Giáo viên nhận lương</td><td class=\"val strong\">").Append(Enc(payout.TeacherName))
            .Append("</td><td class=\"lbl\">Mã chứng từ / NV</td><td class=\"val mono\">").Append(Enc($"{payout.ReceiptCode} ({idCode})")).AppendLine("</td></tr>");
        body.Append("<tr><td class=\"lbl\">Ngân hàng thụ hưởng</td><td class=\"val\">").Append(Enc(bankName))
            .Append("</td><td class=\"lbl\">Số tài khoản</td><td class=\"val mono\">").Append(Enc(accountInfo)).AppendLine("</td></tr>");
        body.Append("<tr><td class=\"lbl\">Phương thức / Mã GD</td><td class=\"val\">").Append(Enc(payout.MethodAndRefDisplay))
            .Append("</td><td class=\"lbl\">Ngày chuyển / Người chi</td><td class=\"val\">").Append(Enc($"{payout.PaidAtDisplay} · {payout.ActorDisplay}")).AppendLine("</td></tr>");
        body.Append("<tr><td class=\"lbl\">Kỳ quyết toán</td><td class=\"val\">").Append(Enc(payout.PeriodLabel))
            .Append("</td><td class=\"lbl\">Đồng bộ CSCA Course</td><td class=\"val\">").Append(Enc(payout.LmsSyncStatusDisplay)).AppendLine("</td></tr>");
        body.AppendLine("</tbody></table></section>");

        body.AppendLine("<section class=\"summary-strip\">");
        AppendSummaryCell(body, "(1) Tổng lương ròng", Money(payout.NetPayableAmount), $"Buổi dạy {Money(payout.GrossEarnedAmount)} + Thưởng {Money(payout.BonusAmount)} − KT {Money(payout.DeductionAmount)}", "v-neutral");
        AppendSummaryCell(body, "(2) Đã trả trước đợt này", Money(payout.SettledBeforeThis), "Lũy kế trước giao dịch này", "v-neutral");
        AppendSummaryCell(body, "(3) Thực chuyển đợt này", Money(payout.CashAmount), $"Cấn ứng đợt này: {Money(payout.AdvanceAppliedAmount)}", "v-pos", isPrimary: true);
        AppendSummaryCell(body, "(4) Còn nợ sau đợt này", Money(payout.RemainingAfterThis), payout.IsFullyCleared ? "Đã thanh toán sạch công nợ" : "Còn nợ chuyển đợt tiếp theo", payout.IsFullyCleared ? "pay-clear" : "pay-due");
        body.AppendLine("</section>");

        body.Append("<div class=\"words-box\"><strong>Số tiền mặt thực chuyển (bằng chữ):</strong> <span>")
            .Append(Enc(VietnameseNumberToWords.ToVndWords(payout.CashAmount)))
            .AppendLine("</span></div>");

        body.AppendLine("<section class=\"v-section\"><h2>I. Chi tiết hạch toán đợt chuyển lương</h2>");
        body.AppendLine("<table class=\"ledger\"><thead><tr><th class=\"c\" style=\"width:36px\">STT</th><th>Khoản mục</th><th class=\"r\" style=\"width:170px\">Số tiền (VNĐ)</th></tr></thead><tbody>");
        AppendBreakdownRow(body, "1", "Công buổi đã dạy (theo đối soát Moly LMS)", Money(payout.GrossEarnedAmount), "r");
        AppendBreakdownRow(body, "2", "Tiền thưởng / phụ cấp", $"+{Money(payout.BonusAmount)}", "r v-pos");
        AppendBreakdownRow(body, "3", "Tiền khấu trừ / phạt", $"-{Money(payout.DeductionAmount)}", "r v-neg");
        AppendBreakdownRow(body, "4", "Tổng lương thực lĩnh ròng (1 + 2 − 3)", Money(payout.NetPayableAmount), "r bold");
        AppendBreakdownRow(body, "5", "Đã chi trả / cấn ứng các đợt trước", Money(payout.SettledBeforeThis), "r");
        AppendBreakdownRow(body, "6", "Cấn trừ thêm tạm ứng trong đợt này", Money(payout.AdvanceAppliedAmount), "r v-warn");
        AppendBreakdownRow(body, "7", "Tiền mặt thực chuyển đợt này", Money(payout.CashAmount), "r bold v-pos");
        AppendBreakdownRow(body, "8", "Số dư công nợ còn phải chuyển sau đợt này", Money(payout.RemainingAfterThis), payout.IsFullyCleared ? "r bold pay-clear" : "r bold pay-due");
        body.AppendLine("</tbody></table>");

        if (!string.IsNullOrWhiteSpace(payout.Description))
        {
            body.Append("<p style=\"margin:8px 0 0;font-size:11.5px;\"><strong>Nội dung chuyển khoản / ghi chú:</strong> ")
                .Append(Enc(payout.Description)).AppendLine("</p>");
        }
        body.AppendLine("</section>");

        if (payout.HasProof)
        {
            var isPdf = payout.ProofUrl!.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(payout.ProofFileName) && payout.ProofFileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase));
            body.AppendLine("<section class=\"v-section\"><h2>II. Chứng từ ủy nhiệm chi / ảnh chuyển khoản</h2>");
            if (isPdf)
            {
                body.Append("<p style=\"font-size:11.5px;\">Tệp PDF chứng từ: <a href=\"")
                    .Append(Enc(payout.ProofUrl!)).Append("\" target=\"_blank\" rel=\"noopener\">")
                    .Append(Enc(payout.ProofFileName ?? payout.ProofUrl!)).AppendLine("</a></p>");
            }
            else
            {
                body.Append("<div style=\"border:1px solid #cbd5e1;border-radius:8px;padding:10px;text-align:center;background:#f8fafc;\">")
                    .Append("<img src=\"").Append(Enc(payout.ProofUrl!)).Append("\" alt=\"Chứng từ chuyển khoản\" style=\"max-width:100%;max-height:420px;object-fit:contain;border-radius:4px;\" />")
                    .Append("<div style=\"margin-top:6px;font-size:10.5px;color:#475569;\">Tệp: ").Append(Enc(payout.ProofFileName ?? "Chứng từ Cloudinary")).AppendLine("</div></div>");
            }
            body.AppendLine("</section>");
        }

        if (sessions.Count > 0)
        {
            AppendClassBreakdownSection(body, sessions);
        }

        return BuildEnterprisePayslipDocument(
            pageTitle: $"Phiếu chuyển lương {payout.ReceiptCode} - {payout.TeacherName}",
            companyTitle: company,
            docCode: payout.ReceiptCode,
            periodLabel: payout.PeriodLabel,
            statusLabel: payout.StatusLabel,
            lmsId: payout.TeacherLmsId,
            reportDate: paidLocal,
            bodyHtml: body.ToString());
    }

    private static void AppendBreakdownRow(StringBuilder body, string stt, string label, string value, string valueClass)
    {
        body.Append("<tr><td class=\"c\">").Append(Enc(stt))
            .Append("</td><td>").Append(Enc(label))
            .Append("</td><td class=\"").Append(valueClass).Append("\">").Append(Enc(value)).AppendLine("</td></tr>");
    }
}
