namespace OpsCore.Domain.Exceptions;

public abstract class DomainException(string errorCode, string message, int statusCode) : Exception(message)
{
    public string ErrorCode { get; } = errorCode;
    public int StatusCode { get; } = statusCode;
}

public sealed class NotFoundException(string resourceName, object identifier)
    : DomainException("resource.not_found", $"{resourceName} '{identifier}' was not found.", 404);

public sealed class BusinessRuleValidationException(string errorCode, string message)
    : DomainException(errorCode, message, 422);

public sealed class ConflictException(string errorCode, string message)
    : DomainException(errorCode, message, 409);

public sealed class UnauthorizedDomainException(string errorCode, string message)
    : DomainException(errorCode, message, 401);

public sealed class ForbiddenDomainException(string errorCode, string message)
    : DomainException(errorCode, message, 403);
