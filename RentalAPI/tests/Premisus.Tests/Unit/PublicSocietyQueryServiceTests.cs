using FluentAssertions;
using Premisus.Application.Features.SocietyConfiguration.Interfaces;
using Premisus.Application.Features.SocietyConfiguration.Services;
using Xunit;

namespace Premisus.UnitTests;

[Trait("Category", "Unit")]
public class PublicSocietyQueryServiceTests
{
    private sealed class FakePublicSocietyQueryRepository : IPublicSocietyQueryRepository
    {
        public readonly Dictionary<string, PublicSocietyLookupDto> Societies = new(StringComparer.Ordinal);
        public readonly Dictionary<int, List<PublicWingDto>> WingsBySociety = new();
        public readonly Dictionary<(int SocietyId, int WingId), List<PublicFloorDto>> FloorsByWing = new();
        public readonly Dictionary<(int SocietyId, int WingId, int FloorId), List<PublicFlatConfigDto>> FlatsByFloor = new();

        public string? LastLookupCode { get; private set; }
        public int LookupCallCount { get; private set; }
        public int WingsCallCount { get; private set; }
        public int FloorsCallCount { get; private set; }
        public int FlatsCallCount { get; private set; }

        public Task<PublicSocietyLookupDto?> LookupSocietyAsync(string trimmedCode, CancellationToken cancellationToken = default)
        {
            LookupCallCount++;
            LastLookupCode = trimmedCode;
            return Task.FromResult(Societies.TryGetValue(trimmedCode, out var found) ? found : null);
        }

        public Task<IReadOnlyList<PublicWingDto>> GetWingsForSocietyAsync(int societyId, CancellationToken cancellationToken = default)
        {
            WingsCallCount++;
            IReadOnlyList<PublicWingDto> list = WingsBySociety.TryGetValue(societyId, out var found) ? found : new List<PublicWingDto>();
            return Task.FromResult(list);
        }

        public Task<IReadOnlyList<PublicFloorDto>> GetFloorsForWingAsync(int societyId, int wingId, CancellationToken cancellationToken = default)
        {
            FloorsCallCount++;
            IReadOnlyList<PublicFloorDto> list = FloorsByWing.TryGetValue((societyId, wingId), out var found) ? found : new List<PublicFloorDto>();
            return Task.FromResult(list);
        }

        public Task<IReadOnlyList<PublicFlatConfigDto>> GetFlatsForFloorAsync(int societyId, int wingId, int floorId, CancellationToken cancellationToken = default)
        {
            FlatsCallCount++;
            IReadOnlyList<PublicFlatConfigDto> list = FlatsByFloor.TryGetValue((societyId, wingId, floorId), out var found) ? found : new List<PublicFlatConfigDto>();
            return Task.FromResult(list);
        }
    }

    [Fact]
    public async Task LookupSocietyAsync_TrimsCode_AndReturnsMatch()
    {
        var repo = new FakePublicSocietyQueryRepository();
        repo.Societies["PMSOC1"] = new PublicSocietyLookupDto(1, "PMSOC1", "Society One");

        var sut = new PublicSocietyQueryService(repo);
        var result = await sut.LookupSocietyAsync("  PMSOC1  ");

        result.Should().NotBeNull();
        result!.SocietyId.Should().Be(1);
        result.Code.Should().Be("PMSOC1");
        result.Name.Should().Be("Society One");
        repo.LastLookupCode.Should().Be("PMSOC1");
        repo.LookupCallCount.Should().Be(1);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task LookupSocietyAsync_WhitespaceCode_ReturnsNullWithoutQueryingRepository(string code)
    {
        var repo = new FakePublicSocietyQueryRepository();
        var sut = new PublicSocietyQueryService(repo);

        var result = await sut.LookupSocietyAsync(code);

        result.Should().BeNull();
        repo.LookupCallCount.Should().Be(0);
    }

    [Fact]
    public async Task GetWingsForSocietyAsync_ReturnsRepositoryResults_AndShortCircuitsNonPositiveIds()
    {
        var repo = new FakePublicSocietyQueryRepository();
        repo.WingsBySociety[1] = new List<PublicWingDto> { new(10, "A", "Wing A") };

        var sut = new PublicSocietyQueryService(repo);

        var empty = await sut.GetWingsForSocietyAsync(0);
        empty.Should().BeEmpty();
        repo.WingsCallCount.Should().Be(0);

        var wings = await sut.GetWingsForSocietyAsync(1);
        wings.Should().ContainSingle(w => w.Id == 10 && w.Code == "A" && w.Name == "Wing A");
        repo.WingsCallCount.Should().Be(1);
    }

    [Fact]
    public async Task GetFloorsAndFlats_DelegateForPositiveIds_AndShortCircuitInvalidIds()
    {
        var repo = new FakePublicSocietyQueryRepository();
        repo.FloorsByWing[(1, 10)] = new List<PublicFloorDto> { new(100, "Floor 1", 1) };
        repo.FlatsByFloor[(1, 10, 100)] = new List<PublicFlatConfigDto>
        {
            new(501, 501, 2, "A-101", "2BHK", 100, "Floor 1", 10, "Wing A")
        };

        var sut = new PublicSocietyQueryService(repo);

        (await sut.GetFloorsForWingAsync(1, 0)).Should().BeEmpty();
        (await sut.GetFlatsForFloorAsync(1, 10, -1)).Should().BeEmpty();
        repo.FloorsCallCount.Should().Be(0);
        repo.FlatsCallCount.Should().Be(0);

        var floors = await sut.GetFloorsForWingAsync(1, 10);
        floors.Should().ContainSingle(f => f.FloorId == 100 && f.FloorName == "Floor 1" && f.SocietyId == 1);

        var flats = await sut.GetFlatsForFloorAsync(1, 10, 100);
        flats.Should().ContainSingle(f => f.SocietyWingFlatConfigId == 501 && f.FlatNumber == "A-101" && f.FlatTypeName == "2BHK");
    }
}
