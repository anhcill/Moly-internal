using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Integration.DTOs;
using InternalManagement.Application.Features.Integration.Interfaces;
using InternalManagement.Domain.Entities.Integration;

namespace InternalManagement.Infrastructure.Integration;

/// <summary>
/// Quản lý dead-letter queue: thêm bản ghi lỗi, retry, liệt kê phân trang.
/// </summary>
public sealed class DeadLetterService : IDeadLetterService
{
    private readonly IApplicationDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly ILogger<DeadLetterService> _logger;

    private readonly IEntityMapperFactory? _mappers;

    public DeadLetterService(
        IApplicationDbContext db,
        ICurrentUserService currentUser,
        ILogger<DeadLetterService> logger, IEntityMapperFactory? mappers = null)
    {
        _mappers = mappers;
        _db = db;
        _currentUser = currentUser;
        _logger = logger;
    }

    public async Task AddAsync(
        string sourceSystem, string entityType, string sourceId,
        string payloadJson, string errorCode, string errorMessage, CancellationToken ct)
    {
        var deadLetter = new IntegrationDeadLetter
        {
            SourceSystem = sourceSystem,
            EntityType = entityType,
            SourceId = sourceId,
            PayloadJson = payloadJson,
            ErrorCode = errorCode,
            ErrorMessage = errorMessage,
            RetryCount = 0,
            Resolved = false,
            CreatedAt = DateTime.UtcNow
        };

        _db.IntegrationDeadLetters.Add(deadLetter);
        await _db.SaveChangesAsync(ct);

        _logger.LogWarning("Ghi nhận lỗi đồng bộ {DeadLetterId} ({ErrorCode})", deadLetter.Id, errorCode);
    }

    public async Task<bool> RetryAsync(Guid deadLetterId, CancellationToken ct)
    {
        var db = (DbContext)_db;
        if (db.ChangeTracker.HasChanges())
            throw new InvalidOperationException("Phải lưu hoặc hủy các thay đổi trước khi xử lý lại bản ghi.");
        // Mappers can save several times. Keep replay and resolution in one transaction.
        try
        {
            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                // A transient failure may have rolled back a mapper's SaveChanges.
                // Re-read state on every strategy attempt, including an ambiguous commit.
                db.ChangeTracker.Clear();
                await using var transaction = db.Database.IsRelational()
                    ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct) : null;
                var item = await _db.IntegrationDeadLetters.SingleOrDefaultAsync(d => d.Id == deadLetterId, ct);
                if (item is null) return false;
                if (item.Resolved) return true;
                var interview = SyncEngine.ResolveBusinessUnitCode(item.SourceSystem) == "INTERVIEW";
                if (!SyncEngine.IsManagedSource(item.SourceSystem) ||
                    interview != item.EntityType.Equals("InterviewCustomers", StringComparison.OrdinalIgnoreCase) ||
                    _mappers?.HasMapper(item.EntityType) != true || string.IsNullOrWhiteSpace(item.PayloadJson))
                    throw new InvalidDataException("Thiếu dữ liệu hoặc bộ xử lý. Hãy đồng bộ lại từ nguồn.");

                // SyncEngine pulls for MOLI only. Never replay into an arbitrary active company.
                var buCode = SyncEngine.ResolveBusinessUnitCode(item.SourceSystem);
                var companyId = await _db.Companies.Where(c => c.Code == "MOLI" && c.Id == _currentUser.CompanyId)
                    .Select(c => c.Id).SingleOrDefaultAsync(ct);
                var buId = await _db.BusinessUnits.Where(b => b.CompanyId == companyId && b.Code == buCode)
                    .Select(b => b.Id).SingleOrDefaultAsync(ct);
                if (companyId == Guid.Empty || buId == Guid.Empty)
                    throw new InvalidDataException("Không xác định được công ty hoặc đơn vị của nguồn đồng bộ.");

                using var payload = JsonDocument.Parse(item.PayloadJson);
                var result = await _mappers.GetMapper(item.EntityType)
                    .MapAndUpsertAsync(payload.RootElement, item.SourceSystem, companyId, buId, ct);
                if (result.Status is not (MapResultStatus.Written or MapResultStatus.Skipped))
                    throw new InvalidDataException("Dữ liệu chưa hợp lệ. Kiểm tra và đồng bộ lại từ nguồn.");

                item.RetryCount++;
                item.Resolved = true;
                item.ResolvedAt = DateTime.UtcNow;
                item.ResolvedBy = _currentUser.Username ?? "system";
                await _db.SaveChangesAsync(ct);
                if (transaction is not null) await transaction.CommitAsync(ct);
                return true;
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning("Không thể xử lý lại {DeadLetterId}: {ErrorType}", deadLetterId, ex.GetType().Name);
            db.ChangeTracker.Clear();
            var item = await _db.IntegrationDeadLetters.SingleOrDefaultAsync(d => d.Id == deadLetterId, ct);
            if (item is null || item.Resolved) return item is not null;
            item.RetryCount++;
            item.ErrorMessage = ex is JsonException or InvalidDataException
                ? "Không thể xử lý dữ liệu lưu. Kiểm tra cấu hình và đồng bộ lại từ nguồn."
                : "Thử lại thất bại. Kiểm tra nhật ký đồng bộ trước khi thử lại.";
            await _db.SaveChangesAsync(ct);
            return false;
        }
    }

    public async Task<PaginatedResult<DeadLetterDto>> GetListAsync(
        string? sourceSystem, bool? resolved,
        int pageIndex, int pageSize, CancellationToken ct)
    {
        var query = _db.IntegrationDeadLetters.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(sourceSystem))
            query = query.Where(d => d.SourceSystem == sourceSystem);

        if (resolved.HasValue)
            query = query.Where(d => d.Resolved == resolved.Value);

        var totalCount = await query.CountAsync(ct);

        var showDetails = _currentUser.HasPermission(InternalManagement.Application.Common.Security.Permissions.SyncSensitiveData);
        var items = await query
            .OrderByDescending(d => d.CreatedAt)
            .Skip((pageIndex - 1) * pageSize)
            .Take(pageSize)
            .Select(d => new DeadLetterDto
            {
                Id = d.Id,
                SourceSystem = d.SourceSystem,
                EntityType = d.EntityType,
                SourceId = showDetails ? d.SourceId : "***",
                ErrorCode = d.ErrorCode,
                ErrorMessage = showDetails ? d.ErrorMessage : "Xem mã lỗi hoặc liên hệ quản trị viên.",
                RetryCount = d.RetryCount,
                Resolved = d.Resolved,
                CreatedAt = d.CreatedAt,
                ResolvedAt = d.ResolvedAt,
                ResolvedBy = showDetails ? d.ResolvedBy : null
            })
            .ToListAsync(ct);

        return new PaginatedResult<DeadLetterDto>(items, totalCount, pageIndex, pageSize);
    }
}
