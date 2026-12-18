using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Security;
using InternalManagement.Domain.Entities.Identity;
using InternalManagement.Domain.Entities.Fashion;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Infrastructure.Persistence;

public partial class DatabaseSeeder
{
    private async Task SeedCompanyAndBusinessUnitsAsync(CancellationToken ct)
    {
        var company = await _context.Companies.FirstOrDefaultAsync(c => c.Code == "MOLI", ct);
        if (company == null)
        {
            company = new Company
            {
                Code = "MOLI",
                Name = "MOLI Group",
                TaxNumber = "0109998888",
                Address = "Hà Nội, Việt Nam",
                IsActive = true
            };
            _context.Companies.Add(company);
            await _context.SaveChangesAsync(ct);
        }

        var bus = new[]
        {
            ("EDTECH", "MOLI EdTech", "Nền tảng học tập & thi trực tuyến EdTech"),
            ("CSCA", "MOLI CSCA Academy", "Học viện đào tạo CSCA Online"),
            ("INTERVIEW", "MOLI Mock Interview", "Dịch vụ phỏng vấn thử & hướng nghiệp"),
            ("FASHION", "MOLI Fashion & Retail", "Thời trang & Bán lẻ đa kênh"),
            ("HQ", "MOLI Headquarter", "Trụ sở chính & Vận hành chung")
        };

        foreach (var (code, name, desc) in bus)
        {
            if (!await _context.BusinessUnits.AnyAsync(b => b.CompanyId == company.Id && b.Code == code, ct))
            {
                _context.BusinessUnits.Add(new BusinessUnit
                {
                    CompanyId = company.Id,
                    Code = code,
                    Name = name,
                    Description = desc,
                    IsActive = true
                });
            }
        }

        var depts = new[]
        {
            ("BOD", "Ban Giám Đốc"),
            ("TECH", "Phòng Công Nghệ"),
            ("HR", "Phòng Nhân Sự"),
            ("ACC", "Phòng Kế Toán & Tài Chính"),
            ("ACAD", "Phòng Học Thuật & Đào Tạo"),
            ("WH", "Phòng Kho Vận & Chuỗi Cung Ứng"),
            ("CS", "Phòng Chăm Sóc Khách Hàng")
        };

        foreach (var (code, name) in depts)
        {
            if (!await _context.Departments.AnyAsync(d => d.CompanyId == company.Id && d.Code == code, ct))
            {
                _context.Departments.Add(new Department
                {
                    CompanyId = company.Id,
                    Code = code,
                    Name = name
                });
            }
        }

        if (!await _context.Branches.AnyAsync(b => b.CompanyId == company.Id && b.Code == "HQ", ct))
        {
            _context.Branches.Add(new Branch
            {
                CompanyId = company.Id,
                Code = "HQ",
                Name = "Trụ sở chính Hà Nội",
                Address = company.Address ?? "Hà Nội, Việt Nam",
                PhoneNumber = "0901000001",
                Email = "contact@moly.vn",
                ManagerName = "Admin Tổng MOLY",
                IsHeadquarters = true,
                IsActive = true
            });
        }

        if (!await _context.TenantSettings.AnyAsync(t => t.CompanyId == company.Id, ct))
        {
            _context.TenantSettings.Add(new TenantSetting
            {
                CompanyId = company.Id,
                BrandName = "MOLY Group",
                PrimaryColor = "#4F46E5",
                Timezone = "Asia/Ho_Chi_Minh",
                CurrencyCode = "VND",
                PhoneNumber = "0901000001",
                Email = "contact@moly.vn",
                Website = "https://csca-moli.studio",
                InvoiceFooterNote = "Cảm ơn quý khách hàng và đối tác đã đồng hành cùng MOLY."
            });
        }

        foreach (var module in InternalManagement.Domain.Common.TenantModules.Catalog)
        {
            if (!await _context.CompanyModules.AnyAsync(m => m.CompanyId == company.Id && m.ModuleCode == module.Code, ct))
            {
                _context.CompanyModules.Add(new CompanyModule
                {
                    CompanyId = company.Id,
                    ModuleCode = module.Code,
                    IsEnabled = module.DefaultEnabled
                });
            }
        }

        await SeedSaasPlansAndSubscriptionAsync(company, ct);
        await _context.SaveChangesAsync(ct);
    }

    private async Task SeedSaasPlansAndSubscriptionAsync(Company company, CancellationToken ct)
    {
        var allModulesJson = "[\"EDTECH_CSCA\",\"FASHION_RETAIL\",\"HR_PAYROLL\",\"FINANCE_PRO\",\"CRM\"]";
        var starterModulesJson = "[\"EDTECH_CSCA\",\"HR_PAYROLL\",\"FINANCE_PRO\"]";
        var freeModulesJson = "[\"EDTECH_CSCA\",\"HR_PAYROLL\"]";

        var planSeeds = new[]
        {
            new InternalManagement.Domain.Entities.Saas.SaasPlan
            {
                Code = "FREE",
                Name = "Miễn phí (Free)",
                Description = "Dùng thử trải nghiệm quy trình vận hành cơ bản cho nhóm nhỏ.",
                MonthlyPrice = 0m,
                YearlyPrice = 0m,
                MaxUsers = 3,
                MaxEmployees = 5,
                MaxClasses = 5,
                MaxStorageMb = 256,
                IncludedModulesJson = freeModulesJson,
                SortOrder = 1,
                IsActive = true
            },
            new InternalManagement.Domain.Entities.Saas.SaasPlan
            {
                Code = "STARTER",
                Name = "Khởi nghiệp (Starter)",
                Description = "Phù hợp trung tâm đào tạo & đội ngũ đang mở rộng (tối đa 20 nhân sự).",
                MonthlyPrice = 490_000m,
                YearlyPrice = 4_900_000m,
                MaxUsers = 10,
                MaxEmployees = 20,
                MaxClasses = 30,
                MaxStorageMb = 2048,
                IncludedModulesJson = starterModulesJson,
                SortOrder = 2,
                IsActive = true
            },
            new InternalManagement.Domain.Entities.Saas.SaasPlan
            {
                Code = "PRO",
                Name = "Chuyên nghiệp (Pro)",
                Description = "Đầy đủ toàn bộ 5 phân hệ ERP (EdTech, Thời trang, HR, Tài chính, CRM).",
                MonthlyPrice = 1_490_000m,
                YearlyPrice = 14_900_000m,
                MaxUsers = 50,
                MaxEmployees = 150,
                MaxClasses = 200,
                MaxStorageMb = 10240,
                IncludedModulesJson = allModulesJson,
                SortOrder = 3,
                IsActive = true
            },
            new InternalManagement.Domain.Entities.Saas.SaasPlan
            {
                Code = "ENTERPRISE",
                Name = "Doanh nghiệp (Enterprise)",
                Description = "Hạn mức quy mô lớn, đa chi nhánh không giới hạn và hỗ trợ ưu tiên 24/7.",
                MonthlyPrice = 3_990_000m,
                YearlyPrice = 39_900_000m,
                MaxUsers = 500,
                MaxEmployees = 1000,
                MaxClasses = 2000,
                MaxStorageMb = 102400,
                IncludedModulesJson = allModulesJson,
                SortOrder = 4,
                IsActive = true
            }
        };

        foreach (var seed in planSeeds)
        {
            if (!await _context.SaasPlans.AnyAsync(p => p.Code == seed.Code, ct))
            {
                _context.SaasPlans.Add(seed);
            }
        }

        await _context.SaveChangesAsync(ct);

        if (!await _context.TenantSubscriptions.AnyAsync(s => s.CompanyId == company.Id, ct))
        {
            var enterprisePlan = await _context.SaasPlans.FirstAsync(p => p.Code == "ENTERPRISE", ct);
            _context.TenantSubscriptions.Add(new InternalManagement.Domain.Entities.Saas.TenantSubscription
            {
                CompanyId = company.Id,
                PlanId = enterprisePlan.Id,
                BillingCycle = "Yearly",
                Status = "Active",
                CurrentPeriodStart = DateTime.UtcNow,
                CurrentPeriodEnd = DateTime.UtcNow.AddYears(2),
                AutoRenew = true,
                Notes = "Gói Enterprise nội bộ mặc định của MOLY Group"
            });
        }
    }

}
