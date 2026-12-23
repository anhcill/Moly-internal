namespace InternalManagement.Application.Features.Finance.DTOs;

public sealed record TeacherSettlementLinkDto(Guid PaymentId, Guid SnapshotId, decimal Amount);

public sealed record TuitionReviewDto(Guid CompanyId, Guid? UserId, DateTime AsOfUtc,
    IReadOnlyList<TuitionEnrollmentDto> Enrollments, IReadOnlyList<TuitionClassDto> Classes);

public sealed record TuitionClassDto(Guid Id, string Code, string Name, DateTime? EndDate,
    int RemainingLessons, bool HasSchedule);

public sealed record TuitionEnrollmentDto(Guid ProfileId, bool Linked, bool NeedsReview, string? StudentCode,
    decimal ListedFee, decimal Discount, StudentReceivableDto Balance, IReadOnlyList<TuitionEntryDto> Entries);

public sealed record TuitionEntryDto(Guid? TransactionId, DateTime? AtUtc, string Description, decimal Amount);
