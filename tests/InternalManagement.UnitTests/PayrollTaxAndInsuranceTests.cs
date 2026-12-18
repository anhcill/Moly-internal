using FluentAssertions;
using InternalManagement.Infrastructure.Services;

namespace InternalManagement.UnitTests;

public sealed class PayrollTaxAndInsuranceTests
{
    [Fact]
    public void Calculate_EmployeeWith25MAndOneDependent_ComputesExactBhxhAnd7BracketPit()
    {
        // Gross = 25,000,000; BHXH NV 10.5% = 2,625,000; BHXH DN 21.5% = 5,375,000
        // Family deductions = 11,000,000 + 4,400,000 = 15,400,000
        // Taxable income = 25,000,000 - 2,625,000 - 15,400,000 = 6,975,000
        // PIT: 5,000,000 * 5% (250,000) + 1,975,000 * 10% (197,500) = 447,500
        var result = VnPayrollTaxCalculator.Calculate(
            grossTaxableIncome: 25_000_000m,
            hasSocialInsurance: true,
            insuranceSalaryBase: null,
            fallbackBaseSalary: 25_000_000m,
            dependentsCount: 1);

        result.InsuranceBaseApplied.Should().Be(25_000_000m);
        result.EmployeeInsurance.Should().Be(2_625_000m);
        result.EmployerInsurance.Should().Be(5_375_000m);
        result.FamilyDeductions.Should().Be(15_400_000m);
        result.TaxableIncome.Should().Be(6_975_000m);
        result.PersonalIncomeTax.Should().Be(447_500m);
    }

    [Fact]
    public void Calculate_SalaryAboveStatutoryCap_CapsSocialInsuranceAt46_8M()
    {
        var result = VnPayrollTaxCalculator.Calculate(
            grossTaxableIncome: 60_000_000m,
            hasSocialInsurance: true,
            insuranceSalaryBase: 60_000_000m,
            fallbackBaseSalary: 60_000_000m,
            dependentsCount: 0);

        result.InsuranceBaseApplied.Should().Be(46_800_000m);
        result.EmployeeInsurance.Should().Be(4_914_000m); // 46.8M * 10.5%
        result.EmployerInsurance.Should().Be(10_062_000m); // 46.8M * 21.5%
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(5_000_000, 250_000)]         // Bracket 1: 5%
    [InlineData(10_000_000, 750_000)]        // Bracket 2: 250k + 500k
    [InlineData(18_000_000, 1_950_000)]      // Bracket 3: 750k + 1.2M
    [InlineData(32_000_000, 4_750_000)]      // Bracket 4: 1.95M + 2.8M
    [InlineData(52_000_000, 9_750_000)]      // Bracket 5: 4.75M + 5M
    [InlineData(80_000_000, 18_150_000)]     // Bracket 6: 9.75M + 8.4M
    [InlineData(100_000_000, 25_150_000)]    // Bracket 7: 18.15M + 7M (35%)
    public void CalculateProgressivePit7Brackets_MatchesVietnamTaxTable(decimal taxableIncome, decimal expectedPit)
    {
        var pit = VnPayrollTaxCalculator.CalculateProgressivePit7Brackets(taxableIncome);
        pit.Should().Be(expectedPit);
    }

    [Fact]
    public void CalculateOvertimePay_MultipliesWeekdayWeekendAndHolidayHoursCorrectly()
    {
        // Hourly rate = 100,000 đ
        // 2h * 1.5 = 300,000; 4h * 2.0 = 800,000; 2h * 3.0 = 600,000 => 1,700,000 đ
        var otPay = VnPayrollTaxCalculator.CalculateOvertimePay(
            100_000m,
            [(2m, 1.5m), (4m, 2.0m), (2m, 3.0m)]);

        otPay.Should().Be(1_700_000m);
    }
}
