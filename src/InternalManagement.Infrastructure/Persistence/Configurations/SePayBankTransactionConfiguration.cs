using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using InternalManagement.Domain.Entities.Integration;

namespace InternalManagement.Infrastructure.Persistence.Configurations;

public sealed class SePayBankTransactionConfiguration : IEntityTypeConfiguration<SePayBankTransaction>
{
    public void Configure(EntityTypeBuilder<SePayBankTransaction> builder)
    {
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => x.SePayId);
        builder.HasIndex(x => x.ReferenceCode);
        builder.HasIndex(x => new { x.TransferType, x.ReceivedAtUtc });
        builder.Property(x => x.TransferType).HasMaxLength(16).IsRequired();
        builder.Property(x => x.TransferAmount).HasPrecision(18, 2);
        builder.Property(x => x.Gateway).HasMaxLength(100).IsRequired();
        builder.Property(x => x.AccountNumber).HasMaxLength(64).IsRequired();
        builder.Property(x => x.ReferenceCode).HasMaxLength(120).IsRequired();
        builder.Property(x => x.Content).HasMaxLength(1000).IsRequired();
        builder.Property(x => x.Code).HasMaxLength(100);
        builder.Property(x => x.MatchedEntityType).HasMaxLength(64);
    }
}
