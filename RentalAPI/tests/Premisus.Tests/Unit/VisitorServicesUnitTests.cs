using FluentAssertions;
using Premisus.Application.Common.Interfaces;
using Premisus.Application.Common.Models;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using Premisus.Application.Features.VisitorManagement.DTOs;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using Premisus.Application.Features.VisitorManagement.Services;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using Xunit;

namespace Premisus.UnitTests;

[Trait("Category", "Unit")]
public class VisitorServicesUnitTests
{
    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public int SaveChangesCount { get; private set; }
        public int TransactionCount { get; private set; }
        public bool ThrowOnSaveChanges { get; set; }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (ThrowOnSaveChanges)
            {
                throw new InvalidOperationException("Simulated database write failure");
            }

            SaveChangesCount++;
            return Task.FromResult(1);
        }

        public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
        {
            TransactionCount++;
            await operation(cancellationToken);
        }

        public async Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default)
        {
            TransactionCount++;
            return await operation(cancellationToken);
        }
    }

    private sealed class FakePasswordHasher : IPasswordHasherService
    {
        public string HashPassword(string password) => $"HASH({password})";
        public string HashIdentityPassword(string password) => $"IDHASH({password})";
        public bool VerifyPassword(string hashedPassword, string providedPassword) => hashedPassword == $"HASH({providedPassword})";
        public bool VerifyStrictHash(string hashedPassword, string providedPassword) => hashedPassword == $"HASH({providedPassword})";
        public bool RequiresBcryptUpgrade(string? storedPassword) => false;
    }

    private sealed class FakePhotoStorageService : IPhotoStorageService
    {
        public FileUploadPayload? LastSavedPayload { get; private set; }
        public int LastSocietyId { get; private set; }
        public string? ReturnedPath { get; set; } = "/uploads/visitors/photo123.png";
        public string? DeletedPath { get; private set; }

        public Task<PhotoUploadResult?> SaveAsync(PhotoUploadRequest? request, CancellationToken cancellationToken = default)
        {
            if (request is null)
            {
                return Task.FromResult<PhotoUploadResult?>(null);
            }

            LastSavedPayload = request.File;
            LastSocietyId = request.SocietyId;
            return Task.FromResult<PhotoUploadResult?>(
                ReturnedPath is null ? null : new PhotoUploadResult(ReturnedPath, request.File.ContentType, request.File.Length));
        }

        public Task<PhotoReadResult?> OpenReadAsync(string storedKeyOrPath, CancellationToken cancellationToken = default) =>
            Task.FromResult<PhotoReadResult?>(null);

        public Task<string?> GetReadUrlAsync(string? storedKeyOrPath, CancellationToken cancellationToken = default) =>
            Task.FromResult(string.IsNullOrWhiteSpace(storedKeyOrPath)
                ? null
                : $"/api/Visitor/photos/photo123.png?exp=9999&sig=abc");

        public Task DeleteAsync(string? storedPath, CancellationToken cancellationToken = default)
        {
            DeletedPath = storedPath;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAppLogger<T> : IAppLogger<T>
    {
        public readonly List<string> LoggedErrors = new();
        public readonly List<string> LoggedWarnings = new();

        public void LogInformation(string message, params object?[] args) { }
        public void LogWarning(Exception? exception, string message, params object?[] args) => LoggedWarnings.Add(message);
        public void LogError(Exception? exception, string message, params object?[] args) => LoggedErrors.Add(message);
    }

    private sealed class FakePhotoUrlSigner : IPhotoUrlSigner
    {
        public string? SignPhotoPath(string? storedPath) =>
            string.IsNullOrWhiteSpace(storedPath) ? null : $"/api/Visitor/photos/photo123.png?exp=9999&sig=abc";

        public bool ValidateSignedRequest(string fileName, long expiresUnix, string signature) => true;
    }

    private sealed class FakeNotificationService : INotificationService
    {
        public bool ThrowOnNotify { get; set; }
        public int UnplannedCreatedCount { get; private set; }
        public int CheckedInCount { get; private set; }
        public int CheckedOutCount { get; private set; }

        private void CheckThrow()
        {
            if (ThrowOnNotify) throw new InvalidOperationException("Simulated SignalR transient error");
        }

        public Task CreateResidentRegistrationNotification(Resident resident) => Task.CompletedTask;

        public Task CreateUnplannedVisitorNotification(VisitorRequest request)
        {
            UnplannedCreatedCount++;
            CheckThrow();
            return Task.CompletedTask;
        }

        public Task CreateUnplannedVisitorApprovedNotification(VisitorRequest request)
        {
            CheckThrow();
            return Task.CompletedTask;
        }

        public Task CreateUnplannedVisitorRejectedNotification(VisitorRequest request)
        {
            CheckThrow();
            return Task.CompletedTask;
        }

        public Task CreatePlannedVisitorCreatedNotification(VisitorRequest request)
        {
            CheckThrow();
            return Task.CompletedTask;
        }

        public Task CreateVisitorCheckedInNotification(VisitorRequest request)
        {
            CheckedInCount++;
            CheckThrow();
            return Task.CompletedTask;
        }

        public Task CreateVisitorCheckedOutNotification(VisitorRequest request)
        {
            CheckedOutCount++;
            CheckThrow();
            return Task.CompletedTask;
        }
    }

    private sealed class FakeVisitorRepository : IVisitorRepository
    {
        public Task<bool> HasPhotoAsync(string storedPath, int? residentId, int? societyId, CancellationToken cancellationToken) => Task.FromResult(false);

        public readonly Dictionary<string, VisitorStatus> Statuses = new(StringComparer.OrdinalIgnoreCase)
        {
            [VisitorStatusConstants.Pending] = new() { Id = 1, Code = VisitorStatusConstants.Pending, Name = "Pending" },
            [VisitorStatusConstants.Approved] = new() { Id = 2, Code = VisitorStatusConstants.Approved, Name = "Approved" },
            [VisitorStatusConstants.Rejected] = new() { Id = 3, Code = VisitorStatusConstants.Rejected, Name = "Rejected" },
            [VisitorStatusConstants.Expired] = new() { Id = 4, Code = VisitorStatusConstants.Expired, Name = "Expired" },
            [VisitorStatusConstants.CheckedIn] = new() { Id = 5, Code = VisitorStatusConstants.CheckedIn, Name = "Checked In" },
            [VisitorStatusConstants.CheckedOut] = new() { Id = 6, Code = VisitorStatusConstants.CheckedOut, Name = "Checked Out" },
            [VisitorStatusConstants.Cancelled] = new() { Id = 7, Code = VisitorStatusConstants.Cancelled, Name = "Cancelled" }
        };

        public readonly List<SysmUser> Users = new();
        public readonly List<Resident> Residents = new();
        public readonly List<ResidentFlatMapping> ResidentMappings = new();
        public readonly Dictionary<int, int> SecuritySocietyByUserId = new();
        public readonly Dictionary<int, PmSocietyWingFlatConfig> FlatConfigs = new();
        public readonly List<VisitorRequest> Requests = new();
        public readonly List<VisitorVisit> Visits = new();

        public int LastHistoryPage { get; private set; }
        public int LastHistoryPageSize { get; private set; }
        public string? LastHistoryStatus { get; private set; }
        public int? LastHistorySocietyId { get; private set; }

        private int _nextRequestId = 10;
        private int _nextVisitId = 20;

        public Task<VisitorStatus?> GetStatusByCodeAsync(string normalizedCode, CancellationToken cancellationToken = default) =>
            Task.FromResult(Statuses.TryGetValue(normalizedCode, out var s) ? s : null);

        public Task<Resident?> GetResidentBySysmUserIdAsync(int sysmUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Residents.FirstOrDefault(r => r.UserId == sysmUserId));

        public Task<SysmUser?> GetActiveUserWithRoleAsync(int sysmUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Users.FirstOrDefault(u => u.Id == sysmUserId && u.IsActive));

        public Task<int?> GetActiveSecuritySocietyIdAsync(int sysmUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(SecuritySocietyByUserId.TryGetValue(sysmUserId, out var socId) ? socId : (int?)null);

        public Task<int?> GetActiveSocietyAdminSocietyIdAsync(SysmUser user, CancellationToken cancellationToken = default) =>
            Task.FromResult<int?>(1);

        public Task<List<ResidentFlatMapping>> GetActiveResidentFlatMappingsWithConfigAsync(int residentId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ResidentMappings.Where(m => m.ResidentId == residentId && m.IsActive).ToList());

        public Task<PmSocietyWingFlatConfig?> GetActiveFlatConfigInSocietyAsync(int configId, int societyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(FlatConfigs.TryGetValue(configId, out var c) && c.SocietyId == societyId ? c : null);

        public Task<PmSocietyWingFlatConfig?> GetActiveFlatConfigByHierarchyAsync(int societyId, int wingId, int floorId, int flatId, CancellationToken cancellationToken = default) =>
            Task.FromResult(FlatConfigs.Values.FirstOrDefault(c => c.SocietyId == societyId && c.WingId == wingId && c.FloorId == floorId && c.Id == flatId));

        public Task<List<ResidentFlatMapping>> GetActiveApprovedResidentMappingsForConfigAsync(int configId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ResidentMappings.Where(m => m.SocietyWingFlatConfigId == configId && m.IsActive).ToList());

        public Task<List<ResidentFlatMapping>> GetActiveApprovedResidentMappingsByUnitAsync(int societyId, string normalizedWing, string flatCode, CancellationToken cancellationToken = default) =>
            GetActiveApprovedResidentMappingsByUnitAsync(societyId, normalizedWing, flatCode, floorId: null, cancellationToken);

        public Task<List<int>> GetActiveFlatConfigIdsByUnitAsync(int societyId, string normalizedWing, string flatCode, int? floorId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(FlatConfigs.Values
                .Where(c => c.SocietyId == societyId && c.IsActive && (!floorId.HasValue || c.FloorId == floorId.Value) &&
                            string.Equals(c.FlatNumber?.Trim(), flatCode.Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(c => c.Id)
                .Distinct()
                .ToList());

        public Task<List<ResidentFlatMapping>> GetActiveApprovedResidentMappingsByUnitAsync(int societyId, string normalizedWing, string flatCode, int? floorId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ResidentMappings.Where(m =>
                m.IsActive &&
                m.SocietyWingFlatConfig?.SocietyId == societyId &&
                (!floorId.HasValue || m.SocietyWingFlatConfig.FloorId == floorId.Value) &&
                string.Equals(m.SocietyWingFlatConfig.FlatNumber?.Trim(), flatCode.Trim(), StringComparison.OrdinalIgnoreCase)).ToList());

        public Task AddVisitorRequestAsync(VisitorRequest request, CancellationToken cancellationToken = default)
        {
            if (request.Id == 0) request.Id = _nextRequestId++;
            request.Status = Statuses.Values.FirstOrDefault(s => s.Id == request.StatusId);
            Requests.Add(request);
            return Task.CompletedTask;
        }

        public Task<VisitorRequest?> GetResidentOwnedRequestForUpdateAsync(int requestId, int residentId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Requests.FirstOrDefault(r => r.Id == requestId && r.ResidentId == residentId));

        public Task<VisitorRequest?> GetSocietyRequestForUpdateAsync(int requestId, int societyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Requests.FirstOrDefault(r => r.Id == requestId && r.SocietyId == societyId));

        public Task<VisitorRequest?> GetSocietyRequestWithConfigForUpdateAsync(int requestId, int societyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Requests.FirstOrDefault(r => r.Id == requestId && r.SocietyId == societyId));

        public Task<VisitorRequest?> GetRequestWithDetailsByIdAsync(int requestId, CancellationToken cancellationToken = default)
        {
            var r = Requests.FirstOrDefault(x => x.Id == requestId);
            if (r != null) r.Status = Statuses.Values.FirstOrDefault(s => s.Id == r.StatusId);
            return Task.FromResult(r);
        }

        public Task<bool> HasActiveVisitAsync(int visitorRequestId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Visits.Any(v => v.VisitorRequestId == visitorRequestId && v.CheckInDateTime != null && v.CheckOutDateTime == null));

        public Task<VisitorVisit?> GetActiveVisitForUpdateAsync(int visitorRequestId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Visits.FirstOrDefault(v => v.VisitorRequestId == visitorRequestId && v.CheckInDateTime != null && v.CheckOutDateTime == null));

        public Task AddVisitorVisitAsync(VisitorVisit visit, CancellationToken cancellationToken = default)
        {
            if (visit.Id == 0) visit.Id = _nextVisitId++;
            Visits.Add(visit);
            return Task.CompletedTask;
        }

        public Task<List<VisitorRequest>> GetResidentRequestsWithDetailsAsync(int residentId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Requests.Where(r => r.ResidentId == residentId).ToList());

        public Task<List<VisitorRequest>> GetGateRequestsWithDetailsAsync(int societyId, int pendingStatusId, int approvedStatusId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Requests.Where(r => r.SocietyId == societyId && (r.StatusId == pendingStatusId || r.StatusId == approvedStatusId)).ToList());

        public Task<List<VisitorVisit>> GetActiveVisitsWithRequestDetailsAsync(int? societyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Visits.Where(v => v.CheckInDateTime != null && v.CheckOutDateTime == null).ToList());

        public Task<List<VisitorRequest>> GetSocietyHistoryWithDetailsAsync(int? societyId, string? normalizedStatus, string? normalizedVisitType, int page, int pageSize, CancellationToken cancellationToken = default)
        {
            LastHistorySocietyId = societyId;
            LastHistoryStatus = normalizedStatus;
            LastHistoryPage = page;
            LastHistoryPageSize = pageSize;
            return Task.FromResult(Requests);
        }

        public Task<List<WingDto>> GetSocietyWingsAsync(int societyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new List<WingDto> { new() { Id = 1, Code = "A", Name = "Wing A" } });

        public Task<bool> ActiveWingBelongsToSocietyAsync(int societyId, int wingId, CancellationToken cancellationToken = default) =>
            Task.FromResult(societyId == 1 && wingId == 1);

        public Task<List<FloorDto>> GetSocietyFloorsAsync(int societyId, int wingId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new List<FloorDto> { new() { Id = 1, Code = "1", Name = "Floor 1", FloorNumber = 1 } });

        public Task<List<FlatDto>> GetSocietyFlatsAsync(int societyId, int wingId, int floorId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new List<FlatDto> { new() { Id = 1, Code = "A-101" } });
    }

    private static FakeVisitorRepository SeedFakeRepo()
    {
        var repo = new FakeVisitorRepository();
        var wing = new WingMaster { Id = 1, SocietyID = 1, Code = "A", Name = "Wing A", IsActive = true };
        var cfg = new PmSocietyWingFlatConfig
        {
            Id = 1, SocietyId = 1, WingId = 1, FloorId = 1, FlatTypeId = 1, FlatID = 1, FlatNumber = "A-101", Wing = wing, IsActive = true
        };
        repo.FlatConfigs[1] = cfg;

        repo.Users.AddRange(new[]
        {
            new SysmUser { Id = 1, UserName = "sa", Role = AppRoles.SuperAdmin, IsActive = true },
            new SysmUser { Id = 4, UserName = "sec1", Email = "sec1@test.local", Role = AppRoles.Security, IsActive = true },
            new SysmUser { Id = 6, UserName = "res1", Email = "res1@test.local", Role = AppRoles.Resident, IsActive = true }
        });
        repo.SecuritySocietyByUserId[4] = 1;

        var resident = new Resident { Id = 50, UserId = 6, Name = "Alice", Status = "Approved" };
        repo.Residents.Add(resident);
        repo.ResidentMappings.Add(new ResidentFlatMapping
        {
            Id = 1, ResidentId = 50, Resident = resident, SocietyWingFlatConfigId = 1, SocietyWingFlatConfig = cfg, OwnershipType = "Owner", IsPrimary = true, IsActive = true
        });
        return repo;
    }

    [Fact]
    public async Task CreateUnplannedAsync_CheckIn_CheckOut_UseTransactionsAndSurviveNotificationFailures()
    {
        var repo = SeedFakeRepo();
        var uow = new FakeUnitOfWork();
        var storage = new FakePhotoStorageService();
        var notifications = new FakeNotificationService { ThrowOnNotify = true };
        var logger = new FakeAppLogger<VisitorWorkflowService>();
        var sut = new VisitorWorkflowService(
            repo, uow, new FakePasswordHasher(), storage, notifications, logger, new FakePhotoUrlSigner());

        using var ms = new MemoryStream(new byte[] { 1, 2, 3, 4 });
        var payload = new FileUploadPayload(ms, "visitor.png", "image/png", 4);

        var created = await sut.CreateUnplannedAsync(4, new CreateUnplannedVisitorRequestDto
        {
            VisitorName = "  Delivery Courier  ",
            VisitorPhone = "9876543210",
            Purpose = "Package",
            SocietyWingFlatConfigId = 1
        }, payload);

        storage.LastSavedPayload.Should().BeSameAs(payload);
        created.VisitorName.Should().Be("Delivery Courier");
        created.VisitorPhotoUrl.Should().Contain("/api/Visitor/photos/photo123.png?exp=");
        notifications.UnplannedCreatedCount.Should().Be(1);

        var approved = await sut.ApproveUnplannedAsync(6, created.Id);
        approved.Should().NotBeNull();
        approved!.StatusCode.Should().Be(VisitorStatusConstants.Approved);

        var checkIn = await sut.CheckInAsync(4, new CheckInDto { VisitorRequestId = created.Id, Gate = "North" });
        checkIn.StatusCode.Should().Be(VisitorStatusConstants.CheckedIn);
        uow.TransactionCount.Should().Be(1);
        notifications.CheckedInCount.Should().Be(1);

        var checkOut = await sut.CheckOutAsync(4, new CheckOutDto { VisitorRequestId = created.Id });
        checkOut.StatusCode.Should().Be(VisitorStatusConstants.CheckedOut);
        uow.TransactionCount.Should().Be(2);
        notifications.CheckedOutCount.Should().Be(1);
        logger.LoggedErrors.Should().HaveCount(4);
    }

    [Fact]
    public async Task CreateUnplannedAsync_DeletesUploadedPhoto_WhenDatabasePersistenceFails()
    {
        var repo = SeedFakeRepo();
        var uow = new FakeUnitOfWork { ThrowOnSaveChanges = true };
        var storage = new FakePhotoStorageService();
        var notifications = new FakeNotificationService();
        var logger = new FakeAppLogger<VisitorWorkflowService>();
        var sut = new VisitorWorkflowService(
            repo, uow, new FakePasswordHasher(), storage, notifications, logger, new FakePhotoUrlSigner());

        using var ms = new MemoryStream(new byte[] { 1, 2, 3, 4 });
        var payload = new FileUploadPayload(ms, "visitor.png", "image/png", 4);

        await FluentActions.Invoking(() => sut.CreateUnplannedAsync(4, new CreateUnplannedVisitorRequestDto
        {
            VisitorName = "Orphan Guard",
            SocietyWingFlatConfigId = 1
        }, payload)).Should().ThrowAsync<InvalidOperationException>().WithMessage("Simulated database write failure");

        storage.DeletedPath.Should().Be("/uploads/visitors/photo123.png");
    }

    [Fact]
    public async Task VisitorQueryService_EnforcesPaginationBoundsDeduplicationAndPrimaryResidentLookup()
    {
        var repo = SeedFakeRepo();
        var req = new VisitorRequest
        {
            Id = 10,
            VisitorName = "Guest",
            SocietyId = 1,
            ResidentId = 50,
            Resident = repo.Residents[0],
            SocietyWingFlatConfig = repo.FlatConfigs[1],
            StatusId = 5,
            Status = repo.Statuses[VisitorStatusConstants.CheckedIn],
            CreatedDate = DateTime.UtcNow
        };
        repo.Requests.Add(req);
        repo.Visits.AddRange(new[]
        {
            new VisitorVisit { Id = 1, VisitorRequestId = 10, VisitorRequest = req, CheckInDateTime = DateTime.UtcNow.AddMinutes(-10), CreatedDate = DateTime.UtcNow.AddMinutes(-10) },
            new VisitorVisit { Id = 2, VisitorRequestId = 10, VisitorRequest = req, CheckInDateTime = DateTime.UtcNow.AddMinutes(-2), CreatedDate = DateTime.UtcNow.AddMinutes(-2) }
        });

        var sut = new VisitorQueryService(repo, new FakePhotoUrlSigner());

        var inside = await sut.GetCurrentlyInsideAsync(1);
        inside.Should().ContainSingle(r => r.Id == 10);

        await sut.GetSocietyHistoryAsync(4, statusCode: " checked_in ", page: -3, pageSize: 2000);
        repo.LastHistorySocietyId.Should().Be(1);
        repo.LastHistoryStatus.Should().Be("CHECKED_IN");
        repo.LastHistoryPage.Should().Be(1);
        repo.LastHistoryPageSize.Should().Be(500);

        var (lookup, error) = await sut.LookupResidentByFlatConfigAsync(4, 1, 1, 1);
        error.Should().BeNull();
        lookup.Should().NotBeNull();
        lookup!.Name.Should().Be("Alice");
        lookup.OwnershipType.Should().Be("Owner");
    }

    [Fact]
    public async Task VisitorQueryService_LookupResidentAsync_SupportsNumericAndAlphanumericTrimmedAndFloorDisambiguation()
    {
        var repo = SeedFakeRepo();
        var wing = repo.FlatConfigs[1].Wing!;

        // Numeric flat "101" on Floor 1
        var cfgNum = new PmSocietyWingFlatConfig
        {
            Id = 2, SocietyId = 1, WingId = 1, FloorId = 1, FlatTypeId = 1, FlatID = 2, FlatNumber = "101", Wing = wing, IsActive = true
        };
        var resNum = new Resident { Id = 51, UserId = 60, Name = "Numeric Occupant", Status = "Approved" };
        repo.FlatConfigs[2] = cfgNum;
        repo.Residents.Add(resNum);
        repo.ResidentMappings.Add(new ResidentFlatMapping
        {
            Id = 2, ResidentId = 51, Resident = resNum, SocietyWingFlatConfigId = 2, SocietyWingFlatConfig = cfgNum, OwnershipType = "Owner", IsPrimary = true, IsActive = true
        });

        // Alphanumeric flat "A-201" across Floor 1 and Floor 2
        var cfgAlphaF1 = new PmSocietyWingFlatConfig
        {
            Id = 3, SocietyId = 1, WingId = 1, FloorId = 1, FlatTypeId = 1, FlatID = 3, FlatNumber = "A-201", Wing = wing, IsActive = true
        };
        var cfgAlphaF2 = new PmSocietyWingFlatConfig
        {
            Id = 4, SocietyId = 1, WingId = 1, FloorId = 2, FlatTypeId = 1, FlatID = 4, FlatNumber = "A-201", Wing = wing, IsActive = true
        };
        var resAlphaF1 = new Resident { Id = 52, UserId = 61, Name = "Alpha Floor 1", Status = "Approved" };
        var resAlphaF2 = new Resident { Id = 53, UserId = 62, Name = "Alpha Floor 2", Status = "Approved" };
        repo.FlatConfigs[3] = cfgAlphaF1;
        repo.FlatConfigs[4] = cfgAlphaF2;
        repo.Residents.AddRange(new[] { resAlphaF1, resAlphaF2 });
        repo.ResidentMappings.AddRange(new[]
        {
            new ResidentFlatMapping { Id = 3, ResidentId = 52, Resident = resAlphaF1, SocietyWingFlatConfigId = 3, SocietyWingFlatConfig = cfgAlphaF1, OwnershipType = "Owner", IsPrimary = true, IsActive = true },
            new ResidentFlatMapping { Id = 4, ResidentId = 53, Resident = resAlphaF2, SocietyWingFlatConfigId = 4, SocietyWingFlatConfig = cfgAlphaF2, OwnershipType = "Owner", IsPrimary = true, IsActive = true }
        });

        var sut = new VisitorQueryService(repo, new FakePhotoUrlSigner());

        // 1. Validation failures (missing, whitespace-only, zero, negative numeric)
        foreach (var invalidFlat in new string?[] { null, "", "   ", "0", "-1", " -42 " })
        {
            var (data, err) = await sut.LookupResidentAsync(4, "A", invalidFlat);
            data.Should().BeNull();
            err.Should().Be("Wing and a valid flat number are required.");
        }

        // 2. Positive numeric flat "101" preserved
        var (numData, numErr) = await sut.LookupResidentAsync(4, "A", "101");
        numErr.Should().BeNull();
        numData!.Name.Should().Be("Numeric Occupant");
        numData.FlatNo.Should().Be("101");

        // 3. Alphanumeric unique flat "A-101" (case-insensitive & trimmed)
        var (trimmedData, trimmedErr) = await sut.LookupResidentAsync(4, " a ", " a-101 ");
        trimmedErr.Should().BeNull();
        trimmedData!.Name.Should().Be("Alice");
        trimmedData.FlatNo.Should().Be("A-101");

        // 4. Multiple floors matching "A-201" without floorId returns ambiguity error
        var (ambData, ambErr) = await sut.LookupResidentAsync(4, "A", "a-201");
        ambData.Should().BeNull();
        ambErr.Should().Contain("Multiple").And.Contain("Specify floorId");

        // 5. Correct floorId disambiguates "a-201" cleanly
        var (f2Data, f2Err) = await sut.LookupResidentAsync(4, "A", " a-201 ", floorId: 2);
        f2Err.Should().BeNull();
        f2Data!.Name.Should().Be("Alpha Floor 2");
        f2Data.SocietyWingFlatConfigId.Should().Be(4);
    }
}
