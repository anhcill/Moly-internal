using InternalManagement.Application.Features.CscaInterview.DTOs;
using InternalManagement.Application.Features.CscaInterview.Services;
using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.EntityFrameworkCore;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Integration.DTOs;
using InternalManagement.Application.Features.Integration.Services;
using InternalManagement.Domain.Entities.CscaInterview;
using InternalManagement.Domain.Entities.Fashion;
using InternalManagement.Domain.Entities.HrPayroll;
using InternalManagement.Domain.Entities.Integration;
using InternalManagement.Domain.Enums;

namespace InternalManagement.Infrastructure.Services;

public sealed class BulkImportService : IBulkImportService
{
    private readonly IApplicationDbContext _context;
    private readonly ICurrentUserService _currentUser;

    private readonly ICscaService _csca;

    public BulkImportService(IApplicationDbContext context, ICurrentUserService currentUser, ICscaService csca)
    {
        _csca = csca;
        _context = context;
        _currentUser = currentUser;
    }

    public Task<Result<(byte[] Content, string FileName)>> GenerateTemplateXlsxAsync(string importType, CancellationToken ct = default)
    {
        var type = NormalizeType(importType);
        string[] headers;
        string[] sampleRow;
        string fileName;

        switch (type)
        {
            case "employees":
                headers = ["EmployeeCode", "FullName", "Email", "Phone", "Position", "BaseSalary", "BankName", "BankAccountNumber", "BankAccountHolder"];
                sampleRow = ["MOLY-2699", "Nguyễn Văn Mẫu", "mau@moly.internal", "0909123456", "Giảng viên", "15000000", "MBBank", "0909123456", "NGUYEN VAN MAU"];
                fileName = "MOLY-Mau-Import-NhanSu.xlsx";
                break;
            case "csca-students":
                headers = ["ClassCode", "StudentName", "Email", "Phone", "PaidAmount", "DiscountAmount", "Notes"];
                sampleRow = ["CSCA-2026-01", "Trần Học Viên", "hocvien@gmail.com", "0988111222", "6500000", "0", "Đóng đủ học phí"];
                fileName = "MOLY-Mau-Import-HocVien-CSCA.xlsx";
                break;
            case "products":
                headers = ["ProductCode", "ProductName", "Category", "Sku", "Color", "Size", "CostPrice", "SellingPrice", "InitialStock"];
                sampleRow = ["AO-001", "Áo Sơ Mi Oxford MOLY", "Áo sơ mi", "AO-001-TRANG-M", "Trắng", "M", "220000", "550000", "25"];
                fileName = "MOLY-Mau-Import-SanPham-TonKho.xlsx";
                break;
            case "bank-statement":
                headers = ["TransactionDate", "TransferType", "Amount", "Content", "ReferenceCode", "Gateway", "AccountNumber"];
                sampleRow = ["2026-12-17 10:30:00", "in", "6500000", "CSCA HV001 NGUYEN VAN A DONG HOC PHI", "FT263510001", "MBBank", "0901000001"];
                fileName = "MOLY-Mau-Import-SaoKe-NganHang.xlsx";
                break;
            default:
                return Task.FromResult(Result<(byte[] Content, string FileName)>.Failure(
                    "Loại dữ liệu import không hợp lệ. Hỗ trợ: employees, csca-students, products, bank-statement."));
        }

        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook, true))
        {
            var wbPart = doc.AddWorkbookPart();
            wbPart.Workbook = new Workbook();
            var wsPart = wbPart.AddNewPart<WorksheetPart>();
            var sheetData = new SheetData();
            wsPart.Worksheet = new Worksheet(sheetData);

            var sheets = wbPart.Workbook.AppendChild(new Sheets());
            sheets.Append(new Sheet
            {
                Id = wbPart.GetIdOfPart(wsPart),
                SheetId = 1,
                Name = "ImportData"
            });

            sheetData.Append(BuildRow(1, headers));
            sheetData.Append(BuildRow(2, sampleRow));
            wbPart.Workbook.Save();
        }

        return Task.FromResult(Result<(byte[] Content, string FileName)>.Success((ms.ToArray(), fileName)));
    }

    public async Task<Result<BulkImportPreviewResultDto>> ImportAsync(
        string importType,
        Stream fileStream,
        string fileName,
        bool dryRun = true,
        CancellationToken ct = default)
    {
        var companyId = _currentUser.CompanyId;
        if (!companyId.HasValue)
            return Result<BulkImportPreviewResultDto>.Failure("Không xác định được doanh nghiệp hiện tại.");

        var type = NormalizeType(importType);
        if (type is not ("employees" or "csca-students" or "products" or "bank-statement"))
            return Result<BulkImportPreviewResultDto>.Failure("Loại import không hợp lệ.");

        List<string[]> rows;
        try
        {
            rows = fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
                ? await ReadCsvRowsAsync(fileStream, ct)
                : ReadXlsxRows(fileStream);
        }
        catch (Exception ex)
        {
            return Result<BulkImportPreviewResultDto>.Failure("Không thể đọc file Excel/CSV: " + ex.Message);
        }

        if (rows.Count <= 1)
            return Result<BulkImportPreviewResultDto>.Failure("File import không có dòng dữ liệu nào (chỉ có tiêu đề hoặc trống).");

        var headers = rows[0].Select(h => h.Trim()).ToArray();
        var dataRows = rows.Skip(1).ToList();

        return type switch
        {
            "employees" => await ProcessEmployeesImportAsync(companyId.Value, headers, dataRows, dryRun, ct),
            "csca-students" => await ProcessCscaStudentsImportAsync(companyId.Value, headers, dataRows, dryRun, ct),
            "products" => await ProcessProductsImportAsync(companyId.Value, headers, dataRows, dryRun, ct),
            "bank-statement" => await ProcessBankStatementImportAsync(companyId.Value, headers, dataRows, dryRun, ct),
            _ => Result<BulkImportPreviewResultDto>.Failure("Loại import không hợp lệ.")
        };
    }

    private async Task<Result<BulkImportPreviewResultDto>> ProcessEmployeesImportAsync(
        Guid companyId,
        string[] headers,
        List<string[]> dataRows,
        bool dryRun,
        CancellationToken ct)
    {
        var errors = new List<BulkImportRowErrorDto>();
        var samples = new List<Dictionary<string, string>>();
        var existingCodes = new HashSet<string>(
            await _context.Employees.AsNoTracking()
                .Where(e => e.CompanyId == companyId && !e.IsDeleted)
                .Select(e => e.EmployeeCode)
                .ToListAsync(ct),
            StringComparer.OrdinalIgnoreCase);
        var existingEmails = new HashSet<string>(
            await _context.Employees.AsNoTracking()
                .Where(e => e.CompanyId == companyId && !e.IsDeleted)
                .Select(e => e.Email)
                .ToListAsync(ct),
            StringComparer.OrdinalIgnoreCase);

        var seenCodesInFile = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var validRows = 0;
        var errorRowNums = new HashSet<int>();
        var imported = 0;
        var skipped = 0;

        for (var i = 0; i < dataRows.Count; i++)
        {
            var rowNum = i + 2;
            var r = dataRows[i];
            if (r.All(string.IsNullOrWhiteSpace)) continue;

            var code = GetCell(headers, r, "EmployeeCode", 0).ToUpperInvariant();
            var name = GetCell(headers, r, "FullName", 1);
            var email = GetCell(headers, r, "Email", 2).ToLowerInvariant();
            var phone = GetCell(headers, r, "Phone", 3);
            var pos = GetCell(headers, r, "Position", 4);
            var salaryStr = GetCell(headers, r, "BaseSalary", 5);
            var bankName = GetCell(headers, r, "BankName", 6);
            var bankAcc = GetCell(headers, r, "BankAccountNumber", 7);
            var bankHolder = GetCell(headers, r, "BankAccountHolder", 8);

            var rowValid = true;
            if (string.IsNullOrWhiteSpace(code))
            {
                errors.Add(new(rowNum, "EmployeeCode", "Thiếu mã nhân viên", code));
                rowValid = false;
            }
            if (string.IsNullOrWhiteSpace(name))
            {
                errors.Add(new(rowNum, "FullName", "Thiếu họ tên nhân viên", name));
                rowValid = false;
            }
            if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            {
                errors.Add(new(rowNum, "Email", "Email không hợp lệ", email));
                rowValid = false;
            }

            decimal salary = 0m;
            if (!string.IsNullOrWhiteSpace(salaryStr) && (!TryParseDecimal(salaryStr, out salary) || salary < 0m))
            {
                errors.Add(new(rowNum, "BaseSalary", "Lương cơ bản phải là số >= 0", salaryStr));
                rowValid = false;
            }

            if (!rowValid)
            {
                errorRowNums.Add(rowNum);
                continue;
            }

            validRows++;
            if (samples.Count < 10)
            {
                samples.Add(new Dictionary<string, string>
                {
                    ["EmployeeCode"] = code,
                    ["FullName"] = name,
                    ["Email"] = email,
                    ["BaseSalary"] = salary.ToString("N0", CultureInfo.InvariantCulture)
                });
            }

            if (existingCodes.Contains(code) || existingEmails.Contains(email) || !seenCodesInFile.Add(code))
            {
                skipped++;
                continue;
            }

            if (!dryRun)
            {
                _context.Employees.Add(new Employee
                {
                    CompanyId = companyId,
                    BusinessUnitId = _currentUser.BusinessUnitId,
                    EmployeeCode = code,
                    FullName = name,
                    Email = email,
                    Phone = string.IsNullOrWhiteSpace(phone) ? null : phone,
                    Position = string.IsNullOrWhiteSpace(pos) ? null : pos,
                    BaseSalary = salary,
                    EmploymentType = EmploymentType.FULL_TIME,
                    BankName = string.IsNullOrWhiteSpace(bankName) ? null : bankName,
                    BankAccountNumber = string.IsNullOrWhiteSpace(bankAcc) ? null : bankAcc,
                    BankAccountHolder = string.IsNullOrWhiteSpace(bankHolder) ? null : bankHolder.ToUpperInvariant(),
                    Status = "Active",
                    JoinedDate = DateTime.UtcNow,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = _currentUser.Username ?? "bulk-import"
                });
                existingCodes.Add(code);
                existingEmails.Add(email);
                imported++;
            }
        }

        if (!dryRun && imported > 0)
            await _context.SaveChangesAsync(ct);

        return Result<BulkImportPreviewResultDto>.Success(new BulkImportPreviewResultDto(
            "employees", dryRun, validRows + errorRowNums.Count, validRows, errorRowNums.Count, imported, skipped, errors, samples));
    }

    private async Task<Result<BulkImportPreviewResultDto>> ProcessCscaStudentsImportAsync(
        Guid companyId,
        string[] headers,
        List<string[]> dataRows,
        bool dryRun,
        CancellationToken ct)
    {
        var errors = new List<BulkImportRowErrorDto>();
        var samples = new List<Dictionary<string, string>>();
        var classesByCode = await _context.CscaClasses
            .AsNoTracking()
            .Where(c => c.CompanyId == companyId && !c.IsDeleted)
            .ToDictionaryAsync(c => c.Code, StringComparer.OrdinalIgnoreCase, ct);

        static IEnumerable<string> Keys(Guid id, string name, string? email, string? phone)
        {
            var mail = CscaService.NormalizeStudentEmail(email);
            var number = CscaService.NormalizeStudentPhone(phone);
            if (mail is not null) yield return $"{id}:mail:{mail}";
            if (number is not null) yield return $"{id}:phone:{number}";
            if (mail is null && number is null) yield return $"{id}:name:{name.Trim()}";
        }

        var contacts = await _context.CscaClassStudents.AsNoTracking()
            .Where(s => s.Class.CompanyId == companyId && !s.Class.IsDeleted)
            .Select(s => new { s.ClassId, s.StudentName, s.Email, s.PhoneNumber }).ToListAsync(ct);
        var existingKeys = contacts.SelectMany(s => Keys(s.ClassId, s.StudentName, s.Email, s.PhoneNumber))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var validRows = 0;
        var errorRowNums = new HashSet<int>();
        var imported = 0;
        var skipped = 0;

        for (var i = 0; i < dataRows.Count; i++)
        {
            var rowNum = i + 2;
            var r = dataRows[i];
            if (r.All(string.IsNullOrWhiteSpace)) continue;

            var classCode = GetCell(headers, r, "ClassCode", 0);
            var studentName = GetCell(headers, r, "StudentName", 1);
            var email = GetCell(headers, r, "Email", 2);
            var phone = GetCell(headers, r, "Phone", 3);
            var paidStr = GetCell(headers, r, "PaidAmount", 4);
            var discountStr = GetCell(headers, r, "DiscountAmount", 5);
            var notes = GetCell(headers, r, "Notes", 6);

            var rowValid = true;
            if (!classesByCode.TryGetValue(classCode, out var cscaClass))
            {
                errors.Add(new(rowNum, "ClassCode", $"Không tìm thấy mã lớp CSCA '{classCode}'", classCode));
                rowValid = false;
            }
            if (string.IsNullOrWhiteSpace(studentName))
            {
                errors.Add(new(rowNum, "StudentName", "Thiếu tên học viên", studentName));
                rowValid = false;
            }

            decimal paid = 0m;
            if (!string.IsNullOrWhiteSpace(paidStr) && (!TryParseDecimal(paidStr, out paid) || paid < 0m))
            {
                errors.Add(new(rowNum, "PaidAmount", "Số tiền đã đóng không hợp lệ", paidStr));
                rowValid = false;
            }

            decimal discount = 0m;
            if (!string.IsNullOrWhiteSpace(discountStr) && (!TryParseDecimal(discountStr, out discount) || discount < 0m))
            {
                errors.Add(new(rowNum, "DiscountAmount", "Số tiền giảm học phí không hợp lệ", discountStr));
                rowValid = false;
            }

            if (!rowValid || cscaClass is null)
            {
                errorRowNums.Add(rowNum);
                continue;
            }

            var payable = cscaClass.IsTrial ? 0m : Math.Max(0m, cscaClass.TuitionFee - discount);
            var status = paid >= payable ? PaymentStatus.Paid : paid > 0 ? PaymentStatus.Partial : PaymentStatus.Pending;
            var error = CscaService.ValidateEnrollmentPayment(cscaClass, paid, discount, status);
            if (error is not null)
            {
                errors.Add(new(rowNum, discount > cscaClass.TuitionFee ? "DiscountAmount" : "PaidAmount", error,
                    discount > cscaClass.TuitionFee ? discountStr : paidStr));
                errorRowNums.Add(rowNum);
                continue;
            }

            var keys = Keys(cscaClass.Id, studentName, email, phone).ToArray();
            if (keys.Any(existingKeys.Contains))
            {
                validRows++;
                skipped++;
                continue;
            }

            if (!dryRun)
            {
                var result = await _csca.EnrollStudentAsync(cscaClass.Id, new EnrollStudentRequest(
                    studentName, email, phone, paid, status,
                    string.IsNullOrWhiteSpace(notes) ? "Nhập hàng loạt từ Excel" : notes,
                    DiscountAmount: discount), ct);
                if (!result.Succeeded)
                {
                    errors.Add(new(rowNum, "StudentName", result.Errors.First(), studentName));
                    errorRowNums.Add(rowNum);
                    continue;
                }
                imported++;
            }
            existingKeys.UnionWith(keys);
            validRows++;
            if (samples.Count < 10)
                samples.Add(new Dictionary<string, string>
                {
                    ["ClassCode"] = classCode,
                    ["StudentName"] = studentName,
                    ["PaidAmount"] = paid.ToString("N0", CultureInfo.InvariantCulture)
                });
        }

        return Result<BulkImportPreviewResultDto>.Success(new BulkImportPreviewResultDto(
            "csca-students", dryRun, validRows + errorRowNums.Count, validRows, errorRowNums.Count, imported, skipped, errors, samples));
    }

    private async Task<Result<BulkImportPreviewResultDto>> ProcessProductsImportAsync(
        Guid companyId,
        string[] headers,
        List<string[]> dataRows,
        bool dryRun,
        CancellationToken ct)
    {
        var errors = new List<BulkImportRowErrorDto>();
        var samples = new List<Dictionary<string, string>>();

        var existingProducts = await _context.Products
            .Where(p => p.CompanyId == companyId && !p.IsDeleted)
            .ToDictionaryAsync(p => p.Code, StringComparer.OrdinalIgnoreCase, ct);
        var existingSkus = new HashSet<string>(
            await _context.ProductVariants.AsNoTracking()
                .Include(v => v.Product)
                .Where(v => v.Product.CompanyId == companyId && !v.Product.IsDeleted)
                .Select(v => v.Sku)
                .ToListAsync(ct),
            StringComparer.OrdinalIgnoreCase);

        var defaultWarehouse = await _context.Warehouses
            .FirstOrDefaultAsync(w => w.CompanyId == companyId && w.IsActive, ct);

        var validRows = 0;
        var errorRowNums = new HashSet<int>();
        var imported = 0;
        var skipped = 0;

        for (var i = 0; i < dataRows.Count; i++)
        {
            var rowNum = i + 2;
            var r = dataRows[i];
            if (r.All(string.IsNullOrWhiteSpace)) continue;

            var pCode = GetCell(headers, r, "ProductCode", 0).ToUpperInvariant();
            var pName = GetCell(headers, r, "ProductName", 1);
            var cat = GetCell(headers, r, "Category", 2);
            var sku = GetCell(headers, r, "Sku", 3).ToUpperInvariant();
            var color = GetCell(headers, r, "Color", 4);
            var size = GetCell(headers, r, "Size", 5);
            var costStr = GetCell(headers, r, "CostPrice", 6);
            var sellStr = GetCell(headers, r, "SellingPrice", 7);
            var stockStr = GetCell(headers, r, "InitialStock", 8);

            var rowValid = true;
            if (string.IsNullOrWhiteSpace(pCode) || string.IsNullOrWhiteSpace(pName))
            {
                errors.Add(new(rowNum, "ProductCode", "Thiếu mã hoặc tên sản phẩm", pCode));
                rowValid = false;
            }
            if (string.IsNullOrWhiteSpace(sku))
            {
                errors.Add(new(rowNum, "Sku", "Thiếu mã SKU biến thể", sku));
                rowValid = false;
            }
            if (!TryParseDecimal(costStr, out var cost) || cost < 0m)
            {
                errors.Add(new(rowNum, "CostPrice", "Giá vốn không hợp lệ", costStr));
                rowValid = false;
            }
            if (!TryParseDecimal(sellStr, out var sell) || sell < 0m)
            {
                errors.Add(new(rowNum, "SellingPrice", "Giá bán không hợp lệ", sellStr));
                rowValid = false;
            }
            int stock = 0;
            if (!string.IsNullOrWhiteSpace(stockStr) && (!int.TryParse(stockStr, NumberStyles.Any, CultureInfo.InvariantCulture, out stock) || stock < 0))
            {
                errors.Add(new(rowNum, "InitialStock", "Tồn đầu kỳ phải là số nguyên >= 0", stockStr));
                rowValid = false;
            }

            if (!rowValid)
            {
                errorRowNums.Add(rowNum);
                continue;
            }

            validRows++;
            if (samples.Count < 10)
            {
                samples.Add(new Dictionary<string, string>
                {
                    ["ProductCode"] = pCode,
                    ["Sku"] = sku,
                    ["SellingPrice"] = sell.ToString("N0", CultureInfo.InvariantCulture),
                    ["InitialStock"] = stock.ToString(CultureInfo.InvariantCulture)
                });
            }

            if (!existingSkus.Add(sku))
            {
                skipped++;
                continue;
            }

            if (!dryRun)
            {
                if (!existingProducts.TryGetValue(pCode, out var product))
                {
                    product = new Product
                    {
                        CompanyId = companyId,
                        BusinessUnitId = _currentUser.BusinessUnitId,
                        Code = pCode,
                        Name = pName,
                        Category = string.IsNullOrWhiteSpace(cat) ? "Thời trang" : cat,
                        IsActive = true,
                        CreatedAt = DateTime.UtcNow,
                        CreatedBy = _currentUser.Username ?? "bulk-import"
                    };
                    _context.Products.Add(product);
                    existingProducts[pCode] = product;
                }

                var variant = new ProductVariant
                {
                    ProductId = product.Id,
                    Product = product,
                    Sku = sku,
                    Color = string.IsNullOrWhiteSpace(color) ? null : color,
                    Size = string.IsNullOrWhiteSpace(size) ? null : size,
                    CostPrice = cost,
                    SellingPrice = sell,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = _currentUser.Username ?? "bulk-import"
                };
                _context.ProductVariants.Add(variant);

                if (stock > 0 && defaultWarehouse is not null)
                {
                    _context.InventoryBalances.Add(new InventoryBalance
                    {
                        CompanyId = companyId,
                        BusinessUnitId = _currentUser.BusinessUnitId,
                        WarehouseId = defaultWarehouse.Id,
                        ProductVariantId = variant.Id,
                        OnHandQuantity = stock,
                        LastUpdated = DateTime.UtcNow
                    });
                    _context.InventoryMovements.Add(new InventoryMovement
                    {
                        CompanyId = companyId,
                        BusinessUnitId = _currentUser.BusinessUnitId,
                        WarehouseId = defaultWarehouse.Id,
                        ProductVariantId = variant.Id,
                        MovementType = InventoryMovementType.StockAdjustment,
                        QuantityDelta = stock,
                        UnitCost = cost,
                        ReferenceType = "BulkImport",
                        MovementDate = DateTime.UtcNow,
                        Notes = "Nhập tồn đầu kỳ hàng loạt từ Excel"
                    });
                }

                imported++;
            }
        }

        if (!dryRun && imported > 0)
            await _context.SaveChangesAsync(ct);

        return Result<BulkImportPreviewResultDto>.Success(new BulkImportPreviewResultDto(
            "products", dryRun, validRows + errorRowNums.Count, validRows, errorRowNums.Count, imported, skipped, errors, samples));
    }

    private async Task<Result<BulkImportPreviewResultDto>> ProcessBankStatementImportAsync(
        Guid companyId,
        string[] headers,
        List<string[]> dataRows,
        bool dryRun,
        CancellationToken ct)
    {
        var errors = new List<BulkImportRowErrorDto>();
        var samples = new List<Dictionary<string, string>>();

        var existingRefs = new HashSet<string>(
            await _context.SePayBankTransactions.AsNoTracking()
                .Where(t => !string.IsNullOrEmpty(t.ReferenceCode))
                .Select(t => $"{t.ReferenceCode}:{t.TransferAmount:0.##}")
                .ToListAsync(ct),
            StringComparer.OrdinalIgnoreCase);

        var validRows = 0;
        var errorRowNums = new HashSet<int>();
        var imported = 0;
        var skipped = 0;

        for (var i = 0; i < dataRows.Count; i++)
        {
            var rowNum = i + 2;
            var r = dataRows[i];
            if (r.All(string.IsNullOrWhiteSpace)) continue;

            var dateStr = GetCell(headers, r, "TransactionDate", 0);
            var typeStr = GetCell(headers, r, "TransferType", 1).ToLowerInvariant();
            var amountStr = GetCell(headers, r, "Amount", 2);
            var content = GetCell(headers, r, "Content", 3);
            var refCode = GetCell(headers, r, "ReferenceCode", 4);
            var gateway = GetCell(headers, r, "Gateway", 5);
            var accNum = GetCell(headers, r, "AccountNumber", 6);

            var rowValid = true;
            if (!DateTime.TryParse(dateStr, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var txDate))
            {
                errors.Add(new(rowNum, "TransactionDate", "Ngày giao dịch không hợp lệ", dateStr));
                rowValid = false;
            }
            if (typeStr is not ("in" or "out"))
            {
                errors.Add(new(rowNum, "TransferType", "Loại giao dịch phải là 'in' hoặc 'out'", typeStr));
                rowValid = false;
            }
            if (!TryParseDecimal(amountStr, out var amount) || amount <= 0m)
            {
                errors.Add(new(rowNum, "Amount", "Số tiền giao dịch phải > 0", amountStr));
                rowValid = false;
            }

            if (!rowValid)
            {
                errorRowNums.Add(rowNum);
                continue;
            }

            validRows++;
            if (samples.Count < 10)
            {
                samples.Add(new Dictionary<string, string>
                {
                    ["TransactionDate"] = txDate.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    ["TransferType"] = typeStr,
                    ["Amount"] = amount.ToString("N0", CultureInfo.InvariantCulture),
                    ["ReferenceCode"] = refCode
                });
            }

            var dedupKey = string.IsNullOrWhiteSpace(refCode) ? null : $"{refCode}:{amount:0.##}";
            if (dedupKey is not null && !existingRefs.Add(dedupKey))
            {
                skipped++;
                continue;
            }

            if (!dryRun)
            {
                _context.SePayBankTransactions.Add(new SePayBankTransaction
                {
                    SePayId = Random.Shared.NextInt64(10_000_000, 999_999_999),
                    CompanyId = companyId,
                    TransferType = typeStr,
                    TransferAmount = amount,
                    Gateway = string.IsNullOrWhiteSpace(gateway) ? "BankStatement" : gateway,
                    AccountNumber = accNum,
                    ReferenceCode = string.IsNullOrWhiteSpace(refCode) ? $"IMP-{rowNum}-{Guid.NewGuid():N}"[..20] : refCode,
                    Content = content,
                    TransactionDateUtc = txDate.Kind == DateTimeKind.Utc ? txDate : DateTime.SpecifyKind(txDate, DateTimeKind.Utc),
                    ReceivedAtUtc = DateTime.UtcNow
                });
                imported++;
            }
        }

        if (!dryRun && imported > 0)
            await _context.SaveChangesAsync(ct);

        return Result<BulkImportPreviewResultDto>.Success(new BulkImportPreviewResultDto(
            "bank-statement", dryRun, validRows + errorRowNums.Count, validRows, errorRowNums.Count, imported, skipped, errors, samples));
    }

    // ── Spreadsheet / CSV Parsers ──

    private static List<string[]> ReadXlsxRows(Stream stream)
    {
        var result = new List<string[]>();
        using var doc = SpreadsheetDocument.Open(stream, false);
        var wbPart = doc.WorkbookPart ?? throw new InvalidOperationException("Workbook không hợp lệ.");
        var sheet = wbPart.Workbook.Descendants<Sheet>().FirstOrDefault() ?? throw new InvalidOperationException("Không tìm thấy sheet dữ liệu.");
        var wsPart = (WorksheetPart)wbPart.GetPartById(sheet.Id!);
        var sharedStrings = wbPart.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>()
            .Select(s => s.InnerText).ToArray() ?? [];

        foreach (var row in wsPart.Worksheet.Descendants<Row>())
        {
            var cells = row.Elements<Cell>().ToList();
            if (cells.Count == 0) continue;

            var values = new List<string>();
            var expectedCol = 0;
            foreach (var cell in cells)
            {
                var colIdx = GetColumnIndex(cell.CellReference?.Value);
                while (colIdx > expectedCol)
                {
                    values.Add(string.Empty);
                    expectedCol++;
                }

                values.Add(ReadCellValue(cell, sharedStrings));
                expectedCol++;
            }

            result.Add(values.ToArray());
        }

        return result;
    }

    private static async Task<List<string[]>> ReadCsvRowsAsync(Stream stream, CancellationToken ct)
    {
        var result = new List<string[]>();
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        string? line;
        while ((line = await reader.ReadLineAsync(ct)) is not null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            result.Add(SplitCsvLine(line));
        }
        return result;
    }

    private static string[] SplitCsvLine(string line)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;
        var sep = line.Contains(',') ? ',' : ';';

        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    sb.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (ch == sep && !inQuotes)
            {
                list.Add(sb.ToString().Trim());
                sb.Clear();
            }
            else
            {
                sb.Append(ch);
            }
        }
        list.Add(sb.ToString().Trim());
        return list.ToArray();
    }

    private static string ReadCellValue(Cell cell, string[] sharedStrings)
    {
        if (cell.DataType?.Value == CellValues.SharedString)
        {
            if (int.TryParse(cell.CellValue?.Text, out var idx) && idx >= 0 && idx < sharedStrings.Length)
                return sharedStrings[idx].Trim();
            return string.Empty;
        }
        if (cell.DataType?.Value == CellValues.InlineString)
            return cell.InlineString?.InnerText?.Trim() ?? string.Empty;

        return cell.CellValue?.Text?.Trim() ?? cell.InnerText?.Trim() ?? string.Empty;
    }

    private static int GetColumnIndex(string? cellRef)
    {
        if (string.IsNullOrWhiteSpace(cellRef)) return 0;
        var idx = 0;
        foreach (var ch in cellRef)
        {
            if (!char.IsLetter(ch)) break;
            idx = idx * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
        }
        return Math.Max(0, idx - 1);
    }

    private static Row BuildRow(uint rowIndex, string[] values)
    {
        var row = new Row { RowIndex = rowIndex };
        for (var i = 0; i < values.Length; i++)
        {
            row.Append(new Cell
            {
                CellReference = $"{(char)('A' + i)}{rowIndex}",
                DataType = CellValues.InlineString,
                InlineString = new InlineString(new Text(values[i]))
            });
        }
        return row;
    }

    private static string GetCell(string[] headers, string[] row, string colName, int fallbackIndex)
    {
        for (var i = 0; i < headers.Length; i++)
        {
            if (string.Equals(headers[i], colName, StringComparison.OrdinalIgnoreCase))
                return i < row.Length ? row[i].Trim() : string.Empty;
        }
        return fallbackIndex < row.Length ? row[fallbackIndex].Trim() : string.Empty;
    }

    private static bool TryParseDecimal(string raw, out decimal val)
    {
        var cleaned = raw.Replace(" ", "").Replace(",", "").Replace("đ", "").Replace("VND", "").Trim();
        return decimal.TryParse(cleaned, NumberStyles.Any, CultureInfo.InvariantCulture, out val);
    }

    private static string NormalizeType(string? raw) => (raw ?? string.Empty).Trim().ToLowerInvariant();
}
