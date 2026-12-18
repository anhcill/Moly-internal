using InternalManagement.Domain.Common;

namespace InternalManagement.Domain.Entities.Integration;

public sealed class SePayBankTransaction : BaseEntity
{
    public long SePayId { get; set; }
    public Guid? CompanyId { get; set; }
    public string TransferType { get; set; } = "out"; // in, out
    public decimal TransferAmount { get; set; }
    public string Gateway { get; set; } = string.Empty;
    public string AccountNumber { get; set; } = string.Empty;
    public string ReferenceCode { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string? Code { get; set; }
    public DateTime TransactionDateUtc { get; set; }
    public DateTime ReceivedAtUtc { get; set; } = DateTime.UtcNow;
    public string? MatchedEntityType { get; set; }
    public Guid? MatchedEntityId { get; set; }
}
