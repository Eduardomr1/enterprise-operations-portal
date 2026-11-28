using OpsCore.Domain.Entities;
using OpsCore.Domain.Enums;
using OpsCore.Domain.Exceptions;
using FluentAssertions;
using Xunit;

namespace OpsCore.UnitTests.Domain;

public sealed class OperationalOrderStateMachineTests
{
    private static OperationalOrder CreateDraftOrder(DateTime? dueDateUtc = null) =>
        new(
            "ORD-2026-0100",
            "Cluster Migration",
            "Migrate production nodes to SQL Server 2022.",
            Guid.NewGuid(),
            Guid.NewGuid(),
            OrderCategory.Infrastructure,
            OrderPriority.High,
            dueDateUtc ?? DateTime.UtcNow.AddDays(10),
            10_000m);

    [Fact]
    public void AddLine_RecalculatesEstimatedAmountFromLineTotals()
    {
        var order = CreateDraftOrder();

        order.AddLine("SKU-A", "Server License", 2m, 4_500m);
        order.AddLine("SKU-B", "Migration Engineering", 10m, 350m);

        order.Lines.Should().HaveCount(2);
        order.EstimatedAmount.Should().Be(12_500m);
    }

    [Fact]
    public void FullValidLifecycle_TransitionsCleanlyToCompleted()
    {
        var order = CreateDraftOrder();
        var approverId = Guid.NewGuid();

        order.SubmitForApproval();
        order.Status.Should().Be(OrderStatus.PendingApproval);

        order.Approve(approverId);
        order.Status.Should().Be(OrderStatus.Approved);
        order.ApprovedByUserId.Should().Be(approverId);

        order.StartExecution();
        order.Status.Should().Be(OrderStatus.InProgress);

        order.Complete(9_250m);
        order.Status.Should().Be(OrderStatus.Completed);
        order.ActualAmount.Should().Be(9_250m);
        order.CompletedAtUtc.Should().NotBeNull();
    }

    [Fact]
    public void Approve_DirectlyFromDraft_ThrowsConflictException()
    {
        var order = CreateDraftOrder();

        var act = () => order.Approve(Guid.NewGuid());

        act.Should().Throw<ConflictException>()
            .Where(ex => ex.ErrorCode == "order.invalid_transition");
    }

    [Fact]
    public void AddLine_AfterSubmission_ThrowsConflictException()
    {
        var order = CreateDraftOrder();
        order.SubmitForApproval();

        var act = () => order.AddLine("SKU-X", "Late addition", 1m, 500m);

        act.Should().Throw<ConflictException>()
            .Where(ex => ex.ErrorCode == "order.immutable_lines");
    }

    [Fact]
    public void IsOverdue_ActivePastDueDate_ReturnsTrue_CompletedReturnsFalse()
    {
        var now = DateTime.UtcNow;
        var order = CreateDraftOrder(dueDateUtc: now.AddDays(-1));
        order.SubmitForApproval();

        order.IsOverdue(now).Should().BeTrue();

        order.Approve(Guid.NewGuid());
        order.Complete(10_000m);
        order.IsOverdue(now).Should().BeFalse();
    }
}
