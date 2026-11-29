namespace OpsCore.Domain.Enums;

public enum UserRole
{
    Operator = 0,
    FinancialAnalyst = 1,
    OperationsManager = 2,
    Admin = 3
}

public enum OrderPriority
{
    Low = 0,
    Medium = 1,
    High = 2,
    Critical = 3
}

public enum OrderStatus
{
    Draft = 0,
    PendingApproval = 1,
    Approved = 2,
    InProgress = 3,
    Completed = 4,
    Rejected = 5,
    Cancelled = 6
}

public enum OrderCategory
{
    Infrastructure = 0,
    Software = 1,
    Equipment = 2,
    Compliance = 3,
    Logistics = 4,
    ProfessionalServices = 5
}

public enum LedgerEntryType
{
    BudgetAllocation = 0,
    Commitment = 1,
    Expense = 2,
    Reversal = 3,
    Adjustment = 4
}

public enum WebhookProvider
{
    MondayCom = 0,
    Wrike = 1,
    GenericWebhook = 2
}

public enum WebhookDeliveryStatus
{
    Pending = 0,
    Delivered = 1,
    Failed = 2,
    DeadLetter = 3
}

public enum AuditCategory
{
    Orders = 0,
    Finance = 1,
    Auth = 2,
    Integrations = 3
}

public enum VendorRiskRating
{
    Low = 0,
    Medium = 1,
    High = 2
}
