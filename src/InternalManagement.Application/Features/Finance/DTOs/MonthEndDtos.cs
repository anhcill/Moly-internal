namespace InternalManagement.Application.Features.Finance.DTOs;

public sealed record MonthIssueDto(string Code, string Label, Guid SourceId, string Title,
    string Detail, decimal? Amount);

public sealed record DisbursementLineDto(Guid PayslipId, Guid EmployeeId, string Name, decimal Amount,
    string CostCenter, Guid? TargetId, string Target);

public sealed record PayrollDisbursementDto(Guid PeriodId, string PeriodName, DateTime PaidAt,
    Guid TransactionId, Guid DocumentId, decimal Amount, IReadOnlyList<DisbursementLineDto> Lines);

public sealed record MonthEndDto(int Year, int Month, bool Locked, DateTime? ClosedAt, string? ClosedBy,
    string Revision, PnlStatementDto Pnl, IReadOnlyList<MonthIssueDto> Issues,
    IReadOnlyList<PayrollDisbursementDto> Disbursements, bool CanClose, bool CanAdjust)
{
    public IReadOnlyList<CostTargetDto> Targets { get; init; } = [];
    public decimal PayrollToRecognize { get; init; }
    public IReadOnlyList<MonthAdjustmentDto> Adjustments { get; init; } = [];
}

public sealed record CostTargetDto(string CostCenter, Guid? TargetId, string Label);
public sealed record CostAssignment(Guid PayslipId, string CostCenter, Guid? TargetId);
public sealed record CloseMonthRequest(string Revision, IReadOnlyList<CostAssignment>? Assignments = null,
    bool RecognizePayroll = false);
public sealed record MonthAdjustmentRequest(Guid OperationId, DateOnly PostingDate,
    string DebitAccount, string CreditAccount, decimal Amount, string Reason);
public sealed record MonthAdjustmentDto(Guid JournalId, string EntryNumber, DateTime EntryDate, decimal Amount, string Description);
