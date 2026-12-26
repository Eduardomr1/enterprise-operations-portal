using OpsCore.Application.DTOs;
using FluentValidation;

namespace OpsCore.Application.Validators;

public sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(256);

        RuleFor(x => x.FullName)
            .NotEmpty()
            .MinimumLength(3)
            .MaximumLength(150);

        RuleFor(x => x.Password)
            .NotEmpty()
            .MinimumLength(8)
            .MaximumLength(128)
            .Matches("[A-Z]").WithMessage("Password must contain at least one uppercase letter.")
            .Matches("[a-z]").WithMessage("Password must contain at least one lowercase letter.")
            .Matches("[0-9]").WithMessage("Password must contain at least one digit.");
    }
}

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Password).NotEmpty();
    }
}

public sealed class RefreshTokenRequestValidator : AbstractValidator<RefreshTokenRequest>
{
    public RefreshTokenRequestValidator()
    {
        RuleFor(x => x.RefreshToken).NotEmpty().MinimumLength(20);
    }
}

public sealed class OrderLineInputValidator : AbstractValidator<OrderLineInputDto>
{
    public OrderLineInputValidator()
    {
        RuleFor(x => x.SkuCode).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Description).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Quantity).GreaterThan(0);
        RuleFor(x => x.UnitPrice).GreaterThanOrEqualTo(0);
    }
}

public sealed class CreateOrderRequestValidator : AbstractValidator<CreateOrderRequest>
{
    public CreateOrderRequestValidator()
    {
        RuleFor(x => x.Title)
            .NotEmpty()
            .MinimumLength(5)
            .MaximumLength(200);

        RuleFor(x => x.Description)
            .NotEmpty()
            .MaximumLength(2000);

        RuleFor(x => x.DepartmentId).NotEmpty();

        RuleFor(x => x.Currency)
            .NotEmpty()
            .Length(3)
            .Matches("^[A-Za-z]{3}$").WithMessage("Currency must be a 3-letter ISO 4217 code.");

        RuleFor(x => x.DueDateUtc)
            .GreaterThan(DateTime.UtcNow.AddHours(-1))
            .WithMessage("DueDateUtc must be in the future.");

        RuleForEach(x => x.Lines).SetValidator(new OrderLineInputValidator());

        RuleFor(x => x)
            .Must(req => (req.Lines is { Count: > 0 } && req.Lines.Sum(l => l.Quantity * l.UnitPrice) > 0)
                         || (req.EstimatedAmount.HasValue && req.EstimatedAmount.Value > 0))
            .WithMessage("Provide either a positive EstimatedAmount or line items totaling greater than zero.");
    }
}

public sealed class UpdateOrderRequestValidator : AbstractValidator<UpdateOrderRequest>
{
    public UpdateOrderRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MinimumLength(5).MaximumLength(200);
        RuleFor(x => x.Description).NotEmpty().MaximumLength(2000);
        RuleForEach(x => x.Lines).SetValidator(new OrderLineInputValidator());
    }
}

public sealed class RejectOrderRequestValidator : AbstractValidator<RejectOrderRequest>
{
    public RejectOrderRequestValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MinimumLength(5).MaximumLength(500);
    }
}

public sealed class CompleteOrderRequestValidator : AbstractValidator<CompleteOrderRequest>
{
    public CompleteOrderRequestValidator()
    {
        RuleFor(x => x.ActualAmount).GreaterThanOrEqualTo(0);
    }
}

public sealed class CancelOrderRequestValidator : AbstractValidator<CancelOrderRequest>
{
    public CancelOrderRequestValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MinimumLength(3).MaximumLength(500);
    }
}

public sealed class AllocateBudgetRequestValidator : AbstractValidator<AllocateBudgetRequest>
{
    public AllocateBudgetRequestValidator()
    {
        RuleFor(x => x.DepartmentId).NotEmpty();
        RuleFor(x => x.Amount).GreaterThan(0).LessThanOrEqualTo(100_000_000m);
        RuleFor(x => x.ReferenceCode).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Description).NotEmpty().MaximumLength(500);
    }
}

public sealed class CreateWebhookSubscriptionRequestValidator : AbstractValidator<CreateWebhookSubscriptionRequest>
{
    public CreateWebhookSubscriptionRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MinimumLength(3).MaximumLength(120);
        RuleFor(x => x.TargetUrl)
            .NotEmpty()
            .MaximumLength(500)
            .Must(url => Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            .WithMessage("TargetUrl must be a valid absolute HTTP or HTTPS URL.");
        RuleFor(x => x.SigningSecret).NotEmpty().MinimumLength(12).MaximumLength(256);
        RuleFor(x => x.ExternalWorkspaceRef).NotEmpty().MaximumLength(120);
        RuleFor(x => x.EventTypes).NotEmpty();
        RuleFor(x => x.MaxRetries).InclusiveBetween(0, 10);
    }
}

public sealed class CreateVendorRequestValidator : AbstractValidator<CreateVendorRequest>
{
    public CreateVendorRequestValidator()
    {
        RuleFor(x => x.Code)
            .NotEmpty()
            .MinimumLength(3)
            .MaximumLength(24)
            .Matches("^[A-Za-z0-9_-]+$").WithMessage("Vendor code may only contain letters, digits, hyphens, and underscores.");

        RuleFor(x => x.LegalName)
            .NotEmpty()
            .MinimumLength(3)
            .MaximumLength(160);

        RuleFor(x => x.TaxId)
            .NotEmpty()
            .MinimumLength(5)
            .MaximumLength(40)
            .Matches("^[A-Za-z0-9-]+$").WithMessage("TaxId may only contain letters, digits, and hyphens.");

        RuleFor(x => x.Category)
            .NotEmpty()
            .MinimumLength(2)
            .MaximumLength(60);

        RuleFor(x => x.RiskRating).IsInEnum();

        RuleFor(x => x.AnnualContractCap)
            .GreaterThan(0m)
            .LessThanOrEqualTo(500_000_000m);

        RuleFor(x => x.ContactEmail)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(256);
    }
}

public sealed class UpdateVendorRequestValidator : AbstractValidator<UpdateVendorRequest>
{
    public UpdateVendorRequestValidator()
    {
        RuleFor(x => x.LegalName)
            .NotEmpty()
            .MinimumLength(3)
            .MaximumLength(160);

        RuleFor(x => x.Category)
            .NotEmpty()
            .MinimumLength(2)
            .MaximumLength(60);

        RuleFor(x => x.RiskRating).IsInEnum();

        RuleFor(x => x.AnnualContractCap)
            .GreaterThan(0m)
            .LessThanOrEqualTo(500_000_000m);

        RuleFor(x => x.ContactEmail)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(256);
    }
}

public sealed class RecordVendorSpendRequestValidator : AbstractValidator<RecordVendorSpendRequest>
{
    public RecordVendorSpendRequestValidator()
    {
        RuleFor(x => x.Amount)
            .GreaterThan(0m)
            .LessThanOrEqualTo(500_000_000m);

        RuleFor(x => x.ReferenceCode)
            .NotEmpty()
            .MinimumLength(3)
            .MaximumLength(64);

        RuleFor(x => x.Notes)
            .MaximumLength(500)
            .When(x => x.Notes is not null);
    }
}

public sealed class CreateApprovalPolicyRequestValidator : AbstractValidator<CreateApprovalPolicyRequest>
{
    public CreateApprovalPolicyRequestValidator()
    {
        RuleFor(x => x.DepartmentCode)
            .NotEmpty()
            .MaximumLength(20)
            .Matches("^[A-Za-z0-9_-]+$").WithMessage("DepartmentCode may only contain letters, digits, hyphens, and underscores.");

        RuleFor(x => x.MinAmount)
            .GreaterThanOrEqualTo(0m);

        RuleFor(x => x.MaxAmount)
            .GreaterThan(x => x.MinAmount).WithMessage("MaxAmount must be strictly greater than MinAmount.")
            .LessThanOrEqualTo(1_000_000_000m);

        RuleFor(x => x.RequiredApproverRole)
            .NotEmpty()
            .MinimumLength(2)
            .MaximumLength(60);

        RuleFor(x => x.SlaHours)
            .GreaterThan(0)
            .LessThanOrEqualTo(720);
    }
}

public sealed class EvaluateApprovalRequestValidator : AbstractValidator<EvaluateApprovalRequest>
{
    public EvaluateApprovalRequestValidator()
    {
        RuleFor(x => x.DepartmentCode)
            .NotEmpty()
            .MaximumLength(20)
            .Matches("^[A-Za-z0-9_-]+$").WithMessage("DepartmentCode may only contain letters, digits, hyphens, and underscores.");

        RuleFor(x => x.Amount)
            .GreaterThanOrEqualTo(0m)
            .LessThanOrEqualTo(1_000_000_000m);

        RuleFor(x => x.RequesterEmail)
            .EmailAddress()
            .MaximumLength(256)
            .When(x => !string.IsNullOrWhiteSpace(x.RequesterEmail));
    }
}

public sealed class ConfigureApprovalDelegationRequestValidator : AbstractValidator<ConfigureApprovalDelegationRequest>
{
    public ConfigureApprovalDelegationRequestValidator()
    {
        RuleFor(x => x.DelegateApproverEmail)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(256);

        RuleFor(x => x.EndsAtUtc)
            .GreaterThan(x => x.StartsAtUtc)
            .WithMessage("Delegation end time must be strictly after start time.");

        RuleFor(x => x.Reason)
            .NotEmpty()
            .MinimumLength(3)
            .MaximumLength(300);
    }
}
