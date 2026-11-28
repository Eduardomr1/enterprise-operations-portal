using OpsCore.Application.Abstractions;
using OpsCore.Application.DTOs;
using OpsCore.Domain.Entities;
using OpsCore.Domain.Enums;
using OpsCore.Domain.Exceptions;

namespace OpsCore.Application.Services;

public interface IAuthService
{
    Task<AuthResponse> RegisterAsync(RegisterRequest request, string? ipAddress, CancellationToken cancellationToken = default);
    Task<AuthResponse> LoginAsync(LoginRequest request, string? ipAddress, CancellationToken cancellationToken = default);
    Task<AuthResponse> RefreshAsync(RefreshTokenRequest request, string? ipAddress, CancellationToken cancellationToken = default);
    Task RevokeAsync(RevokeTokenRequest request, string? ipAddress, CancellationToken cancellationToken = default);
    Task<UserProfileDto> GetProfileAsync(Guid userId, CancellationToken cancellationToken = default);
}

public sealed class AuthService(
    IUserRepository userRepository,
    IDepartmentRepository departmentRepository,
    IPasswordHasher passwordHasher,
    ITokenService tokenService,
    IAuditService auditService,
    IUnitOfWork unitOfWork) : IAuthService
{
    public async Task<AuthResponse> RegisterAsync(RegisterRequest request, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var existing = await userRepository.GetByEmailAsync(request.Email, cancellationToken);
        if (existing is not null)
        {
            throw new ConflictException("auth.email_exists", $"An account with email '{request.Email}' already exists.");
        }

        Department? department = null;
        if (request.DepartmentId.HasValue)
        {
            department = await departmentRepository.GetByIdAsync(request.DepartmentId.Value, cancellationToken)
                ?? throw new NotFoundException(nameof(Department), request.DepartmentId.Value);
        }

        var passwordHash = passwordHasher.Hash(request.Password);
        var user = new ApplicationUser(request.Email, request.FullName, passwordHash, request.Role, request.DepartmentId);

        await userRepository.AddAsync(user, cancellationToken);
        var response = await IssueTokenPairAsync(user, department?.Name, Guid.NewGuid(), ipAddress, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return response;
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var user = await userRepository.GetByEmailAsync(request.Email, cancellationToken);
        if (user is null || !user.IsActive || !passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            throw new UnauthorizedDomainException("auth.invalid_credentials", "Invalid email or password.");
        }

        user.RecordLogin();
        var response = await IssueTokenPairAsync(user, user.Department?.Name, Guid.NewGuid(), ipAddress, cancellationToken);
        await auditService.RecordAsync(
            AuditCategory.Auth,
            "Auth.LoginSucceeded",
            nameof(ApplicationUser),
            user.Id.ToString(),
            user.FullName,
            user.Email,
            $"User {user.Email} ({user.Role}) authenticated successfully.",
            new
            {
                Role = user.Role.ToString(),
                IpAddress = ipAddress ?? "unknown",
                DepartmentCode = user.Department?.Code
            },
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return response;
    }

    public async Task<AuthResponse> RefreshAsync(RefreshTokenRequest request, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var incomingHash = tokenService.HashToken(request.RefreshToken);
        var storedToken = await userRepository.GetRefreshTokenByHashAsync(incomingHash, cancellationToken);

        if (storedToken is null)
        {
            throw new UnauthorizedDomainException("auth.invalid_refresh_token", "Refresh token is invalid.");
        }

        var now = DateTime.UtcNow;

        // Reuse detection: if an already-revoked token is replayed, revoke the entire token family immediately.
        if (storedToken.IsRevoked)
        {
            await userRepository.RevokeTokenFamilyAsync(
                storedToken.TokenFamilyId,
                "Refresh token reuse detected — entire family revoked.",
                ipAddress,
                cancellationToken);
            await auditService.RecordAsync(
                AuditCategory.Auth,
                "Auth.TokenReuseDetected",
                nameof(RefreshToken),
                storedToken.TokenFamilyId.ToString(),
                storedToken.User?.FullName ?? "Security Monitor",
                storedToken.User?.Email ?? "security@opscore.local",
                $"Refresh token replay detected for token family {storedToken.TokenFamilyId}; entire session family revoked.",
                new
                {
                    storedToken.UserId,
                    storedToken.TokenFamilyId,
                    ReplayedTokenId = storedToken.Id,
                    IpAddress = ipAddress ?? "unknown",
                    OriginalReasonRevoked = storedToken.ReasonRevoked
                },
                cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);

            throw new UnauthorizedDomainException(
                "auth.refresh_token_reuse_detected",
                "Refresh token reuse detected. Session family has been revoked for security.");
        }

        if (storedToken.IsExpired(now))
        {
            storedToken.Revoke("Expired", ipAddress, utcNow: now);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            throw new UnauthorizedDomainException("auth.refresh_token_expired", "Refresh token has expired.");
        }

        var user = storedToken.User ?? await userRepository.GetByIdAsync(storedToken.UserId, cancellationToken);
        if (user is null || !user.IsActive)
        {
            throw new UnauthorizedDomainException("auth.user_inactive", "User account is inactive or unavailable.");
        }

        var newAccess = tokenService.GenerateAccessToken(user);
        var rawRefreshToken = tokenService.GenerateRefreshToken();
        var newRefreshHash = tokenService.HashToken(rawRefreshToken);
        var newRefreshExpires = now.AddDays(tokenService.RefreshTokenLifetimeDays);

        storedToken.Revoke("Rotated", ipAddress, replacedByTokenHash: newRefreshHash, utcNow: now);

        var replacementToken = new RefreshToken(
            user.Id,
            newRefreshHash,
            newAccess.JwtId,
            storedToken.TokenFamilyId,
            newRefreshExpires,
            ipAddress);

        await userRepository.AddRefreshTokenAsync(replacementToken, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new AuthResponse(
            newAccess.Token,
            newAccess.ExpiresAtUtc,
            rawRefreshToken,
            newRefreshExpires,
            MapProfile(user, user.Department?.Name));
    }

    public async Task RevokeAsync(RevokeTokenRequest request, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var tokenHash = tokenService.HashToken(request.RefreshToken);
        var storedToken = await userRepository.GetRefreshTokenByHashAsync(tokenHash, cancellationToken);
        if (storedToken is null)
        {
            return;
        }

        storedToken.Revoke("Revoked by user logout", ipAddress);
        await unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task<UserProfileDto> GetProfileAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await userRepository.GetByIdAsync(userId, cancellationToken)
            ?? throw new NotFoundException(nameof(ApplicationUser), userId);

        return MapProfile(user, user.Department?.Name);
    }

    private async Task<AuthResponse> IssueTokenPairAsync(
        ApplicationUser user,
        string? departmentName,
        Guid tokenFamilyId,
        string? ipAddress,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var accessToken = tokenService.GenerateAccessToken(user);
        var rawRefreshToken = tokenService.GenerateRefreshToken();
        var refreshHash = tokenService.HashToken(rawRefreshToken);
        var refreshExpires = now.AddDays(tokenService.RefreshTokenLifetimeDays);

        var refreshEntity = new RefreshToken(
            user.Id,
            refreshHash,
            accessToken.JwtId,
            tokenFamilyId,
            refreshExpires,
            ipAddress);

        await userRepository.AddRefreshTokenAsync(refreshEntity, cancellationToken);

        return new AuthResponse(
            accessToken.Token,
            accessToken.ExpiresAtUtc,
            rawRefreshToken,
            refreshExpires,
            MapProfile(user, departmentName));
    }

    private static UserProfileDto MapProfile(ApplicationUser user, string? departmentName) =>
        new(
            user.Id,
            user.Email,
            user.FullName,
            user.Role.ToString(),
            user.DepartmentId,
            departmentName,
            user.LastLoginAtUtc);
}
