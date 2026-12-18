using System.Text.Json;

namespace InternalManagement.Infrastructure.Services;

public sealed record VnTaxPolicyConfig(
    decimal EmployeeSocialInsuranceRate = 0.105m,   // BHXH 8% + BHYT 1.5% + BHTN 1%
    decimal EmployerSocialInsuranceRate = 0.215m,   // BHXH 17.5% + BHYT 3% + BHTN 1%
    decimal InsuranceSalaryCap = 46_800_000m,       // 20 × mức lương cơ sở (2.340.000đ)
    decimal PersonalDeduction = 11_000_000m,        // Giảm trừ bản thân (11 triệu)
    decimal DependentDeduction = 4_400_000m)        // Giảm trừ mỗi người phụ thuộc (4.4 triệu)
{
    public static VnTaxPolicyConfig FromPolicyJson(string? configJson)
    {
        if (string.IsNullOrWhiteSpace(configJson))
            return new VnTaxPolicyConfig();

        try
        {
            using var doc = JsonDocument.Parse(configJson);
            var root = doc.RootElement;
            decimal ReadDec(string prop, decimal fallback)
                => root.TryGetProperty(prop, out var el) && el.TryGetDecimal(out var val) && val >= 0m ? val : fallback;

            return new VnTaxPolicyConfig(
                EmployeeSocialInsuranceRate: ReadDec("employeeSocialInsuranceRate", 0.105m),
                EmployerSocialInsuranceRate: ReadDec("employerSocialInsuranceRate", 0.215m),
                InsuranceSalaryCap: ReadDec("insuranceSalaryCap", 46_800_000m),
                PersonalDeduction: ReadDec("personalDeduction", 11_000_000m),
                DependentDeduction: ReadDec("dependentDeduction", 4_400_000m));
        }
        catch
        {
            return new VnTaxPolicyConfig();
        }
    }
}

public sealed record VnTaxBreakdown(
    decimal InsuranceBaseApplied,
    decimal EmployeeInsurance,
    decimal EmployerInsurance,
    decimal FamilyDeductions,
    decimal TaxableIncome,
    decimal PersonalIncomeTax);

/// <summary>
/// Bộ tính BHXH/BHYT/BHTN (NV 10.5% / DN 21.5%), giảm trừ gia cảnh và
/// biểu thuế TNCN lũy tiến 7 bậc chuẩn Việt Nam + tính lương tăng ca (OT).
/// </summary>
public static class VnPayrollTaxCalculator
{
    public static decimal CalculateOvertimePay(
        decimal hourlyRate,
        IEnumerable<(decimal Hours, decimal Multiplier)> approvedOvertimeEntries)
    {
        if (hourlyRate <= 0m) return 0m;
        decimal total = 0m;
        foreach (var (hours, multiplier) in approvedOvertimeEntries)
        {
            if (hours <= 0m || multiplier <= 0m) continue;
            total += hourlyRate * hours * multiplier;
        }
        return Math.Round(total, 0, MidpointRounding.AwayFromZero);
    }

    public static VnTaxBreakdown Calculate(
        decimal grossTaxableIncome,
        bool hasSocialInsurance,
        decimal? insuranceSalaryBase,
        decimal fallbackBaseSalary,
        int dependentsCount,
        VnTaxPolicyConfig? policy = null)
    {
        policy ??= new VnTaxPolicyConfig();
        var gross = Math.Max(0m, grossTaxableIncome);
        var dependents = Math.Max(0, dependentsCount);

        decimal appliedBase = 0m;
        decimal empIns = 0m;
        decimal erIns = 0m;

        if (hasSocialInsurance)
        {
            var rawBase = insuranceSalaryBase.HasValue && insuranceSalaryBase.Value > 0m
                ? insuranceSalaryBase.Value
                : Math.Max(0m, fallbackBaseSalary);
            appliedBase = policy.InsuranceSalaryCap > 0m
                ? Math.Min(rawBase, policy.InsuranceSalaryCap)
                : rawBase;

            empIns = Math.Round(appliedBase * policy.EmployeeSocialInsuranceRate, 0, MidpointRounding.AwayFromZero);
            erIns = Math.Round(appliedBase * policy.EmployerSocialInsuranceRate, 0, MidpointRounding.AwayFromZero);
        }

        var familyDeductions = policy.PersonalDeduction + (dependents * policy.DependentDeduction);
        var taxableIncome = Math.Max(0m, gross - empIns - familyDeductions);
        var pit = CalculateProgressivePit7Brackets(taxableIncome);

        return new VnTaxBreakdown(
            appliedBase,
            empIns,
            erIns,
            familyDeductions,
            taxableIncome,
            pit);
    }

    /// <summary>
    /// Biểu thuế lũy tiến từng phần 7 bậc theo Luật Thuế TNCN Việt Nam:
    /// Bậc 1: đến 5tr (5%)
    /// Bậc 2: >5tr đến 10tr (10%)
    /// Bậc 3: >10tr đến 18tr (15%)
    /// Bậc 4: >18tr đến 32tr (20%)
    /// Bậc 5: >32tr đến 52tr (25%)
    /// Bậc 6: >52tr đến 80tr (30%)
    /// Bậc 7: >80tr (35%)
    /// </summary>
    public static decimal CalculateProgressivePit7Brackets(decimal taxableIncome)
    {
        if (taxableIncome <= 0m) return 0m;

        decimal tax = 0m;
        decimal remaining = taxableIncome;

        (decimal Cap, decimal Rate)[] brackets =
        [
            (5_000_000m, 0.05m),
            (5_000_000m, 0.10m),   // 5tr -> 10tr
            (8_000_000m, 0.15m),   // 10tr -> 18tr
            (14_000_000m, 0.20m),  // 18tr -> 32tr
            (20_000_000m, 0.25m),  // 32tr -> 52tr
            (28_000_000m, 0.30m),  // 52tr -> 80tr
            (decimal.MaxValue, 0.35m)
        ];

        foreach (var (cap, rate) in brackets)
        {
            if (remaining <= 0m) break;
            var slice = Math.Min(remaining, cap);
            tax += slice * rate;
            remaining -= slice;
        }

        return Math.Round(tax, 0, MidpointRounding.AwayFromZero);
    }
}
