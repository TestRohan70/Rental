using FluentAssertions;
using Premisus.Application.Features.NotificationManagement.DTOs;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using Premisus.Application.Features.NotificationManagement.Services;
using Xunit;

namespace Premisus.UnitTests;

[Trait("Category", "Unit")]
public class NotificationQueryServiceTests
{
    private sealed class FakeNotificationQueryRepository : INotificationQueryRepository
    {
        public Task<bool> IsUserActiveAsync(int userId, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public readonly List<NotificationItemDto> Store = new();
        public int? LastRequestedTake { get; private set; }

        public Task<IReadOnlyList<NotificationItemDto>> GetLatestForUserAsync(
            int userId,
            int take,
            CancellationToken cancellationToken = default)
        {
            LastRequestedTake = take;
            IReadOnlyList<NotificationItemDto> items = Store
                .Where(n => n.UserId == userId)
                .OrderByDescending(n => n.CreatedDate)
                .Take(take)
                .ToList();
            return Task.FromResult(items);
        }

        public Task<int> GetUnreadCountAsync(int userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Store.Count(n => n.UserId == userId && !n.IsRead));

        public Task<bool> MarkAsReadAsync(int userId, int notificationId, CancellationToken cancellationToken = default)
        {
            var idx = Store.FindIndex(n => n.Id == notificationId && n.UserId == userId);
            if (idx < 0) return Task.FromResult(false);

            Store[idx] = Store[idx] with { IsRead = true };
            return Task.FromResult(true);
        }

        public Task<int> MarkAllAsReadAsync(int userId, CancellationToken cancellationToken = default)
        {
            int updated = 0;
            for (int i = 0; i < Store.Count; i++)
            {
                if (Store[i].UserId == userId && !Store[i].IsRead)
                {
                    Store[i] = Store[i] with { IsRead = true };
                    updated++;
                }
            }
            return Task.FromResult(updated);
        }
    }

    [Fact]
    public async Task GetForUserAsync_ReturnsUserNotifications_WithUtcKind_AndDefaultLimit()
    {
        var repo = new FakeNotificationQueryRepository();
        repo.Store.Add(new NotificationItemDto(1, 10, 5, "Old", "Msg 1", false, new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Unspecified)));
        repo.Store.Add(new NotificationItemDto(2, 10, null, "New", "Msg 2", true, new DateTime(2026, 12, 2, 9, 0, 0, DateTimeKind.Unspecified)));
        repo.Store.Add(new NotificationItemDto(3, 99, null, "OtherUser", "Secret", false, new DateTime(2026, 12, 3, 10, 0, 0, DateTimeKind.Unspecified)));

        var sut = new NotificationQueryService(repo);
        var items = await sut.GetForUserAsync(10);

        repo.LastRequestedTake.Should().Be(100);
        items.Should().HaveCount(2);
        items[0].Id.Should().Be(2);
        items[1].Id.Should().Be(1);
        items.Should().OnlyContain(i => i.CreatedDate.Kind == DateTimeKind.Utc);
    }

    [Fact]
    public async Task GetForUserAsync_ReturnsEmptyList_WhenUserHasNoNotifications()
    {
        var sut = new NotificationQueryService(new FakeNotificationQueryRepository());
        var items = await sut.GetForUserAsync(42);
        items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetUnreadCountAsync_ReturnsOnlyAuthenticatedUsersUnreadCount()
    {
        var repo = new FakeNotificationQueryRepository();
        repo.Store.Add(new NotificationItemDto(1, 10, null, "A", "M", false, DateTime.UtcNow));
        repo.Store.Add(new NotificationItemDto(2, 10, null, "B", "M", true, DateTime.UtcNow));
        repo.Store.Add(new NotificationItemDto(3, 20, null, "C", "M", false, DateTime.UtcNow));

        var sut = new NotificationQueryService(repo);
        var result = await sut.GetUnreadCountAsync(10);
        result.UnreadCount.Should().Be(1);
    }

    [Fact]
    public async Task MarkAsReadAsync_UpdatesOwnNotification_AndIgnoresOtherUserOrMissingOrInvalidId()
    {
        var repo = new FakeNotificationQueryRepository();
        repo.Store.Add(new NotificationItemDto(1, 10, null, "Mine", "M", false, DateTime.UtcNow));
        repo.Store.Add(new NotificationItemDto(2, 20, null, "Theirs", "M", false, DateTime.UtcNow));

        var sut = new NotificationQueryService(repo);

        // Attempt cross-user mark as read
        await sut.MarkAsReadAsync(10, 2);
        repo.Store.Single(n => n.Id == 2).IsRead.Should().BeFalse();

        // Missing or non-positive IDs are safely ignored
        await sut.MarkAsReadAsync(10, 999);
        await sut.MarkAsReadAsync(10, 0);

        // Valid owned notification becomes read
        await sut.MarkAsReadAsync(10, 1);
        repo.Store.Single(n => n.Id == 1).IsRead.Should().BeTrue();
    }

    [Fact]
    public async Task MarkAllAsReadAsync_AffectsOnlyTargetUser()
    {
        var repo = new FakeNotificationQueryRepository();
        repo.Store.Add(new NotificationItemDto(1, 10, null, "U10-1", "M", false, DateTime.UtcNow));
        repo.Store.Add(new NotificationItemDto(2, 10, null, "U10-2", "M", false, DateTime.UtcNow));
        repo.Store.Add(new NotificationItemDto(3, 20, null, "U20-1", "M", false, DateTime.UtcNow));

        var sut = new NotificationQueryService(repo);
        await sut.MarkAllAsReadAsync(10);

        repo.Store.Where(n => n.UserId == 10).Should().OnlyContain(n => n.IsRead);
        repo.Store.Single(n => n.UserId == 20).IsRead.Should().BeFalse();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task InvalidUserId_ThrowsUnauthorizedAccessException_AcrossAllOperations(int invalidUserId)
    {
        var sut = new NotificationQueryService(new FakeNotificationQueryRepository());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => sut.GetForUserAsync(invalidUserId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => sut.GetUnreadCountAsync(invalidUserId));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => sut.MarkAsReadAsync(invalidUserId, 1));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => sut.MarkAllAsReadAsync(invalidUserId));
    }
}
