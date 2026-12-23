using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Finance.Services;
using InternalManagement.Application.Features.Integration.DTOs;
using InternalManagement.Application.Features.Integration.Services;
using InternalManagement.Domain.Entities.Finance;
using InternalManagement.Domain.Entities.Integration;
using InternalManagement.Domain.Enums;
using InternalManagement.Infrastructure.Integration;

namespace InternalManagement.Infrastructure.Services;

public sealed class BankReconciliationService : IBankReconciliationService
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;
    private readonly IAccountingService _accountingService;
    private readonly FinanceWorkspaceService _workspace;
    private readonly SePayUserApiClient? _sePayUserApiClient;
    private readonly SePayOutgoingPayoutStore? _outgoingStore;
    private readonly IConfiguration? _configuration;

    public BankReconciliationService(
        IApplicationDbContext context,
        ICurrentUserService currentUser,
        IAccountingService accountingService,
        FinanceWorkspaceService workspace,
        SePayUserApiClient? sePayUserApiClient = null,
        SePayOutgoingPayoutStore? outgoingStore = null,
        IConfiguration? configuration = null)
    {
        _context = context;
        _currentUser = currentUser;
        _accountingService = accountingService;
        _workspace = workspace;
        _sePayUserApiClient = sePayUserApiClient;
        _outgoingStore = outgoingStore;
        _configuration = configuration;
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

    public async Task<Result<SePayIntegrationStatusDto>> GetSePayStatusAsync(CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue)
            return Result<SePayIntegrationStatusDto>.Failure("Không xác định được doanh nghiệp hiện tại.");

        var webhookKey = _configuration?["Integrations:SePay:ApiKey"] ?? _configuration?["SEPAY_API_KEY"];
        var webhookConfigured = !string.IsNullOrWhiteSpace(webhookKey);
        var userApiConfigured = _sePayUserApiClient?.IsConfigured == true;

        IReadOnlyList<SePayBankAccountSummaryDto> connectedBanks = [];
        if (userApiConfigured)
        {
            try
            {
                connectedBanks = await _sePayUserApiClient!.GetBankAccountsAsync(ct);
            }
            catch
            {
                // Keep diagnostics resilient if my.sepay.vn is temporarily unreachable
            }
        }

        var txStats = await _context.SePayBankTransactions
            .AsNoTracking()
            .Where(t => t.CompanyId == null || t.CompanyId == companyId.Value)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Count = g.Count(),
                LastReceivedAtUtc = g.Max(x => (DateTime?)x.ReceivedAtUtc)
            })
            .FirstOrDefaultAsync(ct);

        var storedCount = txStats?.Count ?? 0;
        var lastReceivedAt = txStats?.LastReceivedAtUtc;
        var summary = BuildSePayStatusMessage(webhookConfigured, userApiConfigured, connectedBanks, storedCount);

        return Result<SePayIntegrationStatusDto>.Success(new SePayIntegrationStatusDto(
            WebhookConfigured: webhookConfigured,
            UserApiConfigured: userApiConfigured,
            WebhookEndpointPath: "/api/v1/integrations/sepay/webhook",
            ConnectedBankCount: connectedBanks.Count,
            ConnectedBanks: connectedBanks,
            StoredTransactionCount: storedCount,
            LastTransactionReceivedAtUtc: lastReceivedAt,
            SummaryMessage: summary));
    }

    public async Task<Result<SePaySyncResultDto>> SyncFromSePayApiAsync(int limit = 100, CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue)
            return Result<SePaySyncResultDto>.Failure("Không xác định được doanh nghiệp hiện tại.");

        if (_sePayUserApiClient is null || !_sePayUserApiClient.IsConfigured)
            return Result<SePaySyncResultDto>.Failure("Chưa cấu hình SePay User API Token (Integrations:SePay:UserApiToken) trên máy chủ.");

        IReadOnlyList<SePayBankAccountSummaryDto> banks;
        IReadOnlyList<SePayApiTransactionRecord> remoteTxs;
        try
        {
            banks = await _sePayUserApiClient.GetBankAccountsAsync(ct);
            remoteTxs = await _sePayUserApiClient.GetTransactionsAsync(limit, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Result<SePaySyncResultDto>.Failure($"Không thể đồng bộ giao dịch từ SePay API: {ex.Message}");
        }

        var remoteIds = remoteTxs.Where(x => x.SePayId > 0).Select(x => x.SePayId).Distinct().ToList();
        var existingIds = remoteIds.Count == 0
            ? new HashSet<long>()
            : (await _context.SePayBankTransactions.AsNoTracking()
                .Where(x => remoteIds.Contains(x.SePayId))
                .Select(x => x.SePayId)
                .ToListAsync(ct)).ToHashSet();

        var inserted = 0;
        var skipped = 0;
        var now = DateTime.UtcNow;

        foreach (var item in remoteTxs)
        {
            if (item.SePayId > 0 && existingIds.Contains(item.SePayId))
            {
                skipped++;
                continue;
            }

            if (item.SePayId <= 0 && !string.IsNullOrWhiteSpace(item.ReferenceCode))
            {
                var dupRef = await _context.SePayBankTransactions.AsNoTracking().AnyAsync(
                    x => x.ReferenceCode == item.ReferenceCode
                         && x.TransferAmount == item.TransferAmount
                         && x.TransactionDateUtc == item.TransactionDateUtc,
                    ct);
                if (dupRef)
                {
                    skipped++;
                    continue;
                }
            }

            var entity = new SePayBankTransaction
            {
                SePayId = item.SePayId,
                TransferType = item.TransferType,
                TransferAmount = item.TransferAmount,
                Gateway = item.Gateway,
                AccountNumber = item.AccountNumber,
                ReferenceCode = item.ReferenceCode,
                Content = item.Content,
                Code = item.Code,
                TransactionDateUtc = item.TransactionDateUtc,
                ReceivedAtUtc = now
            };
            _context.SePayBankTransactions.Add(entity);
            if (item.SePayId > 0)
                existingIds.Add(item.SePayId);
            inserted++;

            if (string.Equals(item.TransferType, "out", StringComparison.OrdinalIgnoreCase))
            {
                _outgoingStore?.Record(new SePayOutgoingTransactionRecord(
                    item.SePayId,
                    item.Gateway,
                    item.AccountNumber,
                    item.ReferenceCode,
                    item.TransferAmount,
                    item.Content,
                    item.Code,
                    item.TransactionDateUtc,
                    now));
            }
        }

        if (inserted > 0)
            await _context.SaveChangesAsync(ct);

        var message = banks.Count == 0
            ? $"Kết nối SePay API thành công, nhưng tài khoản SePay hiện chưa liên kết ngân hàng nào (0 GD). Hãy vào my.sepay.vn → Ngân hàng để kết nối tài khoản."
            : inserted > 0
                ? $"Đã đồng bộ +{inserted} giao dịch mới từ SePay ({banks.Count} tài khoản ngân hàng · bỏ qua {skipped} GD đã có)."
                : $"SePay đã đồng bộ mới nhất ({remoteTxs.Count} GD kiểm tra · {banks.Count} tài khoản ngân hàng).";

        return Result<SePaySyncResultDto>.Success(new SePaySyncResultDto(
            FetchedCount: remoteTxs.Count,
            InsertedCount: inserted,
            SkippedCount: skipped,
            ConnectedBankCount: banks.Count,
            Message: message));
    }

    private static string BuildSePayStatusMessage(
        bool webhookConfigured,
        bool userApiConfigured,
        IReadOnlyList<SePayBankAccountSummaryDto> banks,
        int storedCount)
    {
        if (!webhookConfigured && !userApiConfigured)
            return "⚠ Chưa cấu hình SePay API Key / Webhook trên máy chủ.";

        var parts = new List<string>();
        if (webhookConfigured) parts.Add("✓ Webhook sẵn sàng");
        if (userApiConfigured) parts.Add("✓ SePay API sẵn sàng");

        if (userApiConfigured && banks.Count == 0)
        {
            parts.Add("⚠ Chưa liên kết tài khoản ngân hàng trên my.sepay.vn/bankaccount");
        }
        else if (banks.Count > 0)
        {
            var bankLabels = banks.Take(2).Select(b => $"{b.BankBrandName} · {b.AccountNumber}");
            parts.Add($"Ngân hàng: {string.Join(", ", bankLabels)}" + (banks.Count > 2 ? $" (+{banks.Count - 2})" : string.Empty));
        }

        parts.Add($"{storedCount} giao dịch đã lưu");
        return string.Join(" · ", parts);
    }
}
