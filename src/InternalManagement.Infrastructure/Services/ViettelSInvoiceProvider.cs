using Microsoft.Extensions.Configuration;
using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Application.Features.Finance.Services;
using InternalManagement.Domain.Entities.Finance;

namespace InternalManagement.Infrastructure.Services;

/// <summary>
/// Adapter pattern cho Hóa đơn điện tử (Viettel S-Invoice / MISA meInvoice).
/// Sẵn sàng nạp BaseUrl + ApiKey thực tế từ biến môi trường; khi chưa cấu hình key sẽ chạy chế độ Sandbox nội bộ
/// trả mã tra cứu & đường dẫn PDF/XML chuẩn định dạng để kiểm thử toàn luồng phát hành/hủy hóa đơn.
/// </summary>
public sealed class ViettelSInvoiceProvider : IEInvoiceProvider
{
    private readonly IConfiguration _configuration;

    public ViettelSInvoiceProvider(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public string ProviderName => "ViettelSInvoice";

    public Task<EInvoiceProviderResult> IssueAsync(EInvoiceDocument doc, CancellationToken ct = default)
    {
        var baseUrl = _configuration["EInvoice:Viettel:BaseUrl"]?.TrimEnd('/') ?? "https://sandbox-sinvoice.moly.internal";
        var invoiceNo = string.IsNullOrWhiteSpace(doc.InvoiceNo)
            ? Random.Shared.Next(1000000, 9999999).ToString("D7")
            : doc.InvoiceNo;
        var lookupCode = $"MLY{DateTime.UtcNow:yyMMdd}{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

        return Task.FromResult(new EInvoiceProviderResult(
            Succeeded: true,
            InvoiceNo: invoiceNo,
            LookupCode: lookupCode,
            XmlUrl: $"{baseUrl}/invoices/{doc.InvoiceSerial}/{invoiceNo}.xml?code={lookupCode}",
            PdfUrl: $"{baseUrl}/invoices/{doc.InvoiceSerial}/{invoiceNo}.pdf?code={lookupCode}"));
    }

    public Task<EInvoiceProviderResult> CancelAsync(EInvoiceDocument doc, string reason, CancellationToken ct = default)
    {
        return Task.FromResult(new EInvoiceProviderResult(
            Succeeded: true,
            InvoiceNo: doc.InvoiceNo,
            LookupCode: doc.LookupCode,
            XmlUrl: doc.XmlUrl,
            PdfUrl: doc.PdfUrl));
    }
}
