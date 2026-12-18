using InternalManagement.Domain.Entities.InternalData;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Application.Features.Crm.DTOs;

public sealed record CrmLeadActivityDto(
    Guid Id,
    Guid LeadId,
    string ActivityType,
    string Content,
    DateTime? NextFollowUpAt,
    string? CreatedBy,
    DateTime CreatedAt);

public sealed record CrmLeadDto(
    Guid Id,
    string LeadCode,
    BusinessSegment BusinessSegment,
    Guid? PartyId,
    string FullName,
    string? Phone,
    string? Email,
    string Source,
    string InterestType,
    string? InterestedSubjectCode,
    string Stage,
    Guid? AssignedEmployeeId,
    string? AssignedEmployeeName,
    decimal EstimatedValue,
    DateTime? NextFollowUpAt,
    string? LostReason,
    string? Notes,
    string? ConvertedEntityType,
    Guid? ConvertedEntityId,
    DateTime? ConvertedAt,
    decimal CommissionAmount,
    Guid? CommissionWorkEntryId,
    int ActivityCount,
    DateTime CreatedAt,
    DateTime? UpdatedAt);

public sealed record CrmLeadDetailDto(
    CrmLeadDto Lead,
    IReadOnlyList<CrmLeadActivityDto> Activities);

public sealed record CreateCrmLeadRequest(
    string FullName,
    string? Phone = null,
    string? Email = null,
    string Source = "Facebook",
    string InterestType = "CSCA_CLASS",
    string? InterestedSubjectCode = null,
    string Stage = "New",
    Guid? AssignedEmployeeId = null,
    decimal EstimatedValue = 0,
    DateTime? NextFollowUpAt = null,
    string? Notes = null,
    string? BusinessSegment = null);

public sealed record UpdateCrmLeadRequest(
    string FullName,
    string? Phone = null,
    string? Email = null,
    string Source = "Facebook",
    string InterestType = "CSCA_CLASS",
    string? InterestedSubjectCode = null,
    string Stage = "New",
    Guid? AssignedEmployeeId = null,
    decimal EstimatedValue = 0,
    DateTime? NextFollowUpAt = null,
    string? LostReason = null,
    string? Notes = null);

public sealed record UpdateCrmLeadStageRequest(
    string Stage,
    string? Note = null,
    string? LostReason = null,
    DateTime? NextFollowUpAt = null);

public sealed record AddCrmLeadActivityRequest(
    string ActivityType,
    string Content,
    DateTime? NextFollowUpAt = null);

public sealed record ConvertLeadToCscaStudentRequest(
    Guid ClassId,
    decimal PaidAmount = 0,
    PaymentStatus PaymentStatus = PaymentStatus.Pending,
    decimal DiscountAmount = 0,
    string? DiscountNote = null,
    DateTime? DebtDueDate = null,
    int? Age = null,
    string? Hometown = null,
    string? Notes = null,
    decimal? CommissionAmount = null,
    decimal? CommissionRatePercent = null);

public sealed record ConvertLeadToSalesOrderRequest(
    Guid? SalesOrderId = null,
    string? OrderNumber = null,
    decimal ActualOrderValue = 0,
    string? Notes = null,
    decimal? CommissionAmount = null,
    decimal? CommissionRatePercent = null);

public sealed record CrmConvertResultDto(
    CrmLeadDto Lead,
    string ConvertedEntityType,
    Guid ConvertedEntityId,
    decimal CommissionAmount,
    Guid? CommissionWorkEntryId);

public sealed record CrmStageCountDto(
    string Stage,
    int Count,
    decimal EstimatedValue);

public sealed record CrmSourceAnalyticsDto(
    string Source,
    int TotalLeads,
    int WonLeads,
    decimal ConversionRatePercent,
    decimal WonValue);

public sealed record CrmSaleLeaderboardItemDto(
    Guid? EmployeeId,
    string EmployeeName,
    int TotalLeads,
    int WonLeads,
    decimal ConversionRatePercent,
    decimal WonValue,
    decimal TotalCommission);

public sealed record CrmMonthlyWonDto(
    int Month,
    int WonCount,
    decimal WonValue);

public sealed record CrmAnalyticsDto(
    int Year,
    int TotalLeads,
    int DueTodayCount,
    int WonLeads,
    int LostLeads,
    decimal ConversionRatePercent,
    decimal TotalPipelineValue,
    decimal TotalWonValue,
    IReadOnlyList<CrmStageCountDto> ByStage,
    IReadOnlyList<CrmSourceAnalyticsDto> BySource,
    IReadOnlyList<CrmSaleLeaderboardItemDto> BySaleEmployee,
    IReadOnlyList<CrmMonthlyWonDto> MonthlyWon);
