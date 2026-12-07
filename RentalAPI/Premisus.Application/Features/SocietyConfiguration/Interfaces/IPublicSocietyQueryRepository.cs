using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.SocietyConfiguration.Interfaces;

public interface IPublicSocietyQueryRepository
{
    Task<PublicSocietyLookupDto?> LookupSocietyAsync(string trimmedCode, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PublicWingDto>> GetWingsForSocietyAsync(int societyId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PublicFloorDto>> GetFloorsForWingAsync(int societyId, int wingId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PublicFlatConfigDto>> GetFlatsForFloorAsync(int societyId, int wingId, int floorId, CancellationToken cancellationToken = default);
}
