using Premisus.Application.Features.SocietyConfiguration.Interfaces;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.SocietyConfiguration.Services;

/// <summary>
/// Provides anonymous society lookup queries for resident onboarding.
/// </summary>
public sealed class PublicSocietyQueryService : IPublicSocietyQueryService
{
    private readonly IPublicSocietyQueryRepository _repository;

    public PublicSocietyQueryService(IPublicSocietyQueryRepository repository)
    {
        _repository = repository;
    }

    public async Task<PublicSocietyLookupDto?> LookupSocietyAsync(
        string code,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        var trimmedCode = code.Trim();
        return await _repository.LookupSocietyAsync(trimmedCode, cancellationToken);
    }

    public async Task<IReadOnlyList<PublicWingDto>> GetWingsForSocietyAsync(
        int societyId,
        CancellationToken cancellationToken = default)
    {
        if (societyId <= 0)
        {
            return Array.Empty<PublicWingDto>();
        }

        return await _repository.GetWingsForSocietyAsync(societyId, cancellationToken);
    }

    public async Task<IReadOnlyList<PublicFloorDto>> GetFloorsForWingAsync(
        int societyId,
        int wingId,
        CancellationToken cancellationToken = default)
    {
        if (societyId <= 0 || wingId <= 0)
        {
            return Array.Empty<PublicFloorDto>();
        }

        return await _repository.GetFloorsForWingAsync(societyId, wingId, cancellationToken);
    }

    public async Task<IReadOnlyList<PublicFlatConfigDto>> GetFlatsForFloorAsync(
        int societyId,
        int wingId,
        int floorId,
        CancellationToken cancellationToken = default)
    {
        if (societyId <= 0 || wingId <= 0 || floorId <= 0)
        {
            return Array.Empty<PublicFlatConfigDto>();
        }

        return await _repository.GetFlatsForFloorAsync(societyId, wingId, floorId, cancellationToken);
    }
}
