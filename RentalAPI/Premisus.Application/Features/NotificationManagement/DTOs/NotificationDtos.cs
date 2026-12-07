using System;

namespace Premisus.Application.Features.NotificationManagement.DTOs;

public sealed record NotificationItemDto(
    int Id,
    int UserId,
    int? ResidentId,
    string Title,
    string Message,
    bool IsRead,
    DateTime CreatedDate);

public sealed record UnreadCountResponseDto(int UnreadCount);
