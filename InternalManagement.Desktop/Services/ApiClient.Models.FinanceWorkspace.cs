using System;
using System.Globalization;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient
{
    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");

    private static string FormatVnd(decimal amount) => string.Format(ViCulture, "{0:N0} đ", amount);

    public sealed record FinanceWorkspaceReportItem(
        DateTime From,
        DateTime To,
        decimal CurrentCash,
        decimal StudentDebt,
        decimal TeacherPayable,
        decimal ForecastClosingCash,
        IReadOnlyList<FinanceMonthlyRowItem> Months,
        IReadOnlyList<FinanceReceivableItem> Receivables,
        IReadOnlyList<FinanceTeacherCostItem> TeacherCosts,
        IReadOnlyList<FinancePlanItem> PlannedMovements,
        IReadOnlyList<FinanceCashMovementItem>? CashMovements = null)
    {
        public DateTime AsOf { get; init; }
        public IReadOnlyList<string> Warnings { get; init; } = [];
        public bool CurrentCashIsReconciled { get; init; }
        public IReadOnlyList<FinanceMolyTeacherSessionItem> TeacherSessionDetails { get; init; } = [];
        public IReadOnlyList<FinanceMolyTeacherSessionItem> CancelledTeacherSessions { get; init; } = [];
        public IReadOnlyList<TeacherSettlementLink> TeacherSettlementLinks { get; init; } = [];
        public IReadOnlyList<FinanceTeacherPayoutHistoryItem> TeacherPaymentHistories { get; init; } = [];

        public decimal PeriodTotalInflow => Months.Sum(x => x.TotalInflow);
        public decimal PeriodActualInflow => Months.Sum(x => x.ActualInflow);
        public decimal PeriodForecastInflow => Months.Sum(x => x.ForecastInflow);
        public decimal PeriodTotalOutflow => Months.Sum(x => x.TotalOutflow);
        public decimal PeriodActualOutflow => Months.Sum(x => x.ActualOutflow);
        public decimal PeriodForecastOutflow => Months.Sum(x => x.ForecastOutflow);
        public decimal PeriodNetProfit => PeriodTotalInflow - PeriodTotalOutflow;
        public decimal PeriodProfitMarginPercent => PeriodTotalInflow > 0
            ? Math.Round(PeriodNetProfit / PeriodTotalInflow * 100m, 1)
            : 0m;
        public decimal TotalTeacherAdvancesOpen => TeacherCosts.Sum(x => x.RemainingAdvance);
        public decimal TotalTeacherSettled => TeacherCosts.Sum(x => x.SettledAmount);
        public decimal TotalTeacherEarned => TeacherCosts.Sum(x => x.EarnedAmount);
    }

    public sealed record FinanceMonthlyRowItem(
        DateTime Month,
        string Kind,
        decimal OpeningCash,
        decimal TotalInflow,
        decimal TotalOutflow,
        decimal StudentCollections,
        decimal TeacherPayments,
        decimal PlannedIncome,
        decimal PlannedExpense,
        decimal ClosingCash)
    {
        public string MonthLabel => Month.ToString("MM/yyyy");
        public string KindLabel => Kind.ToLowerInvariant() switch { "forecast" => "Dự báo", "mixed" => "Thực tế + dự báo", _ => "Thực tế" };
        public decimal ActualInflow { get; init; }
        public decimal ActualOutflow { get; init; }
        public decimal ForecastInflow { get; init; }
        public decimal ForecastOutflow { get; init; }
        public decimal NetProfit => TotalInflow - TotalOutflow;
        public string NetProfitDisplay => NetProfit >= 0 ? $"+{NetProfit:N0} đ" : $"{NetProfit:N0} đ";
        public bool IsProfitable => NetProfit >= 0;
    }

    public sealed record FinanceReceivableItem(
        Guid Id,
        Guid StudentId,
        Guid ClassId,
        string StudentName,
        string? ClassName,
        decimal PayableAmount,
        decimal PaidAmount,
        decimal RefundedAmount,
        decimal OutstandingAmount,
        DateTime? DueDate,
        string Status,
        string StatusLabel)
    {
        public DateTime? LocalDueDate => DueDate?.AddHours(7);
        public decimal OverpaidAmount => Math.Max(0, PaidAmount - PayableAmount);
        public string CollectionAlert => Status == "Cancelled" ? "" : OverpaidAmount > 0
            ? $"Thu thừa {OverpaidAmount:N0} đ"
            : OutstandingAmount > 0 && LocalDueDate < DateTime.UtcNow.AddHours(7).Date ? "Quá hạn" : "";
    }

    public sealed record FinanceTeacherCostItem(
        Guid EmployeeId,
        string TeacherName,
        decimal EarnedAmount,
        decimal ProjectedAmount,
        decimal SettledAmount,
        decimal AdvancesIssued,
        decimal AdvancesReturned,
        decimal RemainingAdvance,
        decimal UnpaidEarned,
        IReadOnlyList<FinanceTeacherAdvanceItem>? Advances = null,
        decimal AdvancesApplied = 0)
    {
        public decimal GrossEarnedAmount { get; init; } = EarnedAmount;
        public decimal FutureProjectedAmount { get; init; } = ProjectedAmount;
        public decimal BonusAmount { get; init; }
        public decimal DeductionAmount { get; init; }
        public string PaymentStatus { get; init; } = "pending";
        public string? PaymentNotes { get; init; }
        public DateTime? PaidAt { get; init; }
        public string? ProofUrl { get; init; }
        public string? ProofFileName { get; init; }
        public Guid? LatestPaymentId { get; init; }
        public long? TeacherLmsId { get; init; }
        public decimal? HourlyRate { get; init; }
        public bool? SalaryVisibleToTeacher { get; init; }
        public string? SettlementNotes { get; init; }
        public string? EmployeeCode { get; init; }
        public string? TeacherUsername { get; init; }
        public string? Email { get; init; }
        public string? Phone { get; init; }
        public string? Position { get; init; }
        public string? BankName { get; init; }
        public string? BankAccountNumber { get; init; }
        public string? BankAccountHolder { get; init; }
        public int CompletedSessionCount { get; init; }
        public int TotalSessionCount { get; init; }
        public decimal CompletedHours { get; init; }
        public decimal ProjectedTotalHours { get; init; }
        public int PeriodSessionCount { get; init; }
        public int PeriodCompletedSessionCount { get; init; }
        public decimal PeriodCompletedHours { get; init; }
        public decimal PeriodEarnedAmount { get; init; }
        public decimal PeriodProjectedAmount { get; init; }
        public bool HasManualSessions { get; init; }
        public bool HasLmsSessions { get; init; }
        public IReadOnlyList<FinanceTeacherPaymentHistoryItem>? Payments { get; init; }

        public bool IsManualOnly => !HasLmsSessions && (TeacherLmsId is null or <= 0);
        public string SourceTagDisplay => HasLmsSessions && HasManualSessions
            ? "LMS + Thủ công"
            : IsManualOnly
                ? "Thủ công"
                : "LMS";

        public decimal TotalNetProjection => EarnedAmount + FutureProjectedAmount;
        public string SessionsSummaryDisplay => TotalSessionCount == 0
            ? "—"
            : $"{CompletedSessionCount}/{TotalSessionCount} buổi · {CompletedHours:0.##}h";
        public string PeriodSummaryDisplay => PeriodSessionCount == 0
            ? "—"
            : $"{FormatVnd(PeriodEarnedAmount)} ({PeriodCompletedSessionCount}b)";
        public string DisplayStatusLabel
        {
            get
            {
                var normalized = PaymentStatus.ToLowerInvariant();
                if (normalized == "hold")
                    return "Tạm giữ";
                if (UnpaidEarned > 0 && SettledAmount > 0)
                    return "Trả 1 phần (còn nợ)";
                if (UnpaidEarned > 0)
                    return normalized == "processing" ? "Đang xử lý" : "Chờ chuyển lương";
                if (RemainingAdvance > 0 && EarnedAmount == 0)
                    return "Giữ tạm ứng";
                if (EarnedAmount == 0 && FutureProjectedAmount > 0)
                    return "Có lịch sắp tới";
                if (EarnedAmount == 0 && SettledAmount == 0)
                    return "Chưa phát sinh";
                return "Đã quyết toán đủ";
            }
        }
        public string PaymentStatusLabel => PaymentStatus.ToLowerInvariant() switch
        {
            "processing" => "Đang xử lý",
            "partial" => "Thanh toán 1 phần",
            "paid" => "Đã thanh toán",
            "hold" => "Tạm giữ",
            _ => "Chờ thanh toán"
        };
    }

    public sealed record FinanceTeacherPaymentHistoryItem(
        Guid Id,
        decimal Amount,
        decimal AdvanceAppliedAmount,
        DateTime PaidAt,
        string Description)
    {
        public string? ReceiptCode { get; init; }
        public string? PeriodLabel { get; init; }
        public string PaymentMethod { get; init; } = "BankTransfer";
        public string? TransferReference { get; init; }
        public decimal RemainingAfterThis { get; init; }
        public string SettlementStatusAfter { get; init; } = "paid";
        public Guid? ProofDocumentId { get; init; }
        public string? ProofUrl { get; init; }
        public string? ProofFileName { get; init; }
        public string LmsSyncStatus { get; init; } = "NotLinked";
        public string? LmsSyncError { get; init; }
        public DateTime? LmsSyncedAt { get; init; }
        public DateTime LocalPaidAt => PaidAt.AddHours(7);
        public decimal TotalSettled => Amount + AdvanceAppliedAmount;
    }

    public sealed record FinanceTeacherPayoutHistoryItem(
        Guid Id,
        string ReceiptCode,
        Guid EmployeeId,
        string TeacherName,
        string? EmployeeCode,
        string? Email,
        string? Phone,
        string? BankName,
        string? BankAccountNumber,
        string? BankAccountHolder,
        long? TeacherLmsId,
        string PeriodLabel,
        decimal GrossEarnedAmount,
        decimal BonusAmount,
        decimal DeductionAmount,
        decimal NetPayableAmount,
        decimal SettledBeforeThis,
        decimal CashAmount,
        decimal AdvanceAppliedAmount,
        decimal RemainingAfterThis,
        string SettlementStatusAfter,
        string PaymentMethod,
        string? TransferReference,
        DateTime PaidAt,
        string Description,
        Guid? ProofDocumentId,
        string? ProofUrl,
        string? ProofFileName,
        string LmsSyncStatus,
        string? LmsSyncError,
        DateTime? LmsSyncedAt,
        string? CreatedBy)
    {
        public DateTime LocalPaidAt => PaidAt.AddHours(7);
        public string PaidAtDisplay => LocalPaidAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        public bool IsAdvance => string.Equals(PaymentMethod, "Advance", StringComparison.OrdinalIgnoreCase)
            || string.Equals(SettlementStatusAfter, "advance", StringComparison.OrdinalIgnoreCase);
        public decimal TotalSettledThisTime => IsAdvance ? CashAmount : CashAmount + AdvanceAppliedAmount;
        public bool HasProof => !string.IsNullOrWhiteSpace(ProofUrl);
        public bool IsFullyCleared => !IsAdvance && (RemainingAfterThis <= 0 || string.Equals(SettlementStatusAfter, "paid", StringComparison.OrdinalIgnoreCase));
        public string PayoutTypeLabel => IsAdvance
            ? "Tạm ứng"
            : CashAmount == 0m && AdvanceAppliedAmount > 0m
                ? "Cấn trừ ứng"
                : "Chuyển lương";
        public string PayoutBreakdownDisplay
        {
            get
            {
                if (IsAdvance)
                {
                    return AdvanceAppliedAmount > 0m
                        ? $"Tạm ứng (đã cấn {AdvanceAppliedAmount:N0}đ · dư {RemainingAfterThis:N0}đ)"
                        : $"Tạm ứng trước khóa dạy (chưa cấn trừ)";
                }
                var parts = new List<string>();
                if (GrossEarnedAmount > 0m) parts.Add($"Lương dạy {GrossEarnedAmount:N0}đ");
                if (BonusAmount > 0m) parts.Add($"+ Thưởng {BonusAmount:N0}đ");
                if (DeductionAmount > 0m) parts.Add($"− Khấu trừ {DeductionAmount:N0}đ");
                if (AdvanceAppliedAmount > 0m) parts.Add($"− Cấn ứng {AdvanceAppliedAmount:N0}đ");
                return parts.Count > 0 ? string.Join(" ", parts) : (Description ?? "Chuyển lương");
            }
        }
        public string StatusLabel => IsAdvance
            ? (RemainingAfterThis <= 0m ? "Đã cấn/hoàn hết" : $"Ứng còn dư {RemainingAfterThis:N0}đ")
            : (IsFullyCleared ? "Trả đủ (sạch nợ)" : "Trả 1 phần (còn nợ)");
        public string PaymentMethodLabel => (PaymentMethod ?? string.Empty).ToLowerInvariant() switch
        {
            "advance" => "Tạm ứng trước",
            "cash" => "Tiền mặt",
            "advanceoffset" => "Cấn trừ ứng",
            _ => "Chuyển khoản"
        };
        public string MethodAndRefDisplay => string.IsNullOrWhiteSpace(TransferReference)
            ? PaymentMethodLabel
            : $"{PaymentMethodLabel} · {TransferReference}";
        public string BankSummaryDisplay => !string.IsNullOrWhiteSpace(BankAccountNumber)
            ? $"{BankName ?? "NH"} · {BankAccountNumber}"
            : (BankName ?? "—");
        public string ProofStatusDisplay => IsAdvance
            ? "Phiếu tạm ứng"
            : HasProof
                ? (string.IsNullOrWhiteSpace(ProofFileName) ? "✓ Có ảnh bill" : $"✓ {ProofFileName}")
                : "Chưa up bill";
        public string LmsSyncStatusDisplay => (LmsSyncStatus ?? string.Empty).ToLowerInvariant() switch
        {
            "synced" => "✓ Đã đồng bộ",
            "failed" => "⚠ Lỗi đồng bộ",
            "pending" => "Chờ đồng bộ",
            "notapplicable" => "Nội bộ (tạm ứng)",
            _ => "Chưa gắn LMS"
        };
        public string ActorDisplay => string.IsNullOrWhiteSpace(CreatedBy) ? "Hệ thống" : CreatedBy!;
    }

    public sealed record FinanceTeacherPaymentProofItem(
        Guid PaymentId,
        Guid DocumentId,
        string FileName,
        string ContentType,
        long FileSizeBytes,
        string ProofUrl,
        string LmsSyncStatus,
        string? LmsSyncError);

    public sealed record FinanceMolyTeacherSessionItem(
        Guid SnapshotId,
        Guid? EmployeeId,
        long TeacherLmsId,
        string TeacherName,
        string? TeacherUsername,
        string? CourseTitle,
        string ClassSourceId,
        long ClassLmsId,
        string ClassTitle,
        string TeachingRole,
        string SessionSourceId,
        long SessionLmsId,
        string? SessionTitle,
        DateTime StartTime,
        DateTime EndTime,
        string Status,
        bool IsCompleted,
        decimal DurationHours,
        decimal EffectiveHourlyRate,
        decimal AccruedAmount,
        decimal? ProjectedAmount,
        decimal BonusAmount,
        decimal DeductionAmount,
        string PaymentStatus,
        DateTime? PaidAt,
        DateTime SyncedAt,
        int? ActualDurationMinutes = null,
        bool? AttendanceRequired = null,
        DateTime? CheckInAt = null,
        string? CheckInStatus = null,
        int? LateMinutes = null,
        DateTime? CheckOutAt = null,
        string? CheckOutStatus = null,
        int? EarlyLeaveMinutes = null,
        bool? PayrollEligible = null,
        string? AdminOverrideStatus = null,
        string? AdminOverrideNote = null,
        bool IsPayable = true,
        decimal? CustomAmount = null,
        string? SessionOverrideNote = null,
        decimal AllocatedAmount = 0)
    {
        public decimal EffectiveSettledAmount => Math.Min(
            AccruedAmount,
            Math.Max(IsSettled ? AccruedAmount : 0m, AllocatedAmount));
        public decimal UnpaidSessionAmount => Math.Max(0m, AccruedAmount - EffectiveSettledAmount);
        public DateTime LocalStartTime => StartTime.AddHours(7);
        public DateTime LocalEndTime => EndTime.AddHours(7);
        public DateTime? LocalCheckInAt => CheckInAt?.AddHours(7);
        public DateTime? LocalCheckOutAt => CheckOutAt?.AddHours(7);
        public string TeachingDateDisplay => LocalStartTime.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        public string ScheduleTimeDisplay => $"{LocalStartTime:HH:mm}–{LocalEndTime:HH:mm}";
        public string ClassAndSessionDisplay => string.IsNullOrWhiteSpace(SessionTitle)
            ? ClassTitle
            : $"{ClassTitle} · {SessionTitle}";
        public string TeacherDisplay => EmployeeId.HasValue
            ? TeacherName
            : $"{TeacherName} (chưa ghép NV)";
        public string RoleLabel => TeachingRole.ToLowerInvariant() switch
        {
            "assistant" or "ta" => "Trợ giảng",
            "substitute" => "Dạy thay",
            _ => "Giảng viên"
        };
        public string DurationDisplay => ActualDurationMinutes is > 0
            ? $"{DurationHours:0.##}h (TT {ActualDurationMinutes}p)"
            : $"{DurationHours:0.##} giờ";
        public string AttendanceTimeDisplay
        {
            get
            {
                if (LocalCheckInAt.HasValue && LocalCheckOutAt.HasValue)
                    return $"{LocalCheckInAt:HH:mm}–{LocalCheckOutAt:HH:mm}";
                if (LocalCheckInAt.HasValue)
                    return $"{LocalCheckInAt:HH:mm}–(chưa ra)";
                if (AttendanceRequired == false)
                    return "Không bắt buộc";
                return IsCompleted ? "Chưa có log" : "—";
            }
        }
        public bool IsManualSession =>
            !string.IsNullOrWhiteSpace(SessionSourceId) &&
            SessionSourceId.StartsWith("manual:", StringComparison.OrdinalIgnoreCase);
        public string AttendanceStatusDisplay
        {
            get
            {
                if (IsManualSession)
                    return "Nhập thủ công";
                if (!string.IsNullOrWhiteSpace(AdminOverrideStatus))
                {
                    return AdminOverrideStatus.ToLowerInvariant() switch
                    {
                        "approved" => "Admin duyệt",
                        "excused" => "Miễn chấm công",
                        "rejected" => "Không duyệt công",
                        _ => AdminOverrideStatus
                    };
                }
                if (LateMinutes is > 0 && EarlyLeaveMinutes is > 0)
                    return $"Trễ {LateMinutes}p · Sớm {EarlyLeaveMinutes}p";
                if (LateMinutes is > 0)
                    return $"Đi trễ {LateMinutes}p";
                if (EarlyLeaveMinutes is > 0)
                    return $"Về sớm {EarlyLeaveMinutes}p";
                if (LocalCheckInAt.HasValue && LocalCheckOutAt.HasValue)
                    return "Đúng giờ";
                if (LocalCheckInAt.HasValue)
                    return "Đã chấm vào";
                if (!IsCompleted)
                    return "Chưa diễn ra";
                if (AttendanceRequired == false)
                    return "Đủ công";
                return "Chưa đối soát";
            }
        }
        public decimal EffectiveAmount => !IsPayable
            ? 0m
            : (IsCompleted || AccruedAmount > 0 ? AccruedAmount : (ProjectedAmount ?? 0m));
        public string EffectiveAmountDisplay => FormatVnd(EffectiveAmount);
        public bool IsSettled => PaidAt.HasValue
            || string.Equals(PaymentStatus, "paid", StringComparison.OrdinalIgnoreCase)
            || string.Equals(PaymentStatus, "settled", StringComparison.OrdinalIgnoreCase);
        public string SessionStatusDisplay
        {
            get
            {
                if (!IsPayable) return "Không tính công";
                if (!IsCompleted) return "Dự kiến";
                if (PayrollEligible == false && !CustomAmount.HasValue && string.IsNullOrWhiteSpace(SessionOverrideNote)) return "Không tính công";
                return IsSettled ? "Đã quyết toán" : "Đã dạy (chờ trả)";
            }
        }
    }

    public sealed record UpdateTeacherClassRatePayload(long ClassLmsId, decimal? HourlyRateOverride);

    public sealed record UpdateTeacherSessionSalaryPayload(
        Guid? SnapshotId,
        long SessionLmsId,
        decimal? DurationHours = null,
        decimal? HourlyRateOverride = null,
        decimal? CustomAmount = null,
        bool? IsPayable = null,
        bool? IsCompletedOverride = null,
        string? Note = null,
        bool Reset = false,
        DateTime? StartTimeUtc = null,
        DateTime? EndTimeUtc = null,
        bool Delete = false,
        string? ClassTitle = null,
        string? SessionTitle = null,
        string? TeachingRole = null);

    public sealed record AddTeacherManualSessionPayload(
        long ClassLmsId,
        string ClassTitle,
        string? CourseTitle,
        string SessionTitle,
        string TeachingRole,
        DateTime StartTimeUtc,
        DateTime EndTimeUtc,
        decimal DurationHours,
        decimal HourlyRate,
        decimal? CustomAmount = null,
        bool IsPayable = true,
        string? Note = null);

    public sealed record CreateTeacherPayrollPayload(
        Guid EmployeeId,
        decimal? TeacherHourlyRate = null,
        bool? SalaryVisibleToTeacher = null,
        decimal BonusAmount = 0m,
        decimal DeductionAmount = 0m,
        string? SettlementNotes = null,
        IReadOnlyList<AddTeacherManualSessionPayload>? InitialSessions = null);

    public sealed record DeleteTeacherPayrollResultItem(
        Guid EmployeeId,
        string TeacherName,
        int RemovedManualSessions,
        bool RemovedPayrollSheet,
        string Message);

    public sealed record UpdateTeacherPayrollFullPayload(
        decimal? TeacherHourlyRate = null,
        bool? SalaryVisibleToTeacher = null,
        decimal? BonusAmount = null,
        decimal? DeductionAmount = null,
        string? PaymentStatus = null,
        string? SettlementNotes = null,
        IReadOnlyList<UpdateTeacherClassRatePayload>? ClassOverrides = null,
        IReadOnlyList<UpdateTeacherSessionSalaryPayload>? SessionOverrides = null,
        IReadOnlyList<AddTeacherManualSessionPayload>? AddedSessions = null);

    public sealed record TeacherPayrollFullEditResultItem(
        FinanceTeacherCostItem Teacher,
        bool SyncedToLms,
        string? LmsSyncWarning = null);

    public sealed record FinanceTeacherAdvanceItem(Guid Id, decimal Amount, decimal ReturnedAmount, decimal AppliedAmount, decimal RemainingAmount, DateTime IssuedAt, string Description)
    {
        public DateTime LocalIssuedAt => IssuedAt.AddHours(7);
    }

    public sealed record FinancePlanItem(
        Guid Id,
        DateTime PlannedDate,
        string Type,
        string Title,
        decimal Amount,
        string? Recurrence,
        string Status,
        string? Notes,
        Guid? SettledTransactionId = null)
    {
        public DateTime LocalPlannedDate => PlannedDate.AddHours(7);
        public string TypeLabel => string.Equals(Type, "Income", StringComparison.OrdinalIgnoreCase) || Type == "Thu" ? "Thu" : "Chi";
        public string RecurrenceLabel => Recurrence?.ToLowerInvariant() switch { "monthly" => "Hàng tháng", "weekly" => "Hàng tuần", "yearly" => "Hàng năm", _ => "Một lần" };
        public string StatusLabel => Status switch
        {
            "Settled" => "Đã thu/chi",
            "Cancelled" => "Đã hủy",
            _ => "Dự kiến"
        };
    }

    public sealed record FinanceCashMovementItem(
        Guid Id,
        DateTime OccurredAt,
        string Type,
        string Description,
        decimal Inflow,
        decimal Outflow,
        string? ReferenceType,
        Guid? ReferenceId,
        string? Source = null)
    {
        public DateTime LocalOccurredAt => OccurredAt.AddHours(7);
        public string TypeLabel => string.Equals(Type, "Income", StringComparison.OrdinalIgnoreCase) || Type == "Thu" ? "Thu" : "Chi";
        public string ReferenceLabel => ReferenceId.HasValue ? $"{ReferenceType} · {ReferenceId:N}" : (ReferenceType ?? "—");
    }
}
