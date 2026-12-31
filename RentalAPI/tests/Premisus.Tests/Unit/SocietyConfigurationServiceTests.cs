using FluentAssertions;
using Premisus.Application.Common.Interfaces;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.SocietyConfiguration.DTOs;
using Premisus.Application.Features.SocietyConfiguration.Interfaces;
using Premisus.Application.Features.SocietyConfiguration.Services;
using Premisus.Domain.Entities;
using Xunit;

namespace Premisus.UnitTests;

[Trait("Category", "Unit")]
public class SocietyConfigurationServiceTests
{
    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public int SaveChangesCount { get; private set; }
        public int TransactionCount { get; private set; }
        public Action? OnSaveChanges { get; set; }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveChangesCount++;
            OnSaveChanges?.Invoke();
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

    private sealed class FakeSocietyConfigurationRepository : ISocietyConfigurationRepository
    {
        public readonly List<PmAccount> Societies = new();
        public readonly List<WingMaster> Wings = new();
        public readonly List<FloorMaster> Floors = new();
        public readonly List<FlatCategoryMaster> FlatTypes = new();
        public readonly List<PmFlatConfig> FlatConfigs = new();
        public readonly List<PmSocietyWingFlatConfig> Mappings = new();
        public readonly HashSet<int> SocietiesWithActiveResidents = new();

        private int _nextFlatId = 100;
        private int _nextWingId = 200;
        private int _nextFloorId = 300;
        private int _nextMappingId = 400;

        public Task<List<SocietyFlatConfigResponseDto>> GetSocietyFlatsAsync(int societyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new List<SocietyFlatConfigResponseDto>());

        public Task<List<FlatCategoryDto>> GetFlatCategoriesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new List<FlatCategoryDto>());

        public Task<List<WingResponseDto>> GetActiveWingsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new List<WingResponseDto>());

        public Task<List<FloorResponseDto>> GetActiveFloorsAsync(int societyId, int? wingId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new List<FloorResponseDto>());

        public Task<List<ResidentFlatConfigResponseDto>> GetActiveFlatConfigurationsAsync(int societyId, int wingId, int floorId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new List<ResidentFlatConfigResponseDto>());

        public Task<List<FlatResponseDto>> GetActiveFlatsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new List<FlatResponseDto>());

        public Task<List<WingListDto>> GetAllWingsAsync(int societyId, string? search, bool? isActive, CancellationToken cancellationToken = default) =>
            Task.FromResult(new List<WingListDto>());

        public Task<WingListDto?> GetWingByIdAsync(int id, CancellationToken cancellationToken = default) =>
            Task.FromResult<WingListDto?>(null);

        public Task<bool> SocietyExistsAsync(int societyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Societies.Any(s => s.ID == societyId));

        public Task<PmAccount?> GetSocietyEntityByIdAsync(int societyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Societies.FirstOrDefault(s => s.ID == societyId));

        public void RemoveSociety(PmAccount society) => Societies.Remove(society);

        public Task<bool> HasActiveSocietyConfigsAsync(int societyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Mappings.Any(m => m.SocietyId == societyId && m.IsActive));

        public Task<bool> HasActiveResidentMappingsForSocietyAsync(int societyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(SocietiesWithActiveResidents.Contains(societyId));

        public Task<bool> ActiveWingExistsAsync(int wingId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Wings.Any(w => w.Id == wingId && w.IsActive));

        public Task<bool> ActiveWingBelongsToSocietyAsync(int wingId, int societyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Wings.Any(w => w.Id == wingId && w.SocietyID == societyId && w.IsActive));

        public Task<bool> ActiveWingCodeExistsAsync(int societyId, string code, int? excludeWingId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(Wings.Any(w => w.SocietyID == societyId && (!excludeWingId.HasValue || w.Id != excludeWingId.Value) && w.Code.Equals(code.Trim(), StringComparison.OrdinalIgnoreCase) && w.IsActive));

        public Task<bool> ActiveWingNameExistsAsync(int societyId, string name, int? excludeWingId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(Wings.Any(w => w.SocietyID == societyId && (!excludeWingId.HasValue || w.Id != excludeWingId.Value) && w.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase) && w.IsActive));

        public Task<WingMaster?> GetInactiveWingByCodeAsync(int societyId, string code, CancellationToken cancellationToken = default) =>
            Task.FromResult(Wings.FirstOrDefault(w => w.SocietyID == societyId && !w.IsActive && w.Code.Equals(code.Trim(), StringComparison.OrdinalIgnoreCase)));

        public Task<WingMaster?> GetWingEntityByIdAsync(int id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Wings.FirstOrDefault(w => w.Id == id));

        public Task AddWingAsync(WingMaster wing, CancellationToken cancellationToken = default)
        {
            if (wing.Id == 0) wing.Id = _nextWingId++;
            Wings.Add(wing);
            return Task.CompletedTask;
        }

        public Task<bool> WingHasActiveConfigsAsync(int wingId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Mappings.Any(m => m.WingId == wingId && m.IsActive));

        public Task<bool> ActiveFloorExistsAsync(int floorId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Floors.Any(f => f.Id == floorId && f.IsActive));

        public Task<bool> ActiveFloorBelongsToWingAndSocietyAsync(int floorId, int wingId, int societyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Floors.Any(f => f.Id == floorId && f.WingID == wingId && f.SocietyID == societyId && f.IsActive));

        public Task AddFloorAsync(FloorMaster floor, CancellationToken cancellationToken = default)
        {
            if (floor.Id == 0) floor.Id = _nextFloorId++;
            Floors.Add(floor);
            return Task.CompletedTask;
        }

        public Task<string?> GetFlatTypeNameAsync(int flatTypeId, CancellationToken cancellationToken = default) =>
            Task.FromResult(FlatTypes.FirstOrDefault(ft => ft.Id == flatTypeId)?.Type);

        public Task<PmFlatConfig?> GetActiveFlatConfigByIdAsync(int flatId, CancellationToken cancellationToken = default) =>
            Task.FromResult(FlatConfigs.FirstOrDefault(f => f.Id == flatId && f.IsActive));

        public Task<bool> ActiveFlatNumberExistsAsync(
            int societyId,
            int wingId,
            int floorId,
            string flatNumber,
            int? excludeConfigId = null,
            CancellationToken cancellationToken = default)
        {
            var normalized = flatNumber.Trim().ToLowerInvariant();
            return Task.FromResult(Mappings.Any(m =>
                (!excludeConfigId.HasValue || m.Id != excludeConfigId.Value) &&
                m.SocietyId == societyId &&
                m.WingId == wingId &&
                m.FloorId == floorId &&
                m.IsActive &&
                ((m.FlatNumber != null && m.FlatNumber.Trim().ToLowerInvariant() == normalized) ||
                 (m.FlatNumber == null &&
                  FlatConfigs.Any(f => f.Id == m.FlatID && f.IsActive && f.FlatNumber != null && f.FlatNumber.Trim().ToLowerInvariant() == normalized)))));
        }

        public Task AddFlatConfigAsync(PmFlatConfig flatConfig, CancellationToken cancellationToken = default)
        {
            if (flatConfig.Id == 0) flatConfig.Id = _nextFlatId++;
            FlatConfigs.Add(flatConfig);
            return Task.CompletedTask;
        }

        public Task<bool> HasActiveWingFlatMappingAsync(int societyId, int wingId, int floorId, int flatTypeId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Mappings.Any(m =>
                m.SocietyId == societyId &&
                m.WingId == wingId &&
                m.FloorId == floorId &&
                m.FlatTypeId == flatTypeId &&
                m.IsActive));

        public Task<PmSocietyWingFlatConfig?> FindWingFlatMappingAsync(int societyId, int wingId, int floorId, int flatTypeId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Mappings.FirstOrDefault(m =>
                m.SocietyId == societyId &&
                m.WingId == wingId &&
                m.FloorId == floorId &&
                m.FlatTypeId == flatTypeId));

        public Task AddSocietyWingFlatConfigAsync(PmSocietyWingFlatConfig mapping, CancellationToken cancellationToken = default)
        {
            if (mapping.Id == 0) mapping.Id = _nextMappingId++;
            Mappings.Add(mapping);
            return Task.CompletedTask;
        }

        public Task<int> DeactivateWingConfigsAsync(int societyId, int wingId, CancellationToken cancellationToken = default)
        {
            var matches = Mappings.Where(m => m.SocietyId == societyId && m.WingId == wingId && m.IsActive).ToList();
            foreach (var match in matches) match.IsActive = false;
            return Task.FromResult(matches.Count);
        }

        public Task<int> DeactivateFloorConfigsAsync(int societyId, int wingId, int floorId, CancellationToken cancellationToken = default)
        {
            var matches = Mappings.Where(m => m.SocietyId == societyId && m.WingId == wingId && m.FloorId == floorId && m.IsActive).ToList();
            foreach (var match in matches) match.IsActive = false;

            var affected = matches.Count;
            var floor = Floors.FirstOrDefault(f => f.Id == floorId && f.SocietyID == societyId && f.WingID == wingId && f.IsActive);
            if (floor is not null)
            {
                floor.IsActive = false;
                affected++;
            }

            return Task.FromResult(affected);
        }

        public Task<bool> DeactivateFlatConfigAsync(int societyId, int wingId, int floorId, int flatId, CancellationToken cancellationToken = default)
        {
            var match = Mappings.FirstOrDefault(m =>
                m.SocietyId == societyId &&
                m.WingId == wingId &&
                m.FloorId == floorId &&
                (m.Id == flatId || m.FlatTypeId == flatId) &&
                m.IsActive);

            if (match is null) return Task.FromResult(false);
            match.IsActive = false;
            return Task.FromResult(true);
        }
    }

    private static FakeSocietyConfigurationRepository SeedMasterData()
    {
        var repo = new FakeSocietyConfigurationRepository();
        repo.Societies.Add(new PmAccount { ID = 1, SocName = "Society One", Code = "PMSOC1", IsActive = true });
        repo.Wings.Add(new WingMaster { Id = 10, SocietyID = 1, Code = "A", Name = "Wing A", IsActive = true });
        repo.Floors.Add(new FloorMaster { Id = 20, SocietyID = 1, WingID = 10, Name = "Floor 1", FloorNumber = 1, IsActive = true });
        repo.FlatTypes.Add(new FlatCategoryMaster { Id = 3, Type = "2BHK" });
        return repo;
    }

    [Fact]
    public async Task CreateFlatAsync_CreatesFlatAndMappingInTransaction_UsingGeneratedFlatId()
    {
        var repo = SeedMasterData();
        var uow = new FakeUnitOfWork();
        var sut = new SocietyConfigurationService(repo, uow);

        var result = await sut.CreateFlatAsync(new CreateFlatDto
        {
            SocietyId = 1,
            WingId = 10,
            FloorId = 20,
            Code = "  A-105  ",
            TypeId = 3
        });

        uow.TransactionCount.Should().Be(1);
        uow.SaveChangesCount.Should().Be(2);
        repo.FlatConfigs.Should().ContainSingle(f => f.FlatNumber == "A-105" && f.FlatTypeID == 3 && f.IsActive);
        var createdFlat = repo.FlatConfigs.Single();
        repo.Mappings.Should().ContainSingle(m =>
            m.SocietyId == 1 &&
            m.WingId == 10 &&
            m.FloorId == 20 &&
            m.FlatID == createdFlat.Id &&
            m.FlatNumber == "A-105" &&
            m.IsActive);

        result.Id.Should().Be(createdFlat.Id);
        result.Code.Should().Be("A-105");
        result.TypeName.Should().Be("2BHK");
        result.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task CreateFlatConfigAsync_ValidatesHierarchyAndRejectsCrossSocietyOrDuplicateFlats()
    {
        var repo = SeedMasterData();
        repo.FlatConfigs.Add(new PmFlatConfig { Id = 99, FlatNumber = "A-101", FlatTypeID = 3, IsActive = true });
        repo.Mappings.Add(new PmSocietyWingFlatConfig
        {
            Id = 500,
            SocietyId = 1,
            WingId = 10,
            FloorId = 20,
            FlatID = 99,
            FlatTypeId = 3,
            FlatNumber = "A-101",
            IsActive = true
        });
        var uow = new FakeUnitOfWork();
        var sut = new SocietyConfigurationService(repo, uow);

        await FluentActions.Invoking(() => sut.CreateFlatConfigAsync(new CreatePmFlatConfigDto
        {
            SocietyId = 999,
            WingId = 10,
            FloorId = 20,
            Code = "A-102",
            TypeId = 3
        })).Should().ThrowAsync<InvalidOperationException>().WithMessage("Selected society does not exist.");

        await FluentActions.Invoking(() => sut.CreateFlatConfigAsync(new CreatePmFlatConfigDto
        {
            SocietyId = 1,
            WingId = 10,
            FloorId = 20,
            Code = "A-101",
            TypeId = 3
        })).Should().ThrowAsync<InvalidOperationException>().WithMessage("Flat number 'A-101' already exists.");

        uow.TransactionCount.Should().Be(0);
    }

    [Fact]
    public async Task AddMappingAsync_ReactivatesInactiveMapping_AndRejectsActiveDuplicate()
    {
        var repo = SeedMasterData();
        repo.Mappings.Add(new PmSocietyWingFlatConfig
        {
            Id = 50,
            SocietyId = 1,
            WingId = 10,
            FloorId = 20,
            FlatTypeId = 3,
            IsActive = false
        });
        var uow = new FakeUnitOfWork();
        var sut = new SocietyConfigurationService(repo, uow);

        var reactivated = await sut.AddMappingAsync(1, new CreateSocietyMappingDto
        {
            WingId = 10,
            FloorId = 20,
            FlatTypeId = 3
        });

        reactivated.Id.Should().Be(50);
        reactivated.IsActive.Should().BeTrue();
        reactivated.TypeName.Should().Be("2BHK");
        uow.TransactionCount.Should().Be(1);
        uow.SaveChangesCount.Should().Be(1);

        await FluentActions.Invoking(() => sut.AddMappingAsync(1, new CreateSocietyMappingDto
        {
            WingId = 10,
            FloorId = 20,
            FlatTypeId = 3
        })).Should().ThrowAsync<InvalidOperationException>().WithMessage("*already mapped*");
    }

    [Fact]
    public async Task AddMappingAsync_ValidatesFlatIdCompatibilityScopingAndReactivationPreservation()
    {
        var repo = SeedMasterData();
        repo.Societies.Add(new PmAccount { ID = 2, SocName = "Society Two", Code = "PMSOC2", IsActive = true });
        repo.Wings.Add(new WingMaster { Id = 11, SocietyID = 2, Code = "B", Name = "Wing B", IsActive = true });
        repo.Floors.Add(new FloorMaster { Id = 21, SocietyID = 2, WingID = 11, Name = "Floor 1", FloorNumber = 1, IsActive = true });
        repo.FlatTypes.Add(new FlatCategoryMaster { Id = 4, Type = "3BHK" });
        repo.FlatConfigs.Add(new PmFlatConfig { Id = 150, FlatNumber = "A-150", FlatTypeID = 3, IsActive = true });
        var uow = new FakeUnitOfWork();
        var sut = new SocietyConfigurationService(repo, uow);

        // Missing FlatId rejected for new mapping (never inserts FlatID = 0)
        await FluentActions.Invoking(() => sut.AddMappingAsync(1, new CreateSocietyMappingDto
        {
            WingId = 10,
            FloorId = 20,
            FlatTypeId = 3
        })).Should().ThrowAsync<InvalidOperationException>().WithMessage("*FlatId*");

        // Nonexistent FlatId rejected
        await FluentActions.Invoking(() => sut.AddMappingAsync(1, new CreateSocietyMappingDto
        {
            WingId = 10,
            FloorId = 20,
            FlatId = 9999
        })).Should().ThrowAsync<InvalidOperationException>().WithMessage("*does not exist*");

        // Incompatible FlatTypeId rejected
        await FluentActions.Invoking(() => sut.AddMappingAsync(1, new CreateSocietyMappingDto
        {
            WingId = 10,
            FloorId = 20,
            FlatId = 150,
            FlatTypeId = 4
        })).Should().ThrowAsync<InvalidOperationException>().WithMessage("*does not match*");

        // Cross-society wing rejected
        await FluentActions.Invoking(() => sut.AddMappingAsync(1, new CreateSocietyMappingDto
        {
            WingId = 11,
            FloorId = 21,
            FlatId = 150
        })).Should().ThrowAsync<InvalidOperationException>().WithMessage("*does not belong to this society*");

        // Valid FlatId creates mapping preserving FlatID and FlatNumber
        var created = await sut.AddMappingAsync(1, new CreateSocietyMappingDto
        {
            WingId = 10,
            FloorId = 20,
            FlatId = 150
        });
        created.FlatNumber.Should().Be("A-150");
        repo.Mappings.Should().ContainSingle(m => m.FlatID == 150 && m.FlatTypeId == 3 && m.IsActive);

        // Deactivate flat mapping and reactivate preserves existing FlatID = 150
        await sut.DeactivateFlatAsync(1, 10, 20, created.Id);
        var reactivated = await sut.AddMappingAsync(1, new CreateSocietyMappingDto
        {
            WingId = 10,
            FloorId = 20,
            FlatTypeId = 3
        });
        reactivated.IsActive.Should().BeTrue();
        repo.Mappings.Single().FlatID.Should().Be(150);
    }

    [Fact]
    public async Task CreateFlatAsync_EnforcesSocietyAndWingUniqueness_AllowingOtherWingsSocietiesAndInactive()
    {
        var repo = SeedMasterData();
        repo.Societies.Add(new PmAccount { ID = 2, SocName = "Society Two", Code = "PMSOC2", IsActive = true });
        repo.Wings.Add(new WingMaster { Id = 12, SocietyID = 1, Code = "B", Name = "Wing B", IsActive = true });
        repo.Floors.Add(new FloorMaster { Id = 22, SocietyID = 1, WingID = 12, Name = "Floor 1", FloorNumber = 1, IsActive = true });
        repo.Wings.Add(new WingMaster { Id = 13, SocietyID = 2, Code = "A2", Name = "Wing A2", IsActive = true });
        repo.Floors.Add(new FloorMaster { Id = 23, SocietyID = 2, WingID = 13, Name = "Floor 1", FloorNumber = 1, IsActive = true });
        var sut = new SocietyConfigurationService(repo, new FakeUnitOfWork());

        await sut.CreateFlatAsync(new CreateFlatDto { SocietyId = 1, WingId = 10, FloorId = 20, Code = "101", TypeId = 3 });

        // Same society + same wing rejected
        await FluentActions.Invoking(() => sut.CreateFlatAsync(new CreateFlatDto
        {
            SocietyId = 1,
            WingId = 10,
            FloorId = 20,
            Code = "101",
            TypeId = 3
        })).Should().ThrowAsync<InvalidOperationException>().WithMessage("Flat number '101' already exists.");

        // Same society + other wing allowed
        var otherWingFlat = await sut.CreateFlatAsync(new CreateFlatDto { SocietyId = 1, WingId = 12, FloorId = 22, Code = "101", TypeId = 3 });
        otherWingFlat.Code.Should().Be("101");

        // Other society allowed
        var otherSocietyFlat = await sut.CreateFlatAsync(new CreateFlatDto { SocietyId = 2, WingId = 13, FloorId = 23, Code = "101", TypeId = 3 });
        otherSocietyFlat.Code.Should().Be("101");

        // Inactive mapping in Society 1 Wing 10 no longer blocks creating 101 again
        await sut.DeactivateWingForSocietyAsync(1, 10);
        var recreated = await sut.CreateFlatAsync(new CreateFlatDto { SocietyId = 1, WingId = 10, FloorId = 20, Code = "101", TypeId = 3 });
        recreated.Code.Should().Be("101");
    }

    [Fact]
    public async Task WingWorkflows_EnforceUniqueness_NotFound_AndActiveConfigProtection()
    {
        var repo = SeedMasterData();
        repo.Mappings.Add(new PmSocietyWingFlatConfig { Id = 1, SocietyId = 1, WingId = 10, FloorId = 20, FlatTypeId = 3, IsActive = true });
        var uow = new FakeUnitOfWork();
        var sut = new SocietyConfigurationService(repo, uow);

        await FluentActions.Invoking(() => sut.CreateWingAsync(new CreateWingDto { SocietyID = 1, Code = "a", Name = "Wing Other" }))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*code already exists*");

        var created = await sut.CreateWingAsync(new CreateWingDto { SocietyID = 1, Code = " B ", Name = " Wing B " });
        created.Code.Should().Be("B");
        created.Name.Should().Be("Wing B");

        await FluentActions.Invoking(() => sut.UpdateWingAsync(9999, new UpdateWingDto { Code = "Z", Name = "Wing Z" }))
            .Should().ThrowAsync<KeyNotFoundException>().WithMessage("Wing not found.");

        await FluentActions.Invoking(() => sut.DeleteWingAsync(10))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*used in an active society configuration*");

        await sut.DeleteWingAsync(created.Id);
        repo.Wings.Single(w => w.Id == created.Id).IsActive.Should().BeFalse();

        var reactivated = await sut.CreateWingAsync(new CreateWingDto { SocietyID = 1, Code = "b", Name = "Wing B Reborn" });
        reactivated.Id.Should().Be(created.Id);
        reactivated.IsActive.Should().BeTrue();
        reactivated.Code.Should().Be("b");
        reactivated.Name.Should().Be("Wing B Reborn");
    }

    [Fact]
    public async Task DeactivateFloorForSocietyAsync_DeactivatesEmptyAndMappedFloors_WhileProtectingGlobalAndCrossTenantFloors()
    {
        var repo = SeedMasterData();
        repo.Floors.Add(new FloorMaster { Id = 31, SocietyID = 1, WingID = 10, Name = "Empty Floor", FloorNumber = 2, IsActive = true });
        repo.Floors.Add(new FloorMaster { Id = 99, SocietyID = null, WingID = null, Name = "Global Template", FloorNumber = 0, IsActive = true });
        repo.Mappings.Add(new PmSocietyWingFlatConfig { Id = 88, SocietyId = 1, WingId = 10, FloorId = 99, FlatTypeId = 3, IsActive = true });
        var sut = new SocietyConfigurationService(repo, new FakeUnitOfWork());

        // 1. Empty society-wing floor with 0 flat mappings can be deleted/deactivated cleanly
        await sut.DeactivateFloorForSocietyAsync(1, 10, 31);
        repo.Floors.Single(f => f.Id == 31).IsActive.Should().BeFalse();

        // 2. Deleting an already-deactivated floor or wrong society/wing fails
        await FluentActions.Invoking(() => sut.DeactivateFloorForSocietyAsync(1, 10, 31))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Floor is not configured for this society wing.");
        await FluentActions.Invoking(() => sut.DeactivateFloorForSocietyAsync(2, 10, 20))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Floor is not configured for this society wing.");
        repo.Floors.Single(f => f.Id == 20).IsActive.Should().BeTrue();

        // 3. Global template floor (SocietyID == null) with active mapping deactivates mapping without deactivating global template
        await sut.DeactivateFloorForSocietyAsync(1, 10, 99);
        repo.Mappings.Single(m => m.Id == 88).IsActive.Should().BeFalse();
        repo.Floors.Single(f => f.Id == 99).IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task DeleteSocietyAsync_AndDeactivations_EnforceBusinessGuards()
    {
        var repo = SeedMasterData();
        repo.Mappings.Add(new PmSocietyWingFlatConfig { Id = 77, SocietyId = 1, WingId = 10, FloorId = 20, FlatTypeId = 3, IsActive = true });
        var uow = new FakeUnitOfWork();
        var sut = new SocietyConfigurationService(repo, uow);

        await FluentActions.Invoking(() => sut.DeleteSocietyAsync(1))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*active wing/floor/flat configuration*");

        await sut.DeactivateWingForSocietyAsync(1, 10);
        repo.Mappings.Single(m => m.Id == 77).IsActive.Should().BeFalse();

        repo.SocietiesWithActiveResidents.Add(1);
        await FluentActions.Invoking(() => sut.DeleteSocietyAsync(1))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*residents are linked to it*");

        repo.SocietiesWithActiveResidents.Remove(1);
        await sut.DeleteSocietyAsync(1);
        repo.Societies.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateFloorAsync_ValidatesWingSocietyOwnership()
    {
        var repo = SeedMasterData();
        var uow = new FakeUnitOfWork();
        var sut = new SocietyConfigurationService(repo, uow);

        await FluentActions.Invoking(() => sut.CreateFloorAsync(new CreateFloorDto
        {
            SocietyId = 2,
            WingId = 10,
            Name = "Floor 2",
            FloorNumber = 2
        })).Should().ThrowAsync<InvalidOperationException>().WithMessage("Selected wing does not belong to the selected society.");

        var floor = await sut.CreateFloorAsync(new CreateFloorDto
        {
            SocietyId = 1,
            WingId = 10,
            Name = "  Floor 2  ",
            FloorNumber = 2,
            IsActive = true
        });

        floor.Name.Should().Be("Floor 2");
        floor.FloorNumber.Should().Be(2);
        uow.SaveChangesCount.Should().Be(1);
    }

    [Fact]
    public async Task FlatUniqueness_UsesFloorAndNormalizedFlatNumber_AcrossCreateFlatAndAddMapping()
    {
        var repo = SeedMasterData();
        repo.Floors.Add(new FloorMaster { Id = 21, SocietyID = 1, WingID = 10, Name = "Floor 2", FloorNumber = 2, IsActive = true });
        var sut = new SocietyConfigurationService(repo, new FakeUnitOfWork());

        var created = await sut.CreateFlatAsync(new CreateFlatDto
        {
            SocietyId = 1,
            WingId = 10,
            FloorId = 20,
            Code = "  a-101  ",
            TypeId = 3
        });
        created.Code.Should().Be("a-101");

        // Case-insensitive + trimmed duplicate on same society + wing + floor rejected
        await FluentActions.Invoking(() => sut.CreateFlatAsync(new CreateFlatDto
        {
            SocietyId = 1,
            WingId = 10,
            FloorId = 20,
            Code = "A-101",
            TypeId = 3
        })).Should().ThrowAsync<InvalidOperationException>().WithMessage("Flat number 'A-101' already exists.");

        // Same flat number allowed on a different floor in the same wing
        var floor2Flat = await sut.CreateFlatAsync(new CreateFlatDto
        {
            SocietyId = 1,
            WingId = 10,
            FloorId = 21,
            Code = "A-101",
            TypeId = 3
        });
        floor2Flat.Code.Should().Be("A-101");

        // AddMappingAsync uses the exact same uniqueness rule
        repo.FlatTypes.Add(new FlatCategoryMaster { Id = 4, Type = "3BHK" });
        repo.FlatConfigs.Add(new PmFlatConfig { Id = 200, FlatNumber = " A-101 ", FlatTypeID = 4, IsActive = true });
        await FluentActions.Invoking(() => sut.AddMappingAsync(1, new CreateSocietyMappingDto
        {
            WingId = 10,
            FloorId = 20,
            FlatTypeId = 4,
            FlatId = 200
        })).Should().ThrowAsync<InvalidOperationException>().WithMessage("Flat number 'A-101' already exists.");
    }

    [Fact]
    public async Task WingCodeAndActiveNameUniqueness_AreSocietyScoped_WithInactiveCodeReactivatedAndInactiveNameReusable()
    {
        var repo = new FakeSocietyConfigurationRepository();
        repo.Societies.AddRange(new[]
        {
            new PmAccount { ID = 11, SocName = "Society 11", Code = "S11", IsActive = true },
            new PmAccount { ID = 12, SocName = "Society 12", Code = "S12", IsActive = true },
            new PmAccount { ID = 13, SocName = "Society 13", Code = "S13", IsActive = true }
        });
        var sut = new SocietyConfigurationService(repo, new FakeUnitOfWork());

        // 1. Society 11 creates Wing Code A / Name Wing A
        var s11WingA = await sut.CreateWingAsync(new CreateWingDto { SocietyID = 11, Code = "A", Name = "Wing A" });
        s11WingA.Code.Should().Be("A");
        s11WingA.Name.Should().Be("Wing A");

        // 2 & 3. Society 11 cannot create duplicate A or lowercase a
        await FluentActions.Invoking(() => sut.CreateWingAsync(new CreateWingDto { SocietyID = 11, Code = "A", Name = "Wing Two" }))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("A wing with this code already exists.");
        await FluentActions.Invoking(() => sut.CreateWingAsync(new CreateWingDto { SocietyID = 11, Code = "a", Name = "Wing Two" }))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("A wing with this code already exists.");

        // 4 & 5. Societies 12 & 13 can BOTH create Wing Code A and Active Name Wing A
        var s12WingA = await sut.CreateWingAsync(new CreateWingDto { SocietyID = 12, Code = "A", Name = "Wing A" });
        var s13WingA = await sut.CreateWingAsync(new CreateWingDto { SocietyID = 13, Code = "A", Name = "Wing A" });
        s12WingA.Code.Should().Be("A");
        s13WingA.Code.Should().Be("A");

        // Name 1 & 2. Two active wings in Society 11 cannot share Name "Wing A" / "wing a"
        await FluentActions.Invoking(() => sut.CreateWingAsync(new CreateWingDto { SocietyID = 11, Code = "B", Name = "Wing A" }))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("An active wing with this name already exists.");
        await FluentActions.Invoking(() => sut.CreateWingAsync(new CreateWingDto { SocietyID = 11, Code = "B", Name = "wing a" }))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("An active wing with this name already exists.");

        // Create second wing in Society 11 with distinct code/name for update checks
        var s11WingB = await sut.CreateWingAsync(new CreateWingDto { SocietyID = 11, Code = "B", Name = "Wing B" });

        // Update 7 & Name 5: Updating own wing excludes its own ID (keeps code A & name Wing A)
        var selfUpdated = await sut.UpdateWingAsync(s11WingA.Id, new UpdateWingDto { Code = "A", Name = "Wing A", IsActive = true });
        selfUpdated.Code.Should().Be("A");

        // Update 8: Updating Wing B in Society 11 to Code A (belonging to another wing in Society 11) still throws
        await FluentActions.Invoking(() => sut.UpdateWingAsync(s11WingB.Id, new UpdateWingDto { Code = "A", Name = "Wing B Updated", IsActive = true }))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("A wing with this code already exists.");

        // Update 9: Updating Wing B in Society 11 to Code C (already used in Society 12) is allowed
        var s12WingC = await sut.CreateWingAsync(new CreateWingDto { SocietyID = 12, Code = "C", Name = "Wing C" });
        s12WingC.Code.Should().Be("C");
        var s11UpdatedToC = await sut.UpdateWingAsync(s11WingB.Id, new UpdateWingDto { Code = "C", Name = "Wing B Updated", IsActive = true });
        s11UpdatedToC.Code.Should().Be("C");

        // Code 6 & Name 4: Soft-deactivate Society 11 Wing A -> Name "Wing A" is reusable by Code D, and recreating Code A reactivates the inactive wing
        await sut.DeleteWingAsync(s11WingA.Id);
        repo.Wings.Single(w => w.Id == s11WingA.Id).IsActive.Should().BeFalse();

        var reusedNameWing = await sut.CreateWingAsync(new CreateWingDto { SocietyID = 11, Code = "D", Name = "Wing A" });
        reusedNameWing.Code.Should().Be("D");
        reusedNameWing.Name.Should().Be("Wing A");

        var reactivatedWingA = await sut.CreateWingAsync(new CreateWingDto { SocietyID = 11, Code = "A", Name = "Wing A Reactivated" });
        reactivatedWingA.Id.Should().Be(s11WingA.Id);
        reactivatedWingA.IsActive.Should().BeTrue();
        reactivatedWingA.Name.Should().Be("Wing A Reactivated");
        repo.Wings.Count(w => w.SocietyID == 11 && w.Code.Equals("A", StringComparison.OrdinalIgnoreCase)).Should().Be(1);

        // Once reactivated, creating duplicate Code A again is rejected
        await FluentActions.Invoking(() => sut.CreateWingAsync(new CreateWingDto { SocietyID = 11, Code = "A", Name = "Wing New" }))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("A wing with this code already exists.");
    }
}
