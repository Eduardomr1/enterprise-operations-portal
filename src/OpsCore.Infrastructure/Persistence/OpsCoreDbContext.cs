using OpsCore.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace OpsCore.Infrastructure.Persistence;

public sealed class OpsCoreDbContext(DbContextOptions<OpsCoreDbContext> options) : DbContext(options)
{
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<OperationalOrder> OperationalOrders => Set<OperationalOrder>();
    public DbSet<OperationalOrderLine> OperationalOrderLines => Set<OperationalOrderLine>();
    public DbSet<FinancialLedgerEntry> FinancialLedgerEntries => Set<FinancialLedgerEntry>();
    public DbSet<ApplicationUser> Users => Set<ApplicationUser>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<WebhookSubscription> WebhookSubscriptions => Set<WebhookSubscription>();
    public DbSet<WebhookDeliveryLog> WebhookDeliveryLogs => Set<WebhookDeliveryLog>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<Vendor> Vendors => Set<Vendor>();
    public DbSet<ApprovalPolicy> ApprovalPolicies => Set<ApprovalPolicy>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        var isSqlServer = Database.IsSqlServer();

        ConfigureDepartment(modelBuilder, isSqlServer);
        ConfigureUser(modelBuilder, isSqlServer);
        ConfigureRefreshToken(modelBuilder, isSqlServer);
        ConfigureOperationalOrder(modelBuilder, isSqlServer);
        ConfigureOperationalOrderLine(modelBuilder, isSqlServer);
        ConfigureFinancialLedgerEntry(modelBuilder, isSqlServer);
        ConfigureWebhookSubscription(modelBuilder, isSqlServer);
        ConfigureWebhookDeliveryLog(modelBuilder, isSqlServer);
        ConfigureAuditEvent(modelBuilder, isSqlServer);
        ConfigureVendor(modelBuilder, isSqlServer);
        ConfigureApprovalPolicy(modelBuilder, isSqlServer);
    }

    private static void ConfigureDepartment(ModelBuilder modelBuilder, bool isSqlServer)
    {
        var entity = modelBuilder.Entity<Department>();
        if (isSqlServer)
        {
            entity.ToTable("Departments", "erp");
            entity.Property(x => x.RowVersion).IsRowVersion();
        }
        else
        {
            entity.ToTable("Departments");
            entity.Ignore(x => x.RowVersion);
        }

        entity.HasKey(x => x.Id);
        entity.Property(x => x.Code).HasMaxLength(20).IsRequired();
        entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
        entity.Property(x => x.CostCenterCode).HasMaxLength(30).IsRequired();
        entity.Property(x => x.AnnualBudget).HasPrecision(18, 2);
        entity.Property(x => x.ReservedAmount).HasPrecision(18, 2);
        entity.Property(x => x.SpentAmount).HasPrecision(18, 2);
        entity.Ignore(x => x.AvailableBudget);
        entity.Ignore(x => x.UtilizationPercentage);

        entity.HasIndex(x => x.Code).IsUnique();
        entity.HasIndex(x => x.CostCenterCode).IsUnique();
    }

    private static void ConfigureUser(ModelBuilder modelBuilder, bool isSqlServer)
    {
        var entity = modelBuilder.Entity<ApplicationUser>();
        if (isSqlServer)
        {
            entity.ToTable("Users", "auth");
        }
        else
        {
            entity.ToTable("Users");
        }

        entity.HasKey(x => x.Id);
        entity.Property(x => x.Email).HasMaxLength(256).IsRequired();
        entity.Property(x => x.FullName).HasMaxLength(150).IsRequired();
        entity.Property(x => x.PasswordHash).HasMaxLength(512).IsRequired();
        entity.Property(x => x.Role).HasConversion<string>().HasMaxLength(40).IsRequired();

        entity.HasIndex(x => x.Email).IsUnique();
        entity.HasOne(x => x.Department)
            .WithMany()
            .HasForeignKey(x => x.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureRefreshToken(ModelBuilder modelBuilder, bool isSqlServer)
    {
        var entity = modelBuilder.Entity<RefreshToken>();
        if (isSqlServer)
        {
            entity.ToTable("RefreshTokens", "auth");
        }
        else
        {
            entity.ToTable("RefreshTokens");
        }

        entity.HasKey(x => x.Id);
        entity.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
        entity.Property(x => x.JwtId).HasMaxLength(64).IsRequired();
        entity.Property(x => x.CreatedByIp).HasMaxLength(64);
        entity.Property(x => x.RevokedByIp).HasMaxLength(64);
        entity.Property(x => x.ReplacedByTokenHash).HasMaxLength(128);
        entity.Property(x => x.ReasonRevoked).HasMaxLength(200);
        entity.Ignore(x => x.IsRevoked);

        entity.HasIndex(x => x.TokenHash).IsUnique();
        entity.HasIndex(x => new { x.TokenFamilyId, x.UserId });

        entity.HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }

    private static void ConfigureOperationalOrder(ModelBuilder modelBuilder, bool isSqlServer)
    {
        var entity = modelBuilder.Entity<OperationalOrder>();
        if (isSqlServer)
        {
            entity.ToTable("OperationalOrders", "erp");
            entity.Property(x => x.RowVersion).IsRowVersion();
        }
        else
        {
            entity.ToTable("OperationalOrders");
            entity.Ignore(x => x.RowVersion);
        }

        entity.HasKey(x => x.Id);
        entity.Property(x => x.OrderNumber).HasMaxLength(32).IsRequired();
        entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
        entity.Property(x => x.Description).HasMaxLength(2000).IsRequired();
        entity.Property(x => x.Category).HasConversion<string>().HasMaxLength(50).IsRequired();
        entity.Property(x => x.Priority).HasConversion<string>().HasMaxLength(20).IsRequired();
        entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(30).IsRequired();
        entity.Property(x => x.EstimatedAmount).HasPrecision(18, 2);
        entity.Property(x => x.ActualAmount).HasPrecision(18, 2);
        entity.Property(x => x.Currency).HasMaxLength(3).IsRequired();
        entity.Property(x => x.RejectionReason).HasMaxLength(500);
        entity.Property(x => x.ExternalProvider).HasConversion<string>().HasMaxLength(40);
        entity.Property(x => x.ExternalTaskId).HasMaxLength(100);

        entity.HasIndex(x => x.OrderNumber).IsUnique();
        entity.HasIndex(x => new { x.DepartmentId, x.Status, x.CreatedAtUtc });
        entity.HasIndex(x => new { x.DueDateUtc, x.Priority });

        entity.HasOne(x => x.Department)
            .WithMany()
            .HasForeignKey(x => x.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne(x => x.RequestedByUser)
            .WithMany()
            .HasForeignKey(x => x.RequestedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasMany(x => x.Lines)
            .WithOne()
            .HasForeignKey(l => l.OperationalOrderId)
            .OnDelete(DeleteBehavior.Cascade);

        entity.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
    }

    private static void ConfigureOperationalOrderLine(ModelBuilder modelBuilder, bool isSqlServer)
    {
        var entity = modelBuilder.Entity<OperationalOrderLine>();
        if (isSqlServer)
        {
            entity.ToTable("OperationalOrderLines", "erp");
        }
        else
        {
            entity.ToTable("OperationalOrderLines");
        }

        entity.HasKey(x => x.Id);
        entity.Property(x => x.SkuCode).HasMaxLength(50).IsRequired();
        entity.Property(x => x.Description).HasMaxLength(300).IsRequired();
        entity.Property(x => x.Quantity).HasPrecision(18, 2);
        entity.Property(x => x.UnitPrice).HasPrecision(18, 2);
        entity.Ignore(x => x.LineTotal);
        entity.Ignore(x => x.CreatedAtUtc);
        entity.Ignore(x => x.UpdatedAtUtc);
    }

    private static void ConfigureFinancialLedgerEntry(ModelBuilder modelBuilder, bool isSqlServer)
    {
        var entity = modelBuilder.Entity<FinancialLedgerEntry>();
        if (isSqlServer)
        {
            entity.ToTable("FinancialLedgerEntries", "erp");
        }
        else
        {
            entity.ToTable("FinancialLedgerEntries");
        }

        entity.HasKey(x => x.Id);
        entity.Property(x => x.EntryNumber).HasMaxLength(36).IsRequired();
        entity.Property(x => x.EntryType).HasConversion<string>().HasMaxLength(30).IsRequired();
        entity.Property(x => x.Amount).HasPrecision(18, 2);
        entity.Property(x => x.Currency).HasMaxLength(3).IsRequired();
        entity.Property(x => x.ReferenceCode).HasMaxLength(64).IsRequired();
        entity.Property(x => x.Description).HasMaxLength(500).IsRequired();
        entity.Property(x => x.PostedBy).HasMaxLength(150).IsRequired();
        entity.Ignore(x => x.CreatedAtUtc);
        entity.Ignore(x => x.UpdatedAtUtc);

        entity.HasIndex(x => x.EntryNumber).IsUnique();
        entity.HasIndex(x => new { x.FiscalYear, x.FiscalMonth, x.DepartmentId, x.EntryType });

        entity.HasOne(x => x.Department)
            .WithMany()
            .HasForeignKey(x => x.DepartmentId)
            .OnDelete(DeleteBehavior.Restrict);

        entity.HasOne(x => x.OperationalOrder)
            .WithMany()
            .HasForeignKey(x => x.OperationalOrderId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    private static void ConfigureWebhookSubscription(ModelBuilder modelBuilder, bool isSqlServer)
    {
        var entity = modelBuilder.Entity<WebhookSubscription>();
        if (isSqlServer)
        {
            entity.ToTable("WebhookSubscriptions", "integration");
        }
        else
        {
            entity.ToTable("WebhookSubscriptions");
        }

        entity.HasKey(x => x.Id);
        entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
        entity.Property(x => x.Provider).HasConversion<string>().HasMaxLength(40).IsRequired();
        entity.Property(x => x.TargetUrl).HasMaxLength(500).IsRequired();
        entity.Property(x => x.SigningSecret).HasMaxLength(256).IsRequired();
        entity.Property(x => x.EventTypes).HasMaxLength(500).IsRequired();
        entity.Property(x => x.ExternalWorkspaceRef).HasMaxLength(120).IsRequired();
    }

    private static void ConfigureWebhookDeliveryLog(ModelBuilder modelBuilder, bool isSqlServer)
    {
        var entity = modelBuilder.Entity<WebhookDeliveryLog>();
        if (isSqlServer)
        {
            entity.ToTable("WebhookDeliveryLogs", "integration");
        }
        else
        {
            entity.ToTable("WebhookDeliveryLogs");
        }

        entity.HasKey(x => x.Id);
        entity.Property(x => x.EventType).HasMaxLength(80).IsRequired();
        entity.Property(x => x.PayloadJson).IsRequired();
        entity.Property(x => x.SignatureHeader).HasMaxLength(128).IsRequired();
        entity.Property(x => x.ResponseBody).HasMaxLength(2000);
        entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(30).IsRequired();
        entity.Ignore(x => x.CreatedAtUtc);
        entity.Ignore(x => x.UpdatedAtUtc);

        entity.HasIndex(x => new { x.Status, x.DispatchedAtUtc });

        entity.HasOne(x => x.Subscription)
            .WithMany()
            .HasForeignKey(x => x.SubscriptionId)
            .OnDelete(DeleteBehavior.Cascade);
    }

    private static void ConfigureAuditEvent(ModelBuilder modelBuilder, bool isSqlServer)
    {
        var entity = modelBuilder.Entity<AuditEvent>();
        if (isSqlServer)
        {
            entity.ToTable("AuditEvents", "erp");
        }
        else
        {
            entity.ToTable("AuditEvents");
        }

        entity.HasKey(x => x.Id);
        entity.Property(x => x.Category).HasConversion<string>().HasMaxLength(30).IsRequired();
        entity.Property(x => x.Action).HasMaxLength(100).IsRequired();
        entity.Property(x => x.EntityType).HasMaxLength(80).IsRequired();
        entity.Property(x => x.EntityId).HasMaxLength(100).IsRequired();
        entity.Property(x => x.ActorName).HasMaxLength(150).IsRequired();
        entity.Property(x => x.ActorEmail).HasMaxLength(256).IsRequired();
        entity.Property(x => x.Summary).HasMaxLength(500).IsRequired();
        entity.Property(x => x.MetadataJson).IsRequired();

        entity.HasIndex(x => new { x.OccurredAtUtc, x.Category })
            .HasDatabaseName("IX_AuditEvents_Occurred_Category")
            .IsDescending(true, false);
    }

    private static void ConfigureVendor(ModelBuilder modelBuilder, bool isSqlServer)
    {
        var entity = modelBuilder.Entity<Vendor>();
        if (isSqlServer)
        {
            entity.ToTable("Vendors", "erp");
            entity.Property(x => x.RowVersion).IsRowVersion();
        }
        else
        {
            entity.ToTable("Vendors");
            entity.Ignore(x => x.RowVersion);
        }

        entity.HasKey(x => x.Id);
        entity.Property(x => x.Code).HasMaxLength(24).IsRequired();
        entity.Property(x => x.LegalName).HasMaxLength(160).IsRequired();
        entity.Property(x => x.TaxId).HasMaxLength(40).IsRequired();
        entity.Property(x => x.Category).HasMaxLength(60).IsRequired();
        entity.Property(x => x.RiskRating).HasConversion<string>().HasMaxLength(20).IsRequired();
        entity.Property(x => x.AnnualContractCap).HasPrecision(18, 2);
        entity.Property(x => x.CommittedSpend).HasPrecision(18, 2);
        entity.Property(x => x.ContactEmail).HasMaxLength(256).IsRequired();
        entity.Ignore(x => x.RemainingCap);
        entity.Ignore(x => x.CapUtilizationPercentage);

        entity.HasIndex(x => x.Code).IsUnique();
        entity.HasIndex(x => x.TaxId).IsUnique();
        entity.HasIndex(x => new { x.IsActive, x.RiskRating, x.Code })
            .HasDatabaseName("IX_Vendors_Active_Risk");
    }

    private static void ConfigureApprovalPolicy(ModelBuilder modelBuilder, bool isSqlServer)
    {
        var entity = modelBuilder.Entity<ApprovalPolicy>();
        if (isSqlServer)
        {
            entity.ToTable("ApprovalPolicies", "erp");
        }
        else
        {
            entity.ToTable("ApprovalPolicies");
        }

        entity.HasKey(x => x.Id);
        entity.Property(x => x.DepartmentCode).HasMaxLength(20).IsRequired();
        entity.Property(x => x.MinAmount).HasPrecision(18, 2);
        entity.Property(x => x.MaxAmount).HasPrecision(18, 2);
        entity.Property(x => x.RequiredApproverRole).HasMaxLength(60).IsRequired();
        entity.Property(x => x.SlaHours).IsRequired();
        entity.Property(x => x.RequiresExecutiveSignOff).IsRequired();
        entity.Property(x => x.IsActive).IsRequired();
        entity.Property(x => x.DelegateApproverEmail).HasMaxLength(256);
        entity.Property(x => x.DelegationReason).HasMaxLength(300);

        entity.HasIndex(x => new { x.DepartmentCode, x.IsActive, x.MinAmount, x.MaxAmount })
            .HasDatabaseName("IX_ApprovalPolicies_Dept_Active_Range");
    }
}
