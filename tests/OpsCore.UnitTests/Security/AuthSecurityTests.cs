using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using OpsCore.Domain.Entities;
using OpsCore.Domain.Enums;
using OpsCore.Infrastructure.Security;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Xunit;

namespace OpsCore.UnitTests.Security;

public sealed class AuthSecurityTests
{
    [Fact]
    public void Pbkdf2PasswordHasher_UsesRandomSaltAndVerifiesCorrectly()
    {
        var hasher = new Pbkdf2PasswordHasher();

        var hash1 = hasher.Hash("EnterprisePass2026!");
        var hash2 = hasher.Hash("EnterprisePass2026!");

        hash1.Should().NotBe(hash2);
        hasher.Verify("EnterprisePass2026!", hash1).Should().BeTrue();
        hasher.Verify("EnterprisePass2026!", hash2).Should().BeTrue();
        hasher.Verify("WrongPassword!", hash1).Should().BeFalse();
        hasher.Verify("EnterprisePass2026!", "corrupted-hash").Should().BeFalse();
    }

    [Fact]
    public void JwtTokenService_GeneratesValidClaimsAndDeterministicRefreshHashes()
    {
        var opts = Options.Create(new JwtOptions
        {
            Issuer = "OpsCore.Test",
            Audience = "OpsCore.Portal",
            SigningKey = "SuperSecretUnitTestSigningKey_AtLeast32CharsLong!",
            AccessTokenLifetimeMinutes = 15,
            RefreshTokenLifetimeDays = 7
        });
        var service = new JwtTokenService(opts);
        var deptId = Guid.NewGuid();
        var user = new ApplicationUser("tester@opscore.local", "Test User", "hashed", UserRole.OperationsManager, deptId);

        var access = service.GenerateAccessToken(user);
        var refresh1 = service.GenerateRefreshToken();
        var refresh2 = service.GenerateRefreshToken();

        refresh1.Should().NotBe(refresh2);
        service.HashToken(refresh1).Should().Be(service.HashToken(refresh1));
        service.HashToken(refresh1).Should().HaveLength(64);

        var parsed = new JwtSecurityTokenHandler().ReadJwtToken(access.Token);
        parsed.Issuer.Should().Be("OpsCore.Test");
        parsed.Claims.Should().Contain(c => c.Type == JwtRegisteredClaimNames.Sub && c.Value == user.Id.ToString());
        parsed.Claims.Should().Contain(c => c.Type == ClaimTypes.Role && c.Value == "OperationsManager");
        parsed.Claims.Should().Contain(c => c.Type == "dept_id" && c.Value == deptId.ToString());
    }
}
