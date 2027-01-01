using Premisus.Application.Features.VisitorManagement.DTOs;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.VisitorManagement.Interfaces;

/// <summary>
/// Application query service for visitor feeds, active visits, society history, and unit/resident gate lookups.
/// </summary>
public interface IVisitorQueryService
{
    Task<bool> CanReadPhotoAsync(int userId, string fileName, CancellationToken cancellationToken);
    Task<bool> PhotoExistsAsync(string photoPathOrFileName, CancellationToken cancellationToken = default);

    Task<List<VisitorRequestResponseDto>> GetResidentRequestsAsync(
        int currentUserId,
        CancellationToken cancellationToken = default);

    Task<List<VisitorRequestResponseDto>> GetGateRequestsAsync(
        int currentUserId,
        CancellationToken cancellationToken = default);

    Task<List<VisitorRequestResponseDto>> GetCurrentlyInsideAsync(
        int currentUserId,
        CancellationToken cancellationToken = default);

    Task<List<VisitorRequestResponseDto>> GetSocietyHistoryAsync(
        int currentUserId,
        string? statusCode = null,
        string? visitType = null,
        int page = 1,
        int pageSize = 200,
        CancellationToken cancellationToken = default);

    Task<List<WingDto>> GetSocietyWingsAsync(
        int currentUserId,
        CancellationToken cancellationToken = default);

    Task<List<FloorDto>> GetSocietyFloorsAsync(
        int currentUserId,
        int wingId,
        CancellationToken cancellationToken = default);

    Task<List<FlatDto>> GetSocietyFlatsAsync(
        int currentUserId,
        int wingId,
        int floorId,
        CancellationToken cancellationToken = default);

    Task<(ResidentLookupResponseDto? Data, string? ErrorMessage)> LookupResidentAsync(
        int currentUserId,
        string? wing,
        string? flatNo,
        CancellationToken cancellationToken = default);

    Task<(ResidentLookupResponseDto? Data, string? ErrorMessage)> LookupResidentAsync(
        int currentUserId,
        string? wing,
        string? flatNo,
        int? floorId,
        CancellationToken cancellationToken = default);

    Task<(ResidentLookupResponseDto? Data, string? ErrorMessage)> LookupResidentByFlatConfigAsync(
        int currentUserId,
        int wingId,
        int floorId,
        int flatId,
        CancellationToken cancellationToken = default);
}
