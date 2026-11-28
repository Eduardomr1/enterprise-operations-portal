using OpsCore.Domain.Common;
using OpsCore.Domain.Enums;
using OpsCore.Domain.Exceptions;

namespace OpsCore.Domain.Entities;

public sealed class ApplicationUser : Entity
{
    public string Email { get; private set; } = string.Empty;
    public string FullName { get; private set; } = string.Empty;
    public string PasswordHash { get; private set; } = string.Empty;
    public UserRole Role { get; private set; }
    public Guid? DepartmentId { get; private set; }
    public Department? Department { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTime? LastLoginAtUtc { get; private set; }

    private ApplicationUser() { }

    public ApplicationUser(
        string email,
        string fullName,
        string passwordHash,
        UserRole role,
        Guid? departmentId = null,
        Guid? id = null)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new BusinessRuleValidationException("user.invalid_email", "User email is required.");
        }

        if (string.IsNullOrWhiteSpace(fullName))
        {
            throw new BusinessRuleValidationException("user.invalid_name", "User full name is required.");
        }

        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            throw new BusinessRuleValidationException("user.invalid_password_hash", "Password hash is required.");
        }

        if (id.HasValue)
        {
            Id = id.Value;
        }

        Email = email.Trim().ToLowerInvariant();
        FullName = fullName.Trim();
        PasswordHash = passwordHash;
        Role = role;
        DepartmentId = departmentId;
        IsActive = true;
    }

    public void RecordLogin(DateTime? utcNow = null)
    {
        LastLoginAtUtc = utcNow ?? DateTime.UtcNow;
        Touch(LastLoginAtUtc);
    }

    public void UpdatePasswordHash(string newPasswordHash)
    {
        if (string.IsNullOrWhiteSpace(newPasswordHash))
        {
            throw new BusinessRuleValidationException("user.invalid_password_hash", "Password hash cannot be empty.");
        }

        PasswordHash = newPasswordHash;
        Touch();
    }
}

public sealed class RefreshToken : Entity
{
    public Guid UserId { get; private set; }
    public ApplicationUser? User { get; private set; }
    public string TokenHash { get; private set; } = string.Empty;
    public string JwtId { get; private set; } = string.Empty;
    public Guid TokenFamilyId { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public string? CreatedByIp { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }
    public string? RevokedByIp { get; private set; }
    public string? ReplacedByTokenHash { get; private set; }
    public string? ReasonRevoked { get; private set; }

    public bool IsRevoked => RevokedAtUtc.HasValue;
    public bool IsExpired(DateTime utcNow) => utcNow >= ExpiresAtUtc;
    public bool IsActive(DateTime utcNow) => !IsRevoked && !IsExpired(utcNow);

    private RefreshToken() { }

    public RefreshToken(
        Guid userId,
        string tokenHash,
        string jwtId,
        Guid tokenFamilyId,
        DateTime expiresAtUtc,
        string? createdByIp)
    {
        UserId = userId;
        TokenHash = tokenHash;
        JwtId = jwtId;
        TokenFamilyId = tokenFamilyId;
        ExpiresAtUtc = expiresAtUtc;
        CreatedByIp = createdByIp;
    }

    public void Revoke(string reason, string? ipAddress, string? replacedByTokenHash = null, DateTime? utcNow = null)
    {
        if (IsRevoked)
        {
            return;
        }

        RevokedAtUtc = utcNow ?? DateTime.UtcNow;
        RevokedByIp = ipAddress;
        ReasonRevoked = reason;
        ReplacedByTokenHash = replacedByTokenHash;
        Touch(RevokedAtUtc);
    }
}
