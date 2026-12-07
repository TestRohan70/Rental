using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Premisus.Domain.Entities;
using Premisus.Infrastructure.Persistence;
using Premisus.Infrastructure.Persistence.Repositories;
using Xunit;

namespace Premisus.UnitTests;

[Trait("Category", "Unit")]
public class NotificationQueryRepositoryTests
{
    private static AppDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"NotificationRepoTests_{Guid.NewGuid():N}")
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public async Task Repository_EnforcesOrderingLimit_AndUserScopedReadMutations()
    {
        await using var db = CreateDb();
        db.Notifications.AddRange(
            new Notification { Id = 1, UserId = 101, Title = "Older", Message = "M1", IsRead = false, CreatedDate = new DateTime(2026, 12, 1, 10, 0, 0) },
            new Notification { Id = 2, UserId = 101, Title = "Newer", Message = "M2", IsRead = false, CreatedDate = new DateTime(2026, 12, 2, 10, 0, 0) },
            new Notification { Id = 3, UserId = 202, Title = "OtherUser", Message = "M3", IsRead = false, CreatedDate = new DateTime(2026, 12, 3, 10, 0, 0) }
        );
        await db.SaveChangesAsync();

        var repo = new NotificationQueryRepository(db);

        var latest = await repo.GetLatestForUserAsync(101, 100);
        latest.Should().HaveCount(2);
        latest[0].Id.Should().Be(2);
        (await repo.GetUnreadCountAsync(101)).Should().Be(2);

        // Cross-user mark-as-read must return false and leave user 202 unread
        (await repo.MarkAsReadAsync(101, 3)).Should().BeFalse();
        (await db.Notifications.AsNoTracking().SingleAsync(n => n.Id == 3)).IsRead.Should().BeFalse();

        (await repo.MarkAsReadAsync(101, 1)).Should().BeTrue();
        (await repo.GetUnreadCountAsync(101)).Should().Be(1);

        var markedAll = await repo.MarkAllAsReadAsync(101);
        markedAll.Should().Be(1);
        (await repo.GetUnreadCountAsync(101)).Should().Be(0);
        (await repo.GetUnreadCountAsync(202)).Should().Be(1);
    }
}
