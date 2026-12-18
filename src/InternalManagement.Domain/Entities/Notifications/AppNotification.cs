using InternalManagement.Domain.Common;
using InternalManagement.Domain.Entities.Identity;

namespace InternalManagement.Domain.Entities.Notifications;

public sealed class AppNotification : BaseEntity
{
    public Guid CompanyId { get; set; }
    public Company Company { get; set; } = null!;

    public Guid? UserId { get; set; } // Null = broadcast to company managers/admins
    public string Category { get; set; } = "System"; // Debt, Inventory, Payroll, DeadLetter, System
    public string Severity { get; set; } = "Info"; // Info, Warning, Critical
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string? TargetType { get; set; } // Debt, Stock, Payroll, Sync, Finance
    public string? TargetId { get; set; }
    public string? DedupKey { get; set; }
    public bool IsRead { get; set; }
    public DateTime? ReadAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
