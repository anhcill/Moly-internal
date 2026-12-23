using Microsoft.EntityFrameworkCore;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Finance.Services;
using InternalManagement.Application.Features.Integration.DTOs;
using InternalManagement.Application.Features.Integration.Services;
using InternalManagement.Domain.Entities.Finance;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Infrastructure.Services;

public sealed class BankReconciliationService : IBankReconciliationService
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly IAccountingService _accountingService;
    private readonly FinanceWorkspaceService _workspace;

    public BankReconciliationService(
        IApplicationDbContext context,
        ICurrentUserService currentUser,
        IAccountingService accountingService, FinanceWorkspaceService workspace)
    {
        _context = context;
        _currentUser = currentUser;
        _accountingService = accountingService;
        _workspace = workspace;
    }

    public async Task<Result<BankReconciliationOverviewDto>> GetReconciliationOverviewAsync(int limit = 100, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue)
            return Result<BankReconciliationOverviewDto>.Failure("Không xác định được doanh nghiệp hiện tại.");

        var bankTxs = await _context.SePayBankTransactions
            .AsNoTracking()
            .Where(t => t.CompanyId == null || t.CompanyId == companyId.Value)
            .OrderByDescending(t => t.TransactionDateUtc)
            .Take(Math.Clamp(limit, 10, 300))
            .ToListAsync(ct);

        var openStudents = await _context.CscaClassStudents
            .AsNoTracking()
            .Include(s => s.Class)
            .Where(s => s.Class.CompanyId == companyId.Value && !s.Class.IsDeleted && s.PaymentStatus != PaymentStatus.Paid)
            .ToListAsync(ct);

        var teacherPayments = await _context.TeacherPayments
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId.Value)
            .OrderByDescending(p => p.PaidAt)
            .Take(200)
            .ToListAsync(ct);

        var items = new List<BankReconciliationItemDto>(bankTxs.Count);
        foreach (var tx in bankTxs)
        {
            if (!string.IsNullOrWhiteSpace(tx.MatchedEntityType) && tx.MatchedEntityId.HasValue)
            {
                items.Add(new BankReconciliationItemDto(
                    tx.Id, tx.SePayId, tx.TransactionDateUtc, tx.TransferType, tx.TransferAmount,
                    tx.Gateway, tx.AccountNumber, tx.ReferenceCode, tx.Content,
                    "Matched", tx.MatchedEntityType, tx.MatchedEntityId,
                    $"Đã đối soát ({tx.MatchedEntityType})", 100));
                continue;
            }

            var contentUpper = (tx.Content ?? string.Empty).ToUpperInvariant();
            string matchStatus = "Unmatched";
            string? suggestedType = null;
            Guid? suggestedId = null;
            string? suggestedLabel = null;
            int confidence = 0;

            if (string.Equals(tx.TransferType, "in", StringComparison.OrdinalIgnoreCase))
            {
                var matchedStudent = openStudents.FirstOrDefault(s =>
                    (!string.IsNullOrWhiteSpace(s.StudentCode) && contentUpper.Contains(s.StudentCode.ToUpperInvariant(), StringComparison.Ordinal))
                    || (!string.IsNullOrWhiteSpace(s.PhoneNumber) && s.PhoneNumber.Length >= 8 && contentUpper.Contains(s.PhoneNumber, StringComparison.Ordinal)));

                if (matchedStudent is not null)
                {
                    matchStatus = "SuggestedMatch";
                    suggestedType = "CscaClassStudent";
                    suggestedId = matchedStudent.Id;
                    suggestedLabel = $"Gạch nợ HV: {matchedStudent.StudentName} ({matchedStudent.StudentCode}) · Lớp {matchedStudent.Class.Code}";
                    confidence = 92;
                }
            }
            else if (string.Equals(tx.TransferType, "out", StringComparison.OrdinalIgnoreCase))
            {
                var matchedPayout = teacherPayments.FirstOrDefault(p =>
                    (!string.IsNullOrWhiteSpace(p.TransferReference) && contentUpper.Contains(p.TransferReference.ToUpperInvariant(), StringComparison.Ordinal))
                    || (p.Amount == tx.TransferAmount && Math.Abs((p.PaidAt - tx.TransactionDateUtc).TotalDays) <= 3));

                if (matchedPayout is not null)
                {
                    matchStatus = "SuggestedMatch";
                    suggestedType = "TeacherPayment";
                    suggestedId = matchedPayout.Id;
                    suggestedLabel = $"Chi lương GV · {matchedPayout.PeriodLabel} ({matchedPayout.Amount:N0} đ)";
                    confidence = !string.IsNullOrWhiteSpace(matchedPayout.TransferReference) && contentUpper.Contains(matchedPayout.TransferReference.ToUpperInvariant(), StringComparison.Ordinal) ? 98 : 75;
                }
            }

            items.Add(new BankReconciliationItemDto(
                tx.Id, tx.SePayId, tx.TransactionDateUtc, tx.TransferType, tx.TransferAmount,
                tx.Gateway, tx.AccountNumber, tx.ReferenceCode, tx.Content,
                matchStatus, suggestedType, suggestedId, suggestedLabel, confidence));
        }

        return Result<BankReconciliationOverviewDto>.Success(new BankReconciliationOverviewDto(
            TotalCount: items.Count,
            MatchedCount: items.Count(x => x.MatchStatus == "Matched"),
            SuggestedCount: items.Count(x => x.MatchStatus == "SuggestedMatch"),
            UnmatchedCount: items.Count(x => x.MatchStatus == "Unmatched"),
            TotalIncomingAmount: items.Where(x => x.TransferType == "in").Sum(x => x.TransferAmount),
            TotalOutgoingAmount: items.Where(x => x.TransferType == "out").Sum(x => x.TransferAmount),
            Items: items));
    }

    public async Task<Result<BankReconciliationApplyResultDto>> ApplyMatchAsync(
        Guid bankTransactionId,
        ApplyBankMatchRequest request,
        CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue)
            return Result<BankReconciliationApplyResultDto>.Failure("Không xác định được doanh nghiệp hiện tại.");

        var tx = await _context.SePayBankTransactions.FirstOrDefaultAsync(t => t.Id == bankTransactionId && (t.CompanyId == null || t.CompanyId == companyId.Value), ct);
        if (tx is null)
            return Result<BankReconciliationApplyResultDto>.Failure("Không tìm thấy giao dịch sao kê ngân hàng.");

        if (tx.MatchedEntityId.HasValue || await _context.FinanceTransactions.AnyAsync(t =>
            t.CompanyId == companyId.Value && t.ReferenceType == "BankReconciliation" && t.ReferenceId == tx.Id, ct))
            return Result<BankReconciliationApplyResultDto>.Failure("Giao dịch đã được đối soát.");

        var targetType = request.TargetEntityType?.Trim() ?? "FinanceTransaction";
        Guid targetId;
        string message;

        if (string.Equals(targetType, "CscaClassStudent", StringComparison.OrdinalIgnoreCase) && request.TargetEntityId.HasValue)
        {
            var student = await _context.CscaClassStudents
                .Include(s => s.Class)
                .FirstOrDefaultAsync(s => s.Id == request.TargetEntityId.Value && s.Class.CompanyId == companyId.Value, ct);
            if (student is null)
                return Result<BankReconciliationApplyResultDto>.Failure("Không tìm thấy học viên CSCA để gạch nợ.");

            if (student.Class.IsTrial || !string.Equals(tx.TransferType, "in", StringComparison.OrdinalIgnoreCase)
                || tx.TransferAmount <= 0)
                return Result<BankReconciliationApplyResultDto>.Failure("Khoản thu không phù hợp với dư nợ của học viên.");
            var finTx = new FinanceTransaction
            {
                CompanyId = companyId.Value,
                BusinessUnitId = student.Class.BusinessUnitId ?? _currentUser.BusinessUnitId,
                TransactionType = TransactionType.Income,
                Amount = tx.TransferAmount,
                TransactionDate = tx.TransactionDateUtc,
                ReferenceType = "BankReconciliation",
                ReferenceId = tx.Id,
                Description = $"Đối soát thu học phí HV {student.StudentName} ({student.Class.Code}) · Ref {tx.ReferenceCode}",
                CreatedAt = DateTime.UtcNow,
                CreatedBy = _currentUser.Username ?? "bank-recon"
            };
            var error = await _workspace.StageBankReceiptAsync(student.Id, finTx, _accountingService, ct);
            if (error is not null)
                return Result<BankReconciliationApplyResultDto>.Failure(error);
            _context.FinanceTransactions.Add(finTx);

            targetId = student.Id;
            message = $"Đã gạch nợ {tx.TransferAmount:N0} đ cho học viên {student.StudentName} & hạch toán sổ quỹ.";
        }
        else if (string.Equals(targetType, "TeacherPayment", StringComparison.OrdinalIgnoreCase) && request.TargetEntityId.HasValue)
        {
            targetId = request.TargetEntityId.Value;
            message = "Đã xác nhận khớp lệnh chi lương giáo viên với sao kê ngân hàng.";
        }
        else
        {
            var isIncome = string.Equals(tx.TransferType, "in", StringComparison.OrdinalIgnoreCase);
            var finTx = new FinanceTransaction
            {
                CompanyId = companyId.Value,
                BusinessUnitId = _currentUser.BusinessUnitId,
                TransactionType = isIncome ? TransactionType.Income : TransactionType.Expense,
                Amount = tx.TransferAmount,
                TransactionDate = tx.TransactionDateUtc,
                ReferenceType = "BankReconciliation",
                ReferenceId = tx.Id,
                Description = string.IsNullOrWhiteSpace(request.Notes)
                    ? $"Đối soát sao kê {tx.Gateway} · {tx.Content}"
                    : request.Notes.Trim(),
                CreatedAt = DateTime.UtcNow,
                CreatedBy = _currentUser.Username ?? "bank-recon"
            };
            var journal = await _accountingService.PostAutoJournalForTransactionAsync(finTx, ct);
            if (!journal.Succeeded) return Result<BankReconciliationApplyResultDto>.Failure(journal.Errors.First());
            _context.FinanceTransactions.Add(finTx);

            targetType = "FinanceTransaction";
            targetId = finTx.Id;
            message = "Đã hạch toán giao dịch sao kê vào Sổ quỹ & Bút toán kép.";
        }

        tx.CompanyId = companyId.Value;
        tx.MatchedEntityType = targetType;
        tx.MatchedEntityId = targetId;

        await _context.SaveChangesAsync(ct);
        return Result<BankReconciliationApplyResultDto>.Success(new BankReconciliationApplyResultDto(
            tx.Id, targetType, targetId, message));
    }
}
