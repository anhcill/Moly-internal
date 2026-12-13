using FluentAssertions;
using InternalManagement.Infrastructure.Integration;
using Xunit;

namespace InternalManagement.UnitTests.Integration;

public sealed class SePayOutgoingPayoutStoreTests
{
    [Fact]
    public void FindMatch_MatchesByTrackingCodeAndExpectedAmount()
    {
        var store = new SePayOutgoingPayoutStore();
        store.Record(new SePayOutgoingTransactionRecord(
            SePayId: 9901,
            Gateway: "MBBank",
            AccountNumber: "0999888777",
            ReferenceCode: "FT263470001234",
            TransferAmount: 4_800_000m,
            Content: "Thanh toan luong T12/2026 Le Ba Quang Sang MOLYPAY4F8A2C",
            Code: "MOLYPAY4F8A2C",
            TransactionDateUtc: DateTime.UtcNow,
            ReceivedAtUtc: DateTime.UtcNow));

        var matched = store.FindMatch("MOLYPAY4F8A2C", 4_800_000m);
        matched.Should().NotBeNull();
        matched!.ReferenceCode.Should().Be("FT263470001234");
        matched.Gateway.Should().Be("MBBank");

        store.FindMatch("MOLYPAY4F8A2C", 1_200_000m).Should().BeNull();
        store.FindMatch("MOLYPAY999999", 4_800_000m).Should().BeNull();
    }
}
