using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Query;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Features.CscaInterview.Services;
using InternalManagement.Application.Features.Fashion.Services;
using InternalManagement.Application.Features.Finance.Services;
using InternalManagement.Application.Features.HrPayroll.Services;
using InternalManagement.Domain.Common;
using InternalManagement.Domain.Entities.Identity;
using InternalManagement.Domain.Entities.Integration;
using InternalManagement.Domain.Entities.EdTech;
using InternalManagement.Domain.Entities.CscaInterview;
using InternalManagement.Domain.Entities.HrPayroll;
using InternalManagement.Domain.Entities.Fashion;
using InternalManagement.Domain.Entities.Finance;
using InternalManagement.Domain.Entities.InternalData;
using InternalManagement.Domain.Entities.MasterData;
using InternalManagement.Domain.Entities.Documents;
using InternalManagement.Domain.Entities.Notifications;
using InternalManagement.Domain.Entities.Saas;
using InternalManagement.Domain.Entities.Crm;

namespace InternalManagement.Infrastructure.Persistence;

public class ApplicationDbContext : DbContext, IApplicationDbContext,
    ICscaDbContext, IOrderDbContext, IFinanceDbContext, IPayrollDbContext
{
    private readonly ICurrentUserService? _currentUserService;
    private readonly IDateTimeProvider? _dateTimeProvider;

    public ApplicationDbContext(
        DbContextOptions<ApplicationDbContext> options,
        ICurrentUserService? currentUserService = null,
        IDateTimeProvider? dateTimeProvider = null)
        : base(options)
    {
        _currentUserService = currentUserService;
        _dateTimeProvider = dateTimeProvider;
    }

    public Guid? CurrentCompanyId => _currentUserService?.CompanyId;
    public bool BypassTenantFilter { get; set; }

    private static readonly HashSet<Type> CompanyOwnedIdentityTypes =
    [
        typeof(BusinessUnit),
        typeof(Branch),
        typeof(Department),
        typeof(User),
        typeof(Role),
        typeof(AuditLog),
        typeof(TenantSetting),
        typeof(CompanyModule),
        typeof(TenantSubscription),
        typeof(TenantInvoice),
        typeof(AppNotification),
        typeof(CrmLeadActivity)
    ];

    private static readonly HashSet<Type> AuditedEntityTypes =
    [
        typeof(Employee),
        typeof(Payslip),
        typeof(PayrollPeriod),
        typeof(PayrollAdjustment),
        typeof(MonthlyClosing),
        typeof(FinanceTransaction),
        typeof(TeacherPayment),
        typeof(CscaClass),
        typeof(CscaClassStudent),
        typeof(User),
        typeof(Role),
        typeof(SalesOrder),
        typeof(InventoryMovement),
        typeof(Branch),
        typeof(TenantSetting),
        typeof(CompanyModule),
        typeof(CrmLead),
        typeof(LeaveRequest),
        typeof(OvertimeRequest),
        typeof(EmployeeContract),
        typeof(JournalEntry),
        typeof(SupplierPayable),
        typeof(EInvoiceDocument),
        typeof(PurchaseOrder),
        typeof(StockTransfer),
        typeof(Stocktake)
    ];

    private static readonly HashSet<string> MaskedAuditProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "PasswordHash",
        "TwoFactorSecret",
        "TwoFactorPendingSecret",
        "RecoveryCodesHashJson",
        "SnapshotJson",
        "TokenHash",
        "ReplacedByTokenHash"
    };

    private static readonly HashSet<string> IgnoredAuditProperties = new(StringComparer.OrdinalIgnoreCase)
    {
        "UpdatedAt",
        "UpdatedBy",
        "CreatedAt",
        "CreatedBy",
        "LastLoginAt",
        "FailedLoginCount",
        "LastFailedLoginAt"
    };

    // Identity
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<TenantSetting> TenantSettings => Set<TenantSetting>();
    public DbSet<CompanyModule> CompanyModules => Set<CompanyModule>();
    public DbSet<BusinessUnit> BusinessUnits => Set<BusinessUnit>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<UserRefreshToken> UserRefreshTokens => Set<UserRefreshToken>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Document> Documents => Set<Document>();

    // Shared master data & document registry
    public DbSet<Party> Parties => Set<Party>();
    public DbSet<PartyContact> PartyContacts => Set<PartyContact>();
    public DbSet<PartyExternalIdentity> PartyExternalIdentities => Set<PartyExternalIdentity>();
    public DbSet<PartyBusinessProfile> PartyBusinessProfiles => Set<PartyBusinessProfile>();
    public DbSet<BusinessDocument> BusinessDocuments => Set<BusinessDocument>();
    public DbSet<BusinessDocumentLink> BusinessDocumentLinks => Set<BusinessDocumentLink>();

    // Integration
    public DbSet<IntegrationSource> IntegrationSources => Set<IntegrationSource>();
    public DbSet<IntegrationRun> IntegrationRuns => Set<IntegrationRun>();
    public DbSet<IntegrationInbox> IntegrationInboxes => Set<IntegrationInbox>();
    public DbSet<IntegrationDeadLetter> IntegrationDeadLetters => Set<IntegrationDeadLetter>();
    public DbSet<SePayBankTransaction> SePayBankTransactions => Set<SePayBankTransaction>();
    public DbSet<LmsAccountLink> LmsAccountLinks => Set<LmsAccountLink>();
    public DbSet<LmsCourseLink> LmsCourseLinks => Set<LmsCourseLink>();
    public DbSet<LmsAccessGrant> LmsAccessGrants => Set<LmsAccessGrant>();
    public DbSet<IntegrationOutbox> IntegrationOutboxes => Set<IntegrationOutbox>();
    public DbSet<LmsSyncStatus> LmsSyncStatuses => Set<LmsSyncStatus>();
    public DbSet<ManagedApplication> ManagedApplications => Set<ManagedApplication>();
    public DbSet<ApplicationMembership> ApplicationMemberships => Set<ApplicationMembership>();
    public DbSet<ApplicationRoleAssignment> ApplicationRoleAssignments => Set<ApplicationRoleAssignment>();
    public DbSet<ApplicationCourseMap> ApplicationCourseMaps => Set<ApplicationCourseMap>();
    public DbSet<ApplicationClassMap> ApplicationClassMaps => Set<ApplicationClassMap>();
    public DbSet<ApplicationEntitlement> ApplicationEntitlements => Set<ApplicationEntitlement>();

    // EdTech
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<CourseModule> CourseModules => Set<CourseModule>();
    public DbSet<Subject> Subjects => Set<Subject>();
    public DbSet<Topic> Topics => Set<Topic>();
    public DbSet<QuestionBank> QuestionBanks => Set<QuestionBank>();
    public DbSet<Question> Questions => Set<Question>();
    public DbSet<QuestionVersion> QuestionVersions => Set<QuestionVersion>();
    public DbSet<QuestionChoice> QuestionChoices => Set<QuestionChoice>();
    public DbSet<QuestionTag> QuestionTags => Set<QuestionTag>();
    public DbSet<ContentPublication> ContentPublications => Set<ContentPublication>();
    public DbSet<EdTechCustomer> EdTechCustomers => Set<EdTechCustomer>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<Payment> Payments => Set<Payment>();

    // CSCA & Interview
    public DbSet<CscaClass> CscaClasses => Set<CscaClass>();
    public DbSet<CscaClassStudent> CscaClassStudents => Set<CscaClassStudent>();
    public DbSet<CscaClassStaff> CscaClassStaffs => Set<CscaClassStaff>();
    public DbSet<CscaClassroom> CscaClassrooms => Set<CscaClassroom>();
    public DbSet<CscaClassSchedule> CscaClassSchedules => Set<CscaClassSchedule>();
    public DbSet<CscaLessonSession> CscaLessonSessions => Set<CscaLessonSession>();
    public DbSet<CscaLessonAttendance> CscaLessonAttendances => Set<CscaLessonAttendance>();
    public DbSet<InterviewCustomer> InterviewCustomers => Set<InterviewCustomer>();
    public DbSet<ProfitAllocation> ProfitAllocations => Set<ProfitAllocation>();
    public DbSet<MolyVipGrantLog> MolyVipGrantLogs => Set<MolyVipGrantLog>();

    // HR & Payroll
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<AttendanceRecord> AttendanceRecords => Set<AttendanceRecord>();
    public DbSet<PayrollPeriod> PayrollPeriods => Set<PayrollPeriod>();
    public DbSet<PayrollPolicyVersion> PayrollPolicyVersions => Set<PayrollPolicyVersion>();
    public DbSet<PayrollAdjustment> PayrollAdjustments => Set<PayrollAdjustment>();
    public DbSet<PayrollWorkEntry> PayrollWorkEntries => Set<PayrollWorkEntry>();
    public DbSet<Payslip> Payslips => Set<Payslip>();
    public DbSet<PayrollApproval> PayrollApprovals => Set<PayrollApproval>();
    public DbSet<CscaTeacherCostSnapshot> CscaTeacherCostSnapshots => Set<CscaTeacherCostSnapshot>();
    public DbSet<LeaveRequest> LeaveRequests => Set<LeaveRequest>();
    public DbSet<OvertimeRequest> OvertimeRequests => Set<OvertimeRequest>();
    public DbSet<EmployeeContract> EmployeeContracts => Set<EmployeeContract>();

    // Fashion & Inventory
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<PurchaseReceipt> PurchaseReceipts => Set<PurchaseReceipt>();
    public DbSet<PurchaseReceiptItem> PurchaseReceiptItems => Set<PurchaseReceiptItem>();
    public DbSet<InventoryMovement> InventoryMovements => Set<InventoryMovement>();
    public DbSet<InventoryBalance> InventoryBalances => Set<InventoryBalance>();
    public DbSet<SalesOrder> SalesOrders => Set<SalesOrder>();
    public DbSet<SalesOrderItem> SalesOrderItems => Set<SalesOrderItem>();
    public DbSet<Return> Returns => Set<Return>();
    public DbSet<ReturnItem> ReturnItems => Set<ReturnItem>();
    public DbSet<SalesSettlement> SalesSettlements => Set<SalesSettlement>();
    public DbSet<SalesDocument> SalesDocuments => Set<SalesDocument>();
    public DbSet<SalesDocumentItem> SalesDocumentItems => Set<SalesDocumentItem>();
    public DbSet<Material> Materials => Set<Material>();
    public DbSet<MaterialLot> MaterialLots => Set<MaterialLot>();
    public DbSet<MaterialMovement> MaterialMovements => Set<MaterialMovement>();
    public DbSet<Bom> Boms => Set<Bom>();
    public DbSet<BomItem> BomItems => Set<BomItem>();
    public DbSet<ProductionOrder> ProductionOrders => Set<ProductionOrder>();
    public DbSet<ProductionOrderOutput> ProductionOrderOutputs => Set<ProductionOrderOutput>();
    public DbSet<ProductionOrderMaterial> ProductionOrderMaterials => Set<ProductionOrderMaterial>();
    public DbSet<ProductionOperation> ProductionOperations => Set<ProductionOperation>();
    public DbSet<ChannelFeePolicy> ChannelFeePolicies => Set<ChannelFeePolicy>();
    public DbSet<OrderCostSnapshot> OrderCostSnapshots => Set<OrderCostSnapshot>();
    public DbSet<OrderCostSnapshotItem> OrderCostSnapshotItems => Set<OrderCostSnapshotItem>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderItem> PurchaseOrderItems => Set<PurchaseOrderItem>();
    public DbSet<StockTransfer> StockTransfers => Set<StockTransfer>();
    public DbSet<StockTransferItem> StockTransferItems => Set<StockTransferItem>();
    public DbSet<Stocktake> Stocktakes => Set<Stocktake>();
    public DbSet<StocktakeItem> StocktakeItems => Set<StocktakeItem>();

    // Finance
    public DbSet<FinanceCategory> FinanceCategories => Set<FinanceCategory>();
    public DbSet<FinanceTransaction> FinanceTransactions => Set<FinanceTransaction>();
    public DbSet<CashAccount> CashAccounts => Set<CashAccount>();
    public DbSet<MonthlyClosing> MonthlyClosings => Set<MonthlyClosing>();
    public DbSet<ChartOfAccount> ChartOfAccounts => Set<ChartOfAccount>();
    public DbSet<JournalEntry> JournalEntries => Set<JournalEntry>();
    public DbSet<JournalLine> JournalLines => Set<JournalLine>();
    public DbSet<SupplierPayable> SupplierPayables => Set<SupplierPayable>();
    public DbSet<EInvoiceDocument> EInvoiceDocuments => Set<EInvoiceDocument>();
    public DbSet<PlannedCashMovement> PlannedCashMovements => Set<PlannedCashMovement>();
    public DbSet<TeacherAdvance> TeacherAdvances => Set<TeacherAdvance>();
    public DbSet<TeacherAdvanceReturn> TeacherAdvanceReturns => Set<TeacherAdvanceReturn>();
    public DbSet<TeacherPayment> TeacherPayments => Set<TeacherPayment>();
    public DbSet<TeacherPaymentAllocation> TeacherPaymentAllocations => Set<TeacherPaymentAllocation>();
    public DbSet<StudentReceivable> StudentReceivables => Set<StudentReceivable>();
    public DbSet<StudentReceipt> StudentReceipts => Set<StudentReceipt>();
    public DbSet<StudentRefund> StudentRefunds => Set<StudentRefund>();

    // Internal data & customer directories
    public DbSet<InternalCustomer> InternalCustomers => Set<InternalCustomer>();
    public DbSet<InternalResource> InternalResources => Set<InternalResource>();

    // SaaS Plans, Subscriptions & Billing
    public DbSet<SaasPlan> SaasPlans => Set<SaasPlan>();
    public DbSet<TenantSubscription> TenantSubscriptions => Set<TenantSubscription>();
    public DbSet<TenantInvoice> TenantInvoices => Set<TenantInvoice>();
    public DbSet<AppNotification> AppNotifications => Set<AppNotification>();

    // CRM & Sales Funnel
    public DbSet<CrmLead> CrmLeads => Set<CrmLead>();
    public DbSet<CrmLeadActivity> CrmLeadActivities => Set<CrmLeadActivity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());
        ApplyGlobalTenantQueryFilters(modelBuilder);
    }

    private void ApplyGlobalTenantQueryFilters(ModelBuilder modelBuilder)
    {
        var method = typeof(ApplicationDbContext).GetMethod(
            nameof(ApplyCompanyFilter),
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var clrType = entityType.ClrType;
            if (clrType == typeof(Company))
            {
                method.MakeGenericMethod(clrType).Invoke(this, [modelBuilder, true]);
            }
            else if (typeof(ITenantScoped).IsAssignableFrom(clrType) || CompanyOwnedIdentityTypes.Contains(clrType))
            {
                method.MakeGenericMethod(clrType).Invoke(this, [modelBuilder, false]);
            }
        }
    }

    private void ApplyCompanyFilter<TEntity>(ModelBuilder modelBuilder, bool filterByPrimaryKey)
        where TEntity : class
    {
        Expression<Func<TEntity, bool>> tenantPredicate = filterByPrimaryKey
            ? e => BypassTenantFilter || CurrentCompanyId == null || EF.Property<Guid>(e, "Id") == CurrentCompanyId
            : e => BypassTenantFilter || CurrentCompanyId == null || EF.Property<Guid>(e, "CompanyId") == CurrentCompanyId;

        var entityType = modelBuilder.Model.FindEntityType(typeof(TEntity));
        var existingFilter = entityType?.GetQueryFilter();

        if (existingFilter is not null)
        {
            var parameter = Expression.Parameter(typeof(TEntity), "e");
            var left = ReplacingExpressionVisitor.Replace(existingFilter.Parameters[0], parameter, existingFilter.Body);
            var right = ReplacingExpressionVisitor.Replace(tenantPredicate.Parameters[0], parameter, tenantPredicate.Body);
            var combined = Expression.Lambda<Func<TEntity, bool>>(Expression.AndAlso(left, right), parameter);
            modelBuilder.Entity<TEntity>().HasQueryFilter(combined);
        }
        else
        {
            modelBuilder.Entity<TEntity>().HasQueryFilter(tenantPredicate);
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyTenantWriteGuard();
        ApplyAuditAndSoftDelete();
        CaptureEntityAuditLogs();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        ApplyTenantWriteGuard();
        ApplyAuditAndSoftDelete();
        CaptureEntityAuditLogs();
        return base.SaveChangesAsync(cancellationToken);
    }

    private void CaptureEntityAuditLogs()
    {
        if (BypassTenantFilter && _currentUserService?.UserId is null)
            return;

        var utcNow = _dateTimeProvider?.UtcNow ?? DateTime.UtcNow;
        var userId = _currentUserService?.UserId;
        var activeCompanyId = _currentUserService?.CompanyId;
        var activeBuId = _currentUserService?.BusinessUnitId;

        var pendingLogs = new List<AuditLog>();

        foreach (var entry in ChangeTracker.Entries().ToList())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
                continue;

            var clrType = entry.Entity.GetType();
            if (!AuditedEntityTypes.Contains(clrType))
                continue;

            var entityId = entry.Properties
                .FirstOrDefault(p => p.Metadata.IsPrimaryKey())?.CurrentValue?.ToString() ?? string.Empty;

            var companyId = activeCompanyId ?? Guid.Empty;
            var companyProp = entry.Properties.FirstOrDefault(p => p.Metadata.Name == "CompanyId");
            if (companyProp?.CurrentValue is Guid entityCompanyId && entityCompanyId != Guid.Empty)
                companyId = entityCompanyId;

            if (companyId == Guid.Empty)
                continue;

            var oldMap = new Dictionary<string, object?>();
            var newMap = new Dictionary<string, object?>();
            string action;

            if (entry.State == EntityState.Added)
            {
                action = "Create";
                foreach (var prop in entry.Properties)
                {
                    if (prop.Metadata.IsPrimaryKey() || IgnoredAuditProperties.Contains(prop.Metadata.Name))
                        continue;
                    if (prop.CurrentValue is null)
                        continue;
                    newMap[prop.Metadata.Name] = FormatAuditValue(prop.Metadata.Name, prop.CurrentValue);
                }
            }
            else if (entry.State == EntityState.Deleted)
            {
                action = "Delete";
                foreach (var prop in entry.Properties)
                {
                    if (prop.Metadata.IsPrimaryKey() || IgnoredAuditProperties.Contains(prop.Metadata.Name))
                        continue;
                    if (prop.OriginalValue is null)
                        continue;
                    oldMap[prop.Metadata.Name] = FormatAuditValue(prop.Metadata.Name, prop.OriginalValue);
                }
            }
            else
            {
                var isSoftDeletedNow = entry.Properties.FirstOrDefault(p => p.Metadata.Name == "IsDeleted") is { IsModified: true, CurrentValue: true };
                action = isSoftDeletedNow ? "Delete" : "Update";

                foreach (var prop in entry.Properties)
                {
                    if (!prop.IsModified || prop.Metadata.IsPrimaryKey() || IgnoredAuditProperties.Contains(prop.Metadata.Name))
                        continue;
                    if (Equals(prop.OriginalValue, prop.CurrentValue))
                        continue;

                    oldMap[prop.Metadata.Name] = FormatAuditValue(prop.Metadata.Name, prop.OriginalValue);
                    newMap[prop.Metadata.Name] = FormatAuditValue(prop.Metadata.Name, prop.CurrentValue);
                }

                if (oldMap.Count == 0 && newMap.Count == 0)
                    continue;
            }

            pendingLogs.Add(new AuditLog
            {
                UserId = userId,
                CompanyId = companyId,
                BusinessUnitId = activeBuId,
                Action = action,
                EntityName = clrType.Name,
                EntityId = entityId.Length > 100 ? entityId[..100] : entityId,
                OldValues = oldMap.Count > 0 ? JsonSerializer.Serialize(oldMap) : null,
                NewValues = newMap.Count > 0 ? JsonSerializer.Serialize(newMap) : null,
                CreatedAt = utcNow
            });
        }

        if (pendingLogs.Count > 0)
        {
            AuditLogs.AddRange(pendingLogs);
        }
    }

    private static object? FormatAuditValue(string propertyName, object? value)
    {
        if (value is null) return null;
        if (MaskedAuditProperties.Contains(propertyName)) return "***";
        if (value is string str && str.Length > 300) return str[..300] + "…";
        return value;
    }

    private void ApplyTenantWriteGuard()
    {
        if (BypassTenantFilter || !CurrentCompanyId.HasValue)
            return;

        var activeCompanyId = CurrentCompanyId.Value;

        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
                continue;

            var clrType = entry.Entity.GetType();
            if (clrType == typeof(Company))
            {
                var companyId = (Guid)entry.Property(nameof(Company.Id)).CurrentValue!;
                if (entry.State != EntityState.Added && companyId != activeCompanyId)
                {
                    throw new UnauthorizedAccessException("Không được phép thay đổi thông tin công ty (tenant) khác.");
                }
                continue;
            }

            if (!typeof(ITenantScoped).IsAssignableFrom(clrType) && !CompanyOwnedIdentityTypes.Contains(clrType))
                continue;

            var companyProp = entry.Property("CompanyId");
            var currentVal = (Guid)(companyProp.CurrentValue ?? Guid.Empty);

            if (entry.State == EntityState.Added)
            {
                if (currentVal == Guid.Empty)
                {
                    companyProp.CurrentValue = activeCompanyId;
                }
                else if (currentVal != activeCompanyId)
                {
                    throw new UnauthorizedAccessException("Không được phép tạo dữ liệu cho công ty (tenant) khác.");
                }
            }
            else
            {
                var originalVal = (Guid)(companyProp.OriginalValue ?? Guid.Empty);
                if ((originalVal != Guid.Empty && originalVal != activeCompanyId) || (currentVal != Guid.Empty && currentVal != activeCompanyId))
                {
                    throw new UnauthorizedAccessException("Không được phép chỉnh sửa hoặc xóa dữ liệu thuộc công ty (tenant) khác.");
                }
            }
        }
    }

    private void ApplyAuditAndSoftDelete()
    {
        var utcNow = _dateTimeProvider?.UtcNow ?? DateTime.UtcNow;
        var currentUsername = _currentUserService?.Username ?? "System";

        foreach (var entry in ChangeTracker.Entries<IAuditableEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    // Management LMS events use CreatedAt to preserve their
                    // dependency order within a batch. Keep that explicit value.
                    if (entry.Entity is not IntegrationOutbox || entry.Entity.CreatedAt == default)
                        entry.Entity.CreatedAt = utcNow;
                    entry.Entity.CreatedBy = currentUsername;
                    break;
                case EntityState.Modified:
                    entry.Entity.UpdatedAt = utcNow;
                    entry.Entity.UpdatedBy = currentUsername;
                    break;
            }
        }

        foreach (var entry in ChangeTracker.Entries<ISoftDeletable>())
        {
            if (entry.State == EntityState.Deleted)
            {
                entry.State = EntityState.Modified;
                entry.Entity.IsDeleted = true;
                entry.Entity.DeletedAt = utcNow;
                entry.Entity.DeletedBy = currentUsername;
            }
        }
    }
}
