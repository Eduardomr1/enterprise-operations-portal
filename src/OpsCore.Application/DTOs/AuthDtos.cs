using OpsCore.Domain.Enums;

namespace OpsCore.Application.DTOs;

public sealed record RegisterRequest(
    string Email,
    string FullName,
    string Password,
    UserRole Role = UserRole.Operator,
    Guid? DepartmentId = null);

public sealed record LoginRequest(
    string Email,
    string Password);

public sealed record RefreshTokenRequest(
    string RefreshToken);

public sealed record RevokeTokenRequest(
    string RefreshToken);

public sealed record UserProfileDto(
    Guid Id,
    string Email,
    string FullName,
    string Role,
    Guid? DepartmentId,
    string? DepartmentName,
    DateTime? LastLoginAtUtc);

public sealed record AuthResponse(
    string AccessToken,
    DateTime AccessTokenExpiresAtUtc,
    string RefreshToken,
    DateTime RefreshTokenExpiresAtUtc,
    UserProfileDto User);
