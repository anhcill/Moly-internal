using InternalManagement.Domain.Common;
using InternalManagement.Domain.Entities.Fashion;

namespace InternalManagement.Domain.Entities.Finance;

public sealed class ChartOfAccount : BaseEntity, IAuditableEntity, ITenantScoped
{
    public Guid CompanyId { get; set; }
    public Guid? BusinessUnitId { get; set; }

    public string AccountCode { get; set; } = string.Empty; // 111, 112, 131, 152, 156, 331, 334, 511, 632, 642
    public string AccountName { get; set; } = string.Empty;
    /// <summary>Asset, Liability, Equity, Revenue, Expense</summary>
    public string AccountType { get; set; } = "Asset";
    public string? ParentCode { get; set; }
    public bool IsActive { get; set; } = true;
    public bool IsSystem { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

public sealed class JournalEntry : BaseEntity, IAuditableEntity, ITenantScoped
{
    public Guid CompanyId { get; set; }
    public Guid? BusinessUnitId { get; set; }

    public string EntryNumber { get; set; } = string.Empty;
    public DateTime EntryDate { get; set; } = DateTime.UtcNow;
    public string Description { get; set; } = string.Empty;
    public string? ReferenceType { get; set; } // FinanceTransaction, Payroll, PurchaseReceipt, SalesOrder, Manual
    public Guid? ReferenceId { get; set; }

    /// <summary>Posted, Reversed</summary>
    public string Status { get; set; } = "Posted";
    public decimal TotalDebit { get; set; }
    public decimal TotalCredit { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }

    public ICollection<JournalLine> Lines { get; set; } = new List<JournalLine>();
}

public sealed class JournalLine : BaseEntity
{
    public Guid JournalEntryId { get; set; }
    public JournalEntry JournalEntry { get; set; } = null!;

    public Guid AccountId { get; set; }
    public ChartOfAccount Account { get; set; } = null!;

    public string AccountCode { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal DebitAmount { get; set; }
    public decimal CreditAmount { get; set; }
}

public sealed class SupplierPayable : BaseEntity, IAuditableEntity, ITenantScoped
{
    public Guid CompanyId { get; set; }
    public Guid? BusinessUnitId { get; set; }

    public Guid SupplierId { get; set; }
    public Supplier Supplier { get; set; } = null!;

    public Guid? PurchaseReceiptId { get; set; }
    public Guid? PurchaseOrderId { get; set; }

    public string BillNumber { get; set; } = string.Empty;
    public DateTime BillDate { get; set; } = DateTime.UtcNow;
    public DateTime DueDate { get; set; } = DateTime.UtcNow.AddDays(30);

    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal RemainingAmount => Math.Max(0m, TotalAmount - PaidAmount);

    /// <summary>Unpaid, Partial, Paid, Overdue</summary>
    public string Status { get; set; } = "Unpaid";
    public string? PaymentReference { get; set; }
    public DateTime? PaidAt { get; set; }
    public string? Notes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

public sealed class EInvoiceDocument : BaseEntity, IAuditableEntity, ITenantScoped
{
    public Guid CompanyId { get; set; }
    public Guid? BusinessUnitId { get; set; }

    public string ProviderName { get; set; } = "ViettelSInvoice"; // ViettelSInvoice, MisaMeInvoice
    public string SourceEntityType { get; set; } = "SalesOrder"; // SalesOrder, CscaStudentReceipt, Manual
    public Guid? SourceEntityId { get; set; }

    public string InvoiceSerial { get; set; } = "1C26TML";
    public string InvoiceNo { get; set; } = string.Empty;
    public string? LookupCode { get; set; }

    public string BuyerName { get; set; } = string.Empty;
    public string? BuyerTaxCode { get; set; }
    public string? BuyerEmail { get; set; }

    public decimal SubTotal { get; set; }
    public decimal VatRate { get; set; } = 8m;
    public decimal VatAmount { get; set; }
    public decimal TotalAmount { get; set; }

    /// <summary>Draft, Issued, Cancelled</summary>
    public string Status { get; set; } = "Draft";
    public string? XmlUrl { get; set; }
    public string? PdfUrl { get; set; }
    public DateTime? IssuedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public string? CancelReason { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}
