using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Premisus.Application.Common.Interfaces;
using Premisus.Application.Common.Models;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using Premisus.Application.Features.VisitorManagement.DTOs;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using Premisus.Application.Features.VisitorManagement.Services;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using Premisus.Domain.Exceptions;
using Premisus.Infrastructure.Identity;
using Premisus.Infrastructure.Options;
using Premisus.Infrastructure.Persistence;
using Premisus.Infrastructure.Persistence.Repositories;
using Xunit;

namespace Premisus.UnitTests;

[Trait("Category", "Unit")]
public class VisitorWorkflowTests
{
    private sealed class NoOpNotificationService : INotificationService
    {
        public Task CreateResidentRegistrationNotification(Resident resident) => Task.CompletedTask;
        public Task CreateUnplannedVisitorNotification(VisitorRequest request) => Task.CompletedTask;
        public Task CreateUnplannedVisitorApprovedNotification(VisitorRequest request) => Task.CompletedTask;
        public Task CreateUnplannedVisitorRejectedNotification(VisitorRequest request) => Task.CompletedTask;
        public Task CreatePlannedVisitorCreatedNotification(VisitorRequest request) => Task.CompletedTask;
        public Task CreateVisitorCheckedInNotification(VisitorRequest request) => Task.CompletedTask;
        public Task CreateVisitorCheckedOutNotification(VisitorRequest request) => Task.CompletedTask;
    }

    private sealed class NoOpPhotoStorageService : IPhotoStorageService
    {
        public int Saves { get; private set; }
        public Task<PhotoUploadResult?> SaveAsync(PhotoUploadRequest? request, CancellationToken cancellationToken = default)
        {
            Saves++;
            return Task.FromResult<PhotoUploadResult?>(null);
        }

        public Task<PhotoReadResult?> OpenReadAsync(string storedKeyOrPath, CancellationToken cancellationToken = default) =>
            Task.FromResult<PhotoReadResult?>(null);

        public Task<string?> GetReadUrlAsync(string? storedKeyOrPath, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);

        public Task DeleteAsync(string? storedKeyOrPath, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class NoOpAppLogger<T> : IAppLogger<T>
    {
        public void LogInformation(string message, params object?[] args) { }
        public void LogWarning(Exception? exception, string message, params object?[] args) { }
        public void LogError(Exception? exception, string message, params object?[] args) { }
    }

    [Fact]
    public async Task InvalidPhone_PreventsPhotoStorage()
    {
        await using var db = SeedDb();
        var photos = new NoOpPhotoStorageService();
        var workflow = new VisitorWorkflowService(new VisitorRepository(db), new EfUnitOfWork(db),
            new PasswordHasherService(), photos, new NoOpNotificationService(), new NoOpAppLogger<VisitorWorkflowService>());
        var dto = new CreateUnplannedVisitorRequestDto
        {
            VisitorName = "Visitor", VisitorPhone = new string('1', 21), SocietyWingFlatConfigId = 11
        };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => workflow.CreateUnplannedAsync(
            201, dto, new FileUploadPayload(Stream.Null, "photo.png", "image/png", 1)));
        Assert.Contains("phone", error.Message);
        Assert.Equal(0, photos.Saves);
        Assert.Empty(db.VisitorRequests);
    }

    private static AppDbContext SeedDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"VisitorTests_{Guid.NewGuid():N}")
            .Options;
        var db = new AppDbContext(options);

        db.VisitorStatuses.AddRange(
            new VisitorStatus { Id = 1, Code = VisitorStatusConstants.Pending, Name = "Pending", IsActive = true },
            new VisitorStatus { Id = 2, Code = VisitorStatusConstants.Approved, Name = "Approved", IsActive = true },
            new VisitorStatus { Id = 3, Code = VisitorStatusConstants.Rejected, Name = "Rejected", IsActive = true },
            new VisitorStatus { Id = 4, Code = VisitorStatusConstants.Expired, Name = "Expired", IsActive = true },
            new VisitorStatus { Id = 5, Code = VisitorStatusConstants.CheckedIn, Name = "Checked In", IsActive = true },
            new VisitorStatus { Id = 6, Code = VisitorStatusConstants.CheckedOut, Name = "Checked Out", IsActive = true },
            new VisitorStatus { Id = 7, Code = VisitorStatusConstants.Cancelled, Name = "Cancelled", IsActive = true }
        );

        db.Roles.AddRange(
            new Role { Id = 3, Code = AppRoles.Resident, Name = "Resident", IsActive = true },
            new Role { Id = 4, Code = AppRoles.Security, Name = "Security", IsActive = true }
        );

        db.PmAccounts.Add(new PmAccount { ID = 8, SocName = "Neptune Heights", Code = "PMSOC8", IsActive = true });
        db.WingMasters.Add(new WingMaster { Id = 1, SocietyID = 8, Code = "A", Name = "Wing A", IsActive = true });
        db.FloorMasters.Add(new FloorMaster { Id = 1, SocietyID = 8, WingID = 1, Code = "G", Name = "Ground", FloorNumber = 0, IsActive = true });
        db.FlatCategoryMasters.Add(new FlatCategoryMaster { Id = 1, Type = "2BHK" });
        db.PmSocietyWingFlatConfigs.Add(new PmSocietyWingFlatConfig
        {
            Id = 11, SocietyId = 8, WingId = 1, FloorId = 1, FlatTypeId = 1, FlatID = 1, FlatNumber = "G01", IsActive = true
        });

        db.SysmUsers.AddRange(
            new SysmUser { Id = 101, UserName = "res1", Email = "res1@test.com", RoleId = 3, IsActive = true },
            new SysmUser { Id = 201, UserName = "sec1", Email = "sec1@test.com", RoleId = 4, IsActive = true }
        );

        db.SocietySecurityMappings.Add(new SocietySecurityMapping { ID = 1, SocietyID = 8, UserID = 201, IsActive = true });
        db.Residents.Add(new Resident { Id = 50, UserId = 101, Name = "Alice", Status = "Approved" });
        db.ResidentFlatMappings.Add(new ResidentFlatMapping { Id = 1, ResidentId = 50, SocietyWingFlatConfigId = 11, IsPrimary = true, IsActive = true });

        db.SaveChanges();
        return db;
    }

    private static (VisitorWorkflowService Workflow, VisitorQueryService Query) CreateServices(
        AppDbContext db,
        IOtpAttemptTracker? otpAttemptTracker = null)
    {
        var repo = new VisitorRepository(db);
        var uow = new EfUnitOfWork(db);
        var workflow = new VisitorWorkflowService(
            repo,
            uow,
            new PasswordHasherService(),
            new NoOpPhotoStorageService(),
            new NoOpNotificationService(),
            new NoOpAppLogger<VisitorWorkflowService>(),
            otpAttemptTracker: otpAttemptTracker ?? new InMemoryOtpAttemptTracker());
        var query = new VisitorQueryService(repo);
        return (workflow, query);
    }

    [Fact]
    public async Task PlannedPass_GeneratesHashedOtp_PreservesAlphanumericFlat_AndPreventsReuseAfterCancel()
    {
        await using var db = SeedDb();
        var (workflow, query) = CreateServices(db);

        var created = await workflow.CreatePlannedAsync(101, new CreatePlannedVisitorRequestDto { VisitorName = "Bob" });
        created.Otp.Should().MatchRegex("^[0-9]{6}$");

        var entity = await db.VisitorRequests.FirstAsync(r => r.Id == created.VisitorRequestId);
        entity.OTPHash.Should().NotBeNullOrWhiteSpace();
        entity.OTPHash.Should().NotBe(created.Otp);
        entity.FlatNo.Should().BeNull();

        var verified = await workflow.VerifyOtpAsync(201, new VerifyOtpDto { VisitorRequestId = created.VisitorRequestId, Otp = created.Otp });
        verified.Should().BeTrue();

        Func<Task> replayOtp = () => workflow.VerifyOtpAsync(201, new VerifyOtpDto { VisitorRequestId = created.VisitorRequestId, Otp = created.Otp });
        await replayOtp.Should().ThrowAsync<InvalidOperationException>();

        await workflow.CancelPlannedAsync(101, created.VisitorRequestId);
        Func<Task> checkInCancelled = () => workflow.CheckInAsync(201, new CheckInDto { VisitorRequestId = created.VisitorRequestId });
        await checkInCancelled.Should().ThrowAsync<InvalidOperationException>();

        var history = await query.GetResidentRequestsAsync(101);
        history.Should().ContainSingle(r => r.FlatNo == "G01");
    }

    [Fact]
    public async Task PlannedPass_CannotCheckInAgainAfterCheckOut()
    {
        await using var db = SeedDb();
        var (workflow, query) = CreateServices(db);

        var created = await workflow.CreatePlannedAsync(101, new CreatePlannedVisitorRequestDto { VisitorName = "Charlie" });
        await workflow.VerifyOtpAsync(201, new VerifyOtpDto { VisitorRequestId = created.VisitorRequestId, Otp = created.Otp });
        var visit = await workflow.CheckInAsync(201, new CheckInDto { VisitorRequestId = created.VisitorRequestId });
        visit.CheckInDateTime.Should().NotBeNull();

        var inside = await query.GetCurrentlyInsideAsync(201);
        inside.Should().ContainSingle(i => i.CheckInDateTime != null && i.FlatNo == "G01");

        await workflow.CheckOutAsync(201, new CheckOutDto { VisitorRequestId = created.VisitorRequestId });

        Func<Task> secondCheckIn = () => workflow.CheckInAsync(201, new CheckInDto { VisitorRequestId = created.VisitorRequestId });
        await secondCheckIn.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task ExpiredOtp_CannotBeVerified_AndTransitionsToExpired()
    {
        await using var db = SeedDb();
        var (workflow, _) = CreateServices(db);

        var created = await workflow.CreatePlannedAsync(101, new CreatePlannedVisitorRequestDto { VisitorName = "Dana" });
        var entity = await db.VisitorRequests.FirstAsync(r => r.Id == created.VisitorRequestId);
        entity.OTPExpiresAt = DateTime.UtcNow.AddMinutes(-5);
        await db.SaveChangesAsync();

        Func<Task> act = () => workflow.VerifyOtpAsync(201, new VerifyOtpDto { VisitorRequestId = created.VisitorRequestId, Otp = created.Otp });
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*expired*");

        var updated = await db.VisitorRequests.Include(r => r.Status).FirstAsync(r => r.Id == created.VisitorRequestId);
        updated.Status!.Code.Should().Be(VisitorStatusConstants.Expired);
    }

    [Fact]
    public async Task VerifyOtp_LocksOutAfterMaxFailedAttempts_AndBlocksValidOtpDuringLockout()
    {
        await using var db = SeedDb();
        var tracker = new InMemoryOtpAttemptTracker(Microsoft.Extensions.Options.Options.Create(new VisitorOtpOptions { MaxFailedAttempts = 3, LockoutMinutes = 15 }));
        var (workflow, _) = CreateServices(db, tracker);

        var created = await workflow.CreatePlannedAsync(101, new CreatePlannedVisitorRequestDto { VisitorName = "Eve" });
        var wrongOtp = created.Otp == "000000" ? "111111" : "000000";

        await FluentActions.Invoking(() => workflow.VerifyOtpAsync(201, new VerifyOtpDto { VisitorRequestId = created.VisitorRequestId, Otp = wrongOtp }))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Invalid OTP entered.");
        await FluentActions.Invoking(() => workflow.VerifyOtpAsync(201, new VerifyOtpDto { VisitorRequestId = created.VisitorRequestId, Otp = wrongOtp }))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Invalid OTP entered.");

        // 3rd failure triggers lockout
        await FluentActions.Invoking(() => workflow.VerifyOtpAsync(201, new VerifyOtpDto { VisitorRequestId = created.VisitorRequestId, Otp = wrongOtp }))
            .Should().ThrowAsync<TooManyAttemptsDomainException>();

        // Even the genuine OTP is rejected while locked out
        await FluentActions.Invoking(() => workflow.VerifyOtpAsync(201, new VerifyOtpDto { VisitorRequestId = created.VisitorRequestId, Otp = created.Otp }))
            .Should().ThrowAsync<TooManyAttemptsDomainException>();

        // Expired OTP still transitions to Expired even when previously locked out
        var entity = await db.VisitorRequests.FirstAsync(r => r.Id == created.VisitorRequestId);
        entity.OTPExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();

        await FluentActions.Invoking(() => workflow.VerifyOtpAsync(201, new VerifyOtpDto { VisitorRequestId = created.VisitorRequestId, Otp = created.Otp }))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*expired*");
    }

    [Fact]
    public async Task VerifyOtp_ResetsFailedAttemptsOnValidVerification()
    {
        await using var db = SeedDb();
        var tracker = new InMemoryOtpAttemptTracker(Microsoft.Extensions.Options.Options.Create(new VisitorOtpOptions { MaxFailedAttempts = 3, LockoutMinutes = 15 }));
        var (workflow, _) = CreateServices(db, tracker);

        var created = await workflow.CreatePlannedAsync(101, new CreatePlannedVisitorRequestDto { VisitorName = "Frank" });
        var wrongOtp = created.Otp == "000000" ? "111111" : "000000";

        await FluentActions.Invoking(() => workflow.VerifyOtpAsync(201, new VerifyOtpDto { VisitorRequestId = created.VisitorRequestId, Otp = wrongOtp }))
            .Should().ThrowAsync<InvalidOperationException>();

        (await workflow.VerifyOtpAsync(201, new VerifyOtpDto { VisitorRequestId = created.VisitorRequestId, Otp = created.Otp }))
            .Should().BeTrue();
        tracker.IsLockedOut(created.VisitorRequestId, DateTime.UtcNow).Should().BeFalse();
    }
}
