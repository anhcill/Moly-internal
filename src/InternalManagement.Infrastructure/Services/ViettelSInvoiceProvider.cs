using InternalManagement.Application.Features.Finance.DTOs;
using InternalManagement.Application.Features.Finance.Services;
using InternalManagement.Domain.Entities.Finance;

namespace InternalManagement.Infrastructure.Services;

// Simulation is deliberately limited to the integration-test host.
public sealed class ViettelSInvoiceProvider(Microsoft.Extensions.Hosting.IHostEnvironment environment) : IEInvoiceProvider
{
    private static Task<EInvoiceProviderResult> Unavailable() =>
        Task.FromResult(new EInvoiceProviderResult(false, null, null, null, null,
            "Chưa kết nối Viettel S-Invoice thật. Không thể phát hành hoặc hủy hóa đơn."));

    public string ProviderName => "ViettelSInvoice";

    public Task<EInvoiceProviderResult> IssueAsync(EInvoiceDocument doc, CancellationToken ct = default)
    {
        if (environment.EnvironmentName != "Testing") return Unavailable();
        const string baseUrl = "https://sandbox-sinvoice.moly.invalid";
        var invoiceNo = string.IsNullOrWhiteSpace(doc.InvoiceNo)
            ? Random.Shared.Next(1000000, 9999999).ToString("D7")
            : doc.InvoiceNo;
        var lookupCode = $"TEST-{DateTime.UtcNow:yyMMdd}{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

        return Task.FromResult(new EInvoiceProviderResult(
            Succeeded: true,
            InvoiceNo: invoiceNo,
            LookupCode: lookupCode,
            XmlUrl: $"{baseUrl}/invoices/{doc.InvoiceSerial}/{invoiceNo}.xml?code={lookupCode}",
            PdfUrl: $"{baseUrl}/invoices/{doc.InvoiceSerial}/{invoiceNo}.pdf?code={lookupCode}"));
    }

    public Task<EInvoiceProviderResult> CancelAsync(EInvoiceDocument doc, string reason, CancellationToken ct = default)
    {
        if (environment.EnvironmentName != "Testing") return Unavailable();
        return Task.FromResult(new EInvoiceProviderResult(
            Succeeded: true,
            InvoiceNo: doc.InvoiceNo,
            LookupCode: doc.LookupCode,
            XmlUrl: doc.XmlUrl,
            PdfUrl: doc.PdfUrl));
    }
}
