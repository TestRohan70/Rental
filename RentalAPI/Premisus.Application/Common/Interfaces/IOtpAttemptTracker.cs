using System;

namespace Premisus.Application.Common.Interfaces;

/// <summary>
/// Tracks consecutive failed visitor OTP verification attempts and temporary lockout state.
/// </summary>
public interface IOtpAttemptTracker
{
    bool IsLockedOut(int visitorRequestId, DateTime utcNow);
    (bool IsLockedOut, int FailedAttempts) RecordFailedAttempt(int visitorRequestId, DateTime utcNow);
    void Reset(int visitorRequestId);
}
