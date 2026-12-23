using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Finance.DTOs;
using Microsoft.EntityFrameworkCore;

namespace InternalManagement.Infrastructure.Services;

public sealed partial class FinanceWorkspaceService
{
    public async Task<Result<CashCheckDto>> CheckCashAsync(CashCheckRequest request, CancellationToken ct)
    {
        if (currentUser?.CompanyId is not Guid company || company == Guid.Empty || !ValidKey(request.Key))
            return Result<CashCheckDto>.Failure("Không thể kiểm tra mã giao dịch.");
        var key = Key(request.Key);
        var actor = currentUser.Username;
        bool? found = request.Kind switch
        {
            "transaction" when Guid.TryParse(key, out var id) && id != Guid.Empty =>
                await db.FinanceTransactions.AnyAsync(x => x.CompanyId == company && x.CreatedBy == actor && x.Id == id, ct),
            "receipt" => await Scope(db.StudentReceipts, company).AnyAsync(x => x.IdempotencyKey == key, ct),
            "refund" => await Scope(db.StudentRefunds, company).AnyAsync(x => x.IdempotencyKey == key, ct),
            "planned" => await Scope(db.PlannedCashMovements, company).AnyAsync(x => x.IdempotencyKey == key, ct),
            "payTeacher" => await Scope(db.TeacherPayments, company).AnyAsync(x => x.IdempotencyKey == key, ct),
            "advanceTeacher" => await Scope(db.TeacherAdvances, company).AnyAsync(x => x.IdempotencyKey == key, ct),
            "returnAdvance" => await Scope(db.TeacherAdvanceReturns, company).AnyAsync(x => x.IdempotencyKey == key, ct),
            _ => null
        };
        return found.HasValue ? Result<CashCheckDto>.Success(new(found.Value))
            : Result<CashCheckDto>.Failure("Loại giao dịch không hợp lệ.");
    }
}
