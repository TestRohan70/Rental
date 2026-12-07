using Premisus.Application.Common.Models;
using Premisus.Application.Features.VisitorManagement.DTOs;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.VisitorManagement.Interfaces;

/// <summary>
/// Application orchestration service for planned/unplanned visitor pass lifecycle, OTP verification, and gate check-in/check-out.
/// </summary>
public interface IVisitorWorkflowService
{
    Task<PlannedVisitorResponseDto> CreatePlannedAsync(
        int currentUserId,
        CreatePlannedVisitorRequestDto dto,
        CancellationToken cancellationToken = default);

    Task<VisitorRequestResponseDto> CreateUnplannedAsync(
        int currentUserId,
        CreateUnplannedVisitorRequestDto dto,
        FileUploadPayload? photo,
        CancellationToken cancellationToken = default);

    Task<VisitorRequestResponseDto?> ApproveUnplannedAsync(
        int currentUserId,
        int requestId,
        CancellationToken cancellationToken = default);

    Task<VisitorRequestResponseDto?> RejectUnplannedAsync(
        int currentUserId,
        int requestId,
        CancellationToken cancellationToken = default);

    Task<VisitorRequestResponseDto?> CancelPlannedAsync(
        int currentUserId,
        int requestId,
        CancellationToken cancellationToken = default);

    Task<bool> VerifyOtpAsync(
        int currentUserId,
        VerifyOtpDto dto,
        CancellationToken cancellationToken = default);

    Task<VisitorVisitResponseDto> CheckInAsync(
        int currentUserId,
        CheckInDto dto,
        CancellationToken cancellationToken = default);

    Task<VisitorVisitResponseDto> CheckOutAsync(
        int currentUserId,
        CheckOutDto dto,
        CancellationToken cancellationToken = default);
}
