using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.SocietyConfiguration.Interfaces;

public sealed record PublicSocietyLookupDto(int SocietyId, string? Code, string? Name);
public sealed record PublicWingDto(int Id, string Code, string Name);
public sealed record PublicFloorDto(int FloorId, string FloorName, int SocietyId);
public sealed record PublicFlatConfigDto(
    int SocietyWingFlatConfigId,
    int FlatId,
    int? FlatTypeId,
    string? FlatNumber,
    string FlatTypeName,
    int FloorId,
    string FloorName,
    int WingId,
    string WingName);

public interface IPublicSocietyQueryService
{
    Task<PublicSocietyLookupDto?> LookupSocietyAsync(string code, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PublicWingDto>> GetWingsForSocietyAsync(int societyId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PublicFloorDto>> GetFloorsForWingAsync(int societyId, int wingId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PublicFlatConfigDto>> GetFlatsForFloorAsync(int societyId, int wingId, int floorId, CancellationToken cancellationToken = default);
}
