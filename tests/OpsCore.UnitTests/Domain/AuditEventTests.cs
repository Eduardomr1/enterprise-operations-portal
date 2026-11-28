using System.Reflection;
using OpsCore.Domain.Entities;
using OpsCore.Domain.Enums;
using OpsCore.Domain.Exceptions;
using FluentAssertions;
using Xunit;

namespace OpsCore.UnitTests.Domain;

public sealed class AuditEventTests
{
    [Fact]
    public void Create_ValidInputs_NormalizesFieldsEnforcesUtcAndIsStrictlyImmutable()
    {
        var unspecifiedTime = new DateTime(2026, 11, 28, 18, 30, 0, DateTimeKind.Unspecified);

        var auditEvent = AuditEvent.Create(
            AuditCategory.Orders,
            "  Order.Approved  ",
            " OperationalOrder ",
            " 33333333-3333-3333-3333-333333333301 ",
            "  Eduardo Maytorena ",
            "  ADMIN@OPSCORE.LOCAL ",
            "  Approved operational order ORD-2026-0001.  ",
            "{\"orderNumber\":\"ORD-2026-0001\"}",
            unspecifiedTime);

        auditEvent.Id.Should().NotBeEmpty();
        auditEvent.Category.Should().Be(AuditCategory.Orders);
        auditEvent.Action.Should().Be("Order.Approved");
        auditEvent.EntityType.Should().Be("OperationalOrder");
        auditEvent.EntityId.Should().Be("33333333-3333-3333-3333-333333333301");
        auditEvent.ActorName.Should().Be("Eduardo Maytorena");
        auditEvent.ActorEmail.Should().Be("admin@opscore.local");
        auditEvent.Summary.Should().Be("Approved operational order ORD-2026-0001.");
        auditEvent.MetadataJson.Should().Be("{\"orderNumber\":\"ORD-2026-0001\"}");
        auditEvent.OccurredAtUtc.Kind.Should().Be(DateTimeKind.Utc);
        auditEvent.OccurredAtUtc.Should().Be(new DateTime(2026, 11, 28, 18, 30, 0, DateTimeKind.Utc));

        // Ensure immutability: no public setters on any property
        var publicSetters = typeof(AuditEvent)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.SetMethod is { IsPublic: true })
            .ToList();
        publicSetters.Should().BeEmpty();
    }

    [Fact]
    public void Create_BlankActorAndMetadata_UsesSafeSystemDefaults()
    {
        var auditEvent = AuditEvent.Create(
            AuditCategory.Auth,
            "Auth.TokenReuseDetected",
            "RefreshToken",
            Guid.NewGuid().ToString(),
            "   ",
            null,
            "Token replay detected and revoked.",
            "   ");

        auditEvent.ActorName.Should().Be("System");
        auditEvent.ActorEmail.Should().Be("system@opscore.local");
        auditEvent.MetadataJson.Should().Be("{}");
    }

    [Theory]
    [InlineData("", "OperationalOrder", "123", "Summary", "audit.invalid_action")]
    [InlineData("Order.Approved", "   ", "123", "Summary", "audit.invalid_entity_type")]
    [InlineData("Order.Approved", "OperationalOrder", "", "Summary", "audit.invalid_entity_id")]
    [InlineData("Order.Approved", "OperationalOrder", "123", "  ", "audit.invalid_summary")]
    public void Create_MissingRequiredFields_ThrowsBusinessRuleValidationException(
        string action,
        string entityType,
        string entityId,
        string summary,
        string expectedErrorCode)
    {
        var act = () => AuditEvent.Create(
            AuditCategory.Finance,
            action,
            entityType,
            entityId,
            "Actor",
            "actor@opscore.local",
            summary);

        act.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == expectedErrorCode && ex.StatusCode == 422);
    }
}
