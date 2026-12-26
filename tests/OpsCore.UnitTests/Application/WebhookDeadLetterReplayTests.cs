using FluentAssertions;
using OpsCore.Application.Abstractions;
using OpsCore.Application.DTOs;
using OpsCore.Application.Services;
using OpsCore.Domain.Entities;
using OpsCore.Domain.Enums;
using OpsCore.Domain.Exceptions;
using Xunit;

namespace OpsCore.UnitTests.Application;

public sealed class WebhookDeadLetterReplayTests
{
    [Fact]
    public void WebhookDeliveryLog_ExhaustingMaxRetries_TransitionsToDeadLetterWithExponentialBackoffHistory()
    {
        var log = new WebhookDeliveryLog(
            Guid.NewGuid(),
            "order.approved",
            Guid.NewGuid(),
            "{\"order\":\"ORD-2026-0001\"}",
            "sha256=deadbeef");

        // Attempt 1 fails -> Failed with exponential backoff scheduled
        log.RecordAttempt(503, "Service Unavailable", 120, succeeded: false, maxRetries: 2);
        log.Status.Should().Be(WebhookDeliveryStatus.Failed);
        log.AttemptCount.Should().Be(1);
        log.NextRetryAtUtc.Should().NotBeNull();

        // Attempt 2 fails -> DeadLetter, no automatic next retry
        log.RecordAttempt(503, "Service Unavailable", 140, succeeded: false, maxRetries: 2);
        log.Status.Should().Be(WebhookDeliveryStatus.DeadLetter);
        log.AttemptCount.Should().Be(2);
        log.NextRetryAtUtc.Should().BeNull();
        log.CanReplayFromDeadLetter().Should().BeTrue();
    }

    [Fact]
    public async Task ReplayDeadLetterAsync_AlreadyDeliveredLog_IsIdempotentAndSkipsRedispatch()
    {
        var subscription = new WebhookSubscription(
            "Monday Board",
            WebhookProvider.MondayCom,
            "https://example.invalid/monday",
            "super-secret-signing-key-123",
            ["order.approved"],
            "BOARD-100",
            maxRetries: 2);

        var log = new WebhookDeliveryLog(subscription.Id, "order.approved", Guid.NewGuid(), "{}", "sha256=abc");
        log.RecordAttempt(202, "{\"externalTaskId\":\"MON-1\"}", 45, succeeded: true, maxRetries: 2);

        var repo = new InMemoryWebhookRepo(subscription, log);
        var dispatcher = new CountingWebhookDispatcher(shouldSucceed: true);
        var audit = new NoOpAuditService();
        var uow = new NoOpUnitOfWork();

        var service = new WebhookManagementService(repo, dispatcher, audit, uow);

        var result = await service.ReplayDeadLetterAsync(log.Id, "Admin User", "admin@opscore.local");

        result.AlreadyDelivered.Should().BeTrue();
        result.Replayed.Should().BeFalse();
        result.Delivery.Status.Should().Be(nameof(WebhookDeliveryStatus.Delivered));
        dispatcher.RetryCalls.Should().Be(0);
    }

    [Fact]
    public async Task ReplayDeadLetterAsync_DeadLetterLog_DispatchesRecordsAuditAndTracksReplayCount()
    {
        var subscription = new WebhookSubscription(
            "Wrike Folder",
            WebhookProvider.Wrike,
            "https://example.invalid/wrike",
            "super-secret-signing-key-123",
            ["order.approved"],
            "FOLDER-200",
            maxRetries: 1);

        var log = new WebhookDeliveryLog(subscription.Id, "order.approved", Guid.NewGuid(), "{}", "sha256=abc");
        log.RecordAttempt(502, "Bad Gateway", 80, succeeded: false, maxRetries: 1);
        log.Status.Should().Be(WebhookDeliveryStatus.DeadLetter);

        var repo = new InMemoryWebhookRepo(subscription, log);
        var dispatcher = new CountingWebhookDispatcher(shouldSucceed: true);
        var audit = new NoOpAuditService();
        var uow = new NoOpUnitOfWork();

        var service = new WebhookManagementService(repo, dispatcher, audit, uow);

        var firstReplay = await service.ReplayDeadLetterAsync(log.Id, "Admin User", "admin@opscore.local");
        firstReplay.Replayed.Should().BeTrue();
        firstReplay.AlreadyDelivered.Should().BeFalse();
        firstReplay.Delivery.Status.Should().Be(nameof(WebhookDeliveryStatus.Delivered));
        log.ReplayCount.Should().Be(1);
        log.LastReplayedAtUtc.Should().NotBeNull();
        dispatcher.RetryCalls.Should().Be(1);
        audit.RecordedActions.Should().Contain("Webhook.DeadLetterReplayed");

        // Second replay of the now-delivered log must be idempotent
        var secondReplay = await service.ReplayDeadLetterAsync(log.Id, "Admin User", "admin@opscore.local");
        secondReplay.Replayed.Should().BeFalse();
        secondReplay.AlreadyDelivered.Should().BeTrue();
        dispatcher.RetryCalls.Should().Be(1);
    }

    [Fact]
    public async Task ReplayDeadLetterAsync_PendingLog_ThrowsConflictException()
    {
        var subscription = new WebhookSubscription(
            "Generic Hook",
            WebhookProvider.GenericWebhook,
            "https://example.invalid/hook",
            "super-secret-signing-key-123",
            ["*"],
            "WS-1",
            maxRetries: 3);

        var pendingLog = new WebhookDeliveryLog(subscription.Id, "order.approved", Guid.NewGuid(), "{}", "sha256=abc");

        var repo = new InMemoryWebhookRepo(subscription, pendingLog);
        var service = new WebhookManagementService(repo, new CountingWebhookDispatcher(true), new NoOpAuditService(), new NoOpUnitOfWork());

        var act = () => service.ReplayDeadLetterAsync(pendingLog.Id, "Admin User", "admin@opscore.local");

        await act.Should().ThrowAsync<ConflictException>()
            .Where(ex => ex.ErrorCode == "webhook.not_dead_letter");
    }

    private sealed class InMemoryWebhookRepo(WebhookSubscription subscription, WebhookDeliveryLog log) : IWebhookRepository
    {
        public Task<IReadOnlyList<WebhookSubscription>> GetSubscriptionsAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<WebhookSubscription>>([subscription]);

        public Task<WebhookSubscription?> GetSubscriptionByIdAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult(id == subscription.Id ? subscription : null);

        public Task<IReadOnlyList<WebhookSubscription>> GetActiveSubscriptionsForEventAsync(string eventType, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<WebhookSubscription>>([subscription]);

        public Task AddSubscriptionAsync(WebhookSubscription s, CancellationToken ct = default) => Task.CompletedTask;
        public Task AddDeliveryLogAsync(WebhookDeliveryLog l, CancellationToken ct = default) => Task.CompletedTask;

        public Task<WebhookDeliveryLog?> GetDeliveryLogByIdAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult(id == log.Id ? log : null);

        public Task<IReadOnlyList<WebhookDeliveryLog>> GetRecentDeliveryLogsAsync(Guid? subscriptionId = null, int limit = 50, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<WebhookDeliveryLog>>([log]);

        public Task<IReadOnlyList<WebhookDeliveryLog>> GetDeadLetterDeliveriesAsync(Guid? subscriptionId = null, int limit = 50, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<WebhookDeliveryLog>>(log.Status == WebhookDeliveryStatus.DeadLetter ? [log] : []);
    }

    private sealed class CountingWebhookDispatcher(bool shouldSucceed) : IWebhookDispatcher
    {
        public int RetryCalls { get; private set; }

        public Task<WebhookDispatchSummaryDto> DispatchOrderEventAsync(string eventType, OperationalOrder order, string departmentCode, string actorName, CancellationToken ct = default) =>
            throw new NotImplementedException();

        public Task<WebhookDeliveryLogDto> SendTestEventAsync(WebhookSubscription subscription, string actorName, CancellationToken ct = default) =>
            throw new NotImplementedException();

        public Task<WebhookDeliveryLogDto> RetryDeliveryAsync(WebhookDeliveryLog deliveryLog, WebhookSubscription subscription, CancellationToken ct = default)
        {
            RetryCalls++;
            deliveryLog.RecordAttempt(shouldSucceed ? 202 : 500, shouldSucceed ? "ok" : "err", 25, shouldSucceed, subscription.MaxRetries);
            return Task.FromResult(WebhookManagementService.MapLog(deliveryLog));
        }
    }

    private sealed class NoOpAuditService : IAuditService
    {
        public List<string> RecordedActions { get; } = [];

        public Task RecordAsync(AuditCategory category, string action, string entityType, string entityId, string? actorName, string? actorEmail, string summary, object? metadata = null, CancellationToken ct = default)
        {
            RecordedActions.Add(action);
            return Task.CompletedTask;
        }

        public Task<OpsCore.Application.Common.PagedResult<AuditEventDto>> GetPagedAsync(AuditFilterQuery query, CancellationToken ct = default) =>
            throw new NotImplementedException();

        public Task<byte[]> ExportCsvAsync(AuditFilterQuery query, CancellationToken ct = default) =>
            throw new NotImplementedException();
    }

    private sealed class NoOpUnitOfWork : IUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken ct = default) => Task.FromResult(1);
        public Task<TResult> ExecuteInTransactionAsync<TResult>(Func<CancellationToken, Task<TResult>> operation, CancellationToken ct = default) => operation(ct);
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default) => operation(ct);
    }
}
