using InternalManagement.Domain.Common;

namespace InternalManagement.Domain.Entities.HrPayroll;

public sealed class LeaveRequest : BaseEntity, IAuditableEntity, ITenantScoped
{
    public Guid CompanyId { get; set; }
    public Guid? BusinessUnitId { get; set; }

    public Guid EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;

    /// <summary>Annual, Sick, Unpaid, Maternity</summary>
    public string LeaveType { get; set; } = "Annual";
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public decimal TotalDays { get; set; }
    public string Reason { get; set; } = string.Empty;

    /// <summary>Pending, Approved, Rejected</summary>
    public string Status { get; set; } = "Pending";
    public Guid? ApprovedByUserId { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? RejectionReason { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

public sealed class OvertimeRequest : BaseEntity, IAuditableEntity, ITenantScoped
{
    public Guid CompanyId { get; set; }
    public Guid? BusinessUnitId { get; set; }

    public Guid EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;

    public DateOnly WorkDate { get; set; }
    public decimal Hours { get; set; }
    /// <summary>1.5 (weekday), 2.0 (weekend), 3.0 (holiday)</summary>
    public decimal Multiplier { get; set; } = 1.5m;
    public string Reason { get; set; } = string.Empty;

    /// <summary>Pending, Approved, Rejected</summary>
    public string Status { get; set; } = "Pending";
    public Guid? ApprovedByUserId { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? RejectionReason { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

public sealed class EmployeeContract : BaseEntity, IAuditableEntity, ITenantScoped, ISoftDeletable
{
    public Guid CompanyId { get; set; }
    public Guid? BusinessUnitId { get; set; }

    public Guid EmployeeId { get; set; }
    public Employee Employee { get; set; } = null!;

    public string ContractNumber { get; set; } = string.Empty;
    /// <summary>Probation, FixedTerm, Indefinite, Collaborator</summary>
    public string ContractType { get; set; } = "FixedTerm";
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public decimal SignedSalary { get; set; }
    public Guid? AttachmentDocumentId { get; set; }
    /// <summary>Active, Expired, Terminated</summary>
    public string Status { get; set; } = "Active";
    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public string? DeletedBy { get; set; }
}
