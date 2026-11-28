using OpsCore.Domain.Common;
using OpsCore.Domain.Enums;
using OpsCore.Domain.Exceptions;

namespace OpsCore.Domain.Entities;

public sealed class FinancialLedgerEntry : Entity
{
    public string EntryNumber { get; private set; } = string.Empty;
    public Guid DepartmentId { get; private set; }
    public Department? Department { get; private set; }
    public Guid? OperationalOrderId { get; private set; }
    public OperationalOrder? OperationalOrder { get; private set; }
    public LedgerEntryType EntryType { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; } = "USD";
    public string ReferenceCode { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public int FiscalYear { get; private set; }
    public int FiscalMonth { get; private set; }
    public string PostedBy { get; private set; } = string.Empty;
    public DateTime PostedAtUtc { get; private set; }

    private FinancialLedgerEntry() { }

    private FinancialLedgerEntry(
        string entryNumber,
        Guid departmentId,
        Guid? operationalOrderId,
        LedgerEntryType entryType,
        decimal amount,
        string currency,
        string referenceCode,
        string description,
        string postedBy,
        DateTime postedAtUtc)
    {
        if (amount < 0)
        {
            throw new BusinessRuleValidationException("ledger.negative_amount", "Ledger entry amount cannot be negative.");
        }

        EntryNumber = entryNumber;
        DepartmentId = departmentId;
        OperationalOrderId = operationalOrderId;
        EntryType = entryType;
        Amount = decimal.Round(amount, 2);
        Currency = string.IsNullOrWhiteSpace(currency) ? "USD" : currency.Trim().ToUpperInvariant();
        ReferenceCode = referenceCode.Trim();
        Description = description.Trim();
        PostedBy = postedBy.Trim();
        PostedAtUtc = postedAtUtc;
        CreatedAtUtc = postedAtUtc;
        FiscalYear = postedAtUtc.Year;
        FiscalMonth = postedAtUtc.Month;
    }

    public static FinancialLedgerEntry Create(
        Guid departmentId,
        Guid? operationalOrderId,
        LedgerEntryType entryType,
        decimal amount,
        string referenceCode,
        string description,
        string postedBy,
        string currency = "USD",
        DateTime? postedAtUtc = null)
    {
        var now = postedAtUtc ?? DateTime.UtcNow;
        var prefix = entryType switch
        {
            LedgerEntryType.BudgetAllocation => "ALC",
            LedgerEntryType.Commitment => "CMT",
            LedgerEntryType.Expense => "EXP",
            LedgerEntryType.Reversal => "REV",
            LedgerEntryType.Adjustment => "ADJ",
            _ => "LED"
        };

        var entryNumber = $"{prefix}-{now:yyyyMMddHHmmss}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        return new FinancialLedgerEntry(
            entryNumber,
            departmentId,
            operationalOrderId,
            entryType,
            amount,
            currency,
            referenceCode,
            description,
            postedBy,
            now);
    }
}
