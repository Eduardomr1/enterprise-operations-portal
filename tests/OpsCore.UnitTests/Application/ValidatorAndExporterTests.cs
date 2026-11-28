using System.Text;
using System.Text.Json;
using OpsCore.Application.DTOs;
using OpsCore.Application.Validators;
using OpsCore.Domain.Entities;
using OpsCore.Domain.Enums;
using OpsCore.Infrastructure.Integrations;
using OpsCore.Infrastructure.Reporting;
using FluentAssertions;
using Xunit;

namespace OpsCore.UnitTests.Application;

public sealed class ValidatorAndExporterTests
{
    [Fact]
    public void CreateOrderValidator_RejectsMissingAmountAndLines()
    {
        var validator = new CreateOrderRequestValidator();
        var request = new CreateOrderRequest(
            "Valid Title Here",
            "Description",
            Guid.NewGuid(),
            OrderCategory.Software,
            OrderPriority.Medium,
            DateTime.UtcNow.AddDays(5),
            EstimatedAmount: null,
            Currency: "USD",
            Lines: null);

        var result = validator.Validate(request);

        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void WebhookPayloadBuilder_CreatesValidMondayGraphQlAndHmacSignature()
    {
        var sub = new WebhookSubscription(
            "Monday Board",
            WebhookProvider.MondayCom,
            "http://localhost:5100/api/v1/webhooks/simulator/monday",
            "super-secure-hmac-secret-123",
            ["order.approved"],
            "board-999");

        var order = new OperationalOrder(
            "ORD-2026-0777",
            "Deploy Kubernetes Ingress",
            "Roll out HA ingress controllers.",
            Guid.NewGuid(),
            Guid.NewGuid(),
            OrderCategory.Infrastructure,
            OrderPriority.Critical,
            DateTime.UtcNow.AddDays(7),
            35_000m);

        var payload = WebhookPayloadBuilder.BuildOrderPayload(sub, "order.approved", order, "ENG-03", "Eduardo Maytorena");
        var signature = WebhookPayloadBuilder.ComputeSignature(payload, sub.SigningSecret);

        using var doc = JsonDocument.Parse(payload);
        doc.RootElement.GetProperty("provider").GetString().Should().Be("MondayCom");
        doc.RootElement.GetProperty("graphql").GetProperty("variables").GetProperty("boardId").GetString().Should().Be("board-999");

        WebhookPayloadBuilder.VerifySignature(payload, sub.SigningSecret, signature).Should().BeTrue();
        WebhookPayloadBuilder.VerifySignature(payload + " ", sub.SigningSecret, signature).Should().BeFalse();
        WebhookPayloadBuilder.VerifySignature(payload, "wrong-secret", signature).Should().BeFalse();
    }

    [Fact]
    public void CsvReportExporter_EscapesCommasAndQuotesPerRfc4180()
    {
        var exporter = new CsvReportExporter();
        var order = new OperationalOrderSummaryDto(
            Guid.NewGuid(),
            "ORD-2026-0010",
            "Hardware, \"Tier-1\" Rack",
            Guid.NewGuid(),
            "ENG-03",
            "Platform Engineering",
            "Infrastructure",
            "High",
            "Approved",
            12500.50m,
            null,
            "USD",
            new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
            false,
            "Wrike",
            "WRK-TASK-12345",
            new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));

        var bytes = exporter.ExportOrdersCsv([order]);
        var csv = Encoding.UTF8.GetString(bytes.Skip(3).ToArray()); // Skip UTF-8 BOM

        bytes.Take(3).Should().Equal(Encoding.UTF8.GetPreamble());
        csv.Should().Contain("\"Hardware, \"\"Tier-1\"\" Rack\"");
        csv.Should().Contain("12500.50");
    }

    [Fact]
    public void CsvReportExporter_ExportAuditCsv_EscapesJsonMetadataAndSummaryPerRfc4180()
    {
        var exporter = new CsvReportExporter();
        var eventId = Guid.Parse("77777777-7777-7777-7777-777777777701");
        var auditEvent = new AuditEventDto(
            eventId,
            "Orders",
            "Order.Approved",
            "OperationalOrder",
            "33333333-3333-3333-3333-333333333301",
            "Eduardo Maytorena",
            "admin@opscore.local",
            "Approved order \"ORD-2026-0099\", reserving 25000.00 USD.",
            "{\"orderNumber\":\"ORD-2026-0099\",\"departmentCode\":\"ENG-03\"}",
            new DateTime(2026, 11, 28, 19, 0, 0, DateTimeKind.Utc));

        var bytes = exporter.ExportAuditCsv([auditEvent]);
        var csv = Encoding.UTF8.GetString(bytes.Skip(3).ToArray());

        bytes.Take(3).Should().Equal(Encoding.UTF8.GetPreamble());
        csv.Should().StartWith("Id,OccurredAtUtc,Category,Action,EntityType,EntityId,ActorName,ActorEmail,Summary,MetadataJson");
        csv.Should().Contain(eventId.ToString("D"));
        csv.Should().Contain("\"Approved order \"\"ORD-2026-0099\"\", reserving 25000.00 USD.\"");
        csv.Should().Contain("\"{\"\"orderNumber\"\":\"\"ORD-2026-0099\"\",\"\"departmentCode\"\":\"\"ENG-03\"\"}\"");
    }
}
