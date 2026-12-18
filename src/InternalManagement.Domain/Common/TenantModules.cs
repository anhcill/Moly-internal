namespace InternalManagement.Domain.Common;

public sealed record TenantModuleDefinition(string Code, string Name, string Description, bool DefaultEnabled = true);

public static class TenantModules
{
    public const string EdTechCsca = "EDTECH_CSCA";
    public const string FashionRetail = "FASHION_RETAIL";
    public const string HrPayroll = "HR_PAYROLL";
    public const string FinancePro = "FINANCE_PRO";
    public const string Crm = "CRM";

    public static readonly IReadOnlyList<TenantModuleDefinition> Catalog =
    [
        new(
            EdTechCsca,
            "Công nghệ - Giáo dục & CSCA",
            "Khóa học, lớp học CSCA, lịch giảng dạy, ngân hàng đề, Mock Interview và đồng bộ Web CSCA.",
            DefaultEnabled: true),
        new(
            FashionRetail,
            "Thời trang, Kho & Bán lẻ",
            "Danh mục sản phẩm, biến thể SKU, nhà cung cấp, phiếu nhập kho, sản xuất định mức và đơn hàng.",
            DefaultEnabled: true),
        new(
            HrPayroll,
            "Nhân sự, Chấm công & Tiền lương",
            "Hồ sơ nhân sự & CV, chấm công, kỳ lương, phiếu lương tự động và chi trả ngân hàng SePay.",
            DefaultEnabled: true),
        new(
            FinancePro,
            "Tài chính, Sổ quỹ & Kế toán",
            "Quản trị dòng tiền, công nợ học viên, lương giáo viên, quỹ tiền mặt/ngân hàng và hòa vốn.",
            DefaultEnabled: true),
        new(
            Crm,
            "CRM & Phễu bán hàng",
            "Quản lý khách hàng tiềm năng (Lead), lịch sử tư vấn và tỷ lệ chuyển đổi học viên/đơn hàng.",
            DefaultEnabled: true)
    ];

    public static readonly HashSet<string> ValidCodes = new(
        Catalog.Select(m => m.Code),
        StringComparer.OrdinalIgnoreCase);
}
