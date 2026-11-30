using InternalManagement.Desktop.Services;

namespace InternalManagement.DesktopTests;

public sealed class PromptDialogTests
{
    private static readonly PromptField SourceClassField = new(
        "sourceClassId",
        "Lớp Live nguồn",
        IsRequired: false,
        RequiredWhenKey: "learningMode",
        RequiredWhenValue: "RECORDING_MIRROR");

    [Theory]
    [InlineData("LIVE", false)]
    [InlineData("RECORDING_INDEPENDENT", false)]
    [InlineData("RECORDING_MIRROR", true)]
    public void IsFieldRequired_SourceClass_DependsOnRecordingMode(string learningMode, bool expected)
    {
        var values = new Dictionary<string, string> { ["learningMode"] = learningMode };

        Assert.Equal(expected, PromptDialog.IsFieldRequired(SourceClassField, values));
    }

    [Theory]
    [InlineData("bonusAmount", "Tiền thưởng", true)]
    [InlineData("deductionAmount", "Tiền khấu trừ", true)]
    [InlineData("applyAdvance", "Cấn trừ thêm từ ứng dư", true)]
    [InlineData("openingBalance", "Số dư đầu kỳ (VNĐ)", true)]
    [InlineData("rate", "Thù lao / giờ", true)]
    [InlineData("notes", "Ghi chú quyết toán", false)]
    public void IsMoneyField_RecognizesAllPayrollAndCashFields(string key, string label, bool expected)
    {
        var field = new PromptField(key, label);
        Assert.Equal(expected, PromptDialog.IsMoneyField(field));
    }

    [Theory]
    [InlineData("500.000", 500000)]
    [InlineData("1.500.000", 1500000)]
    [InlineData("250000.00", 250000)]
    [InlineData("1.250.000 đ", 1250000)]
    [InlineData("0", 0)]
    public void TryParseVnd_ParsesVietnameseGroupingAndInvariantDecimals(string input, decimal expected)
    {
        Assert.True(PromptDialog.TryParseVnd(input, 0, decimal.MaxValue, out var actual));
        Assert.Equal(expected, actual);
    }
}
