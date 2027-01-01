using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Premisus.Application.Common.Interfaces;
using Premisus.Infrastructure.Options;
using System;
using System.Collections.Concurrent;

namespace Premisus.Infrastructure.Identity;

/// <summary>
/// Thread-safe in-memory tracker for consecutive failed visitor OTP verification attempts.
/// Limitation: state is process-local; horizontal scaling across multiple API instances requires a shared store.
/// </summary>
public sealed class InMemoryOtpAttemptTracker : IOtpAttemptTracker
{
    private sealed class AttemptState
    {
        public readonly object SyncRoot = new();
        public int FailedAttempts;
        public DateTime? LockedUntilUtc;
        public DateTime LastActivityUtc;
    }

    private readonly ConcurrentDictionary<int, AttemptState> _entries = new();
    private readonly int _maxFailedAttempts;
    private readonly TimeSpan _lockoutDuration;

    public InMemoryOtpAttemptTracker()
        : this(Microsoft.Extensions.Options.Options.Create(new VisitorOtpOptions()))
    {
    }

    public InMemoryOtpAttemptTracker(IOptions<VisitorOtpOptions> options)
    {
        var configured = options?.Value ?? throw new ArgumentNullException(nameof(options));
        if (configured.MaxFailedAttempts <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxFailedAttempts must be greater than zero.");
        }

        if (configured.LockoutMinutes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "LockoutMinutes must be greater than zero.");
        }

        _maxFailedAttempts = configured.MaxFailedAttempts;
        _lockoutDuration = TimeSpan.FromMinutes(configured.LockoutMinutes);
    }

    public bool IsLockedOut(int visitorRequestId, DateTime utcNow)
    {
        if (!_entries.TryGetValue(visitorRequestId, out var state))
        {
            return false;
        }

        lock (state.SyncRoot)
        {
            if (state.LockedUntilUtc.HasValue)
            {
                if (state.LockedUntilUtc.Value > utcNow)
                {
                    return true;
                }

                // Lockout window elapsed; reset consecutive failure counter cleanly.
                state.FailedAttempts = 0;
                state.LockedUntilUtc = null;
            }

            return false;
        }
    }

    public (bool IsLockedOut, int FailedAttempts) RecordFailedAttempt(int visitorRequestId, DateTime utcNow)
    {
        PruneStaleEntriesIfNeeded(utcNow);

        var state = _entries.GetOrAdd(visitorRequestId, _ => new AttemptState());
        lock (state.SyncRoot)
        {
            state.LastActivityUtc = utcNow;

            if (state.LockedUntilUtc.HasValue)
            {
                if (state.LockedUntilUtc.Value > utcNow)
                {
                    return (true, state.FailedAttempts);
                }

                state.FailedAttempts = 0;
                state.LockedUntilUtc = null;
            }

            state.FailedAttempts++;
            if (state.FailedAttempts >= _maxFailedAttempts)
            {
                state.LockedUntilUtc = utcNow.Add(_lockoutDuration);
                return (true, state.FailedAttempts);
            }

            return (false, state.FailedAttempts);
        }
    }

    public void Reset(int visitorRequestId)
    {
        _entries.TryRemove(visitorRequestId, out _);
    }

    private void PruneStaleEntriesIfNeeded(DateTime utcNow)
    {
        if (_entries.Count < 1024)
        {
            return;
        }

        var staleCutoff = utcNow - (_lockoutDuration + TimeSpan.FromHours(1));
        foreach (var pair in _entries)
        {
            if (pair.Value.LastActivityUtc < staleCutoff &&
                (!pair.Value.LockedUntilUtc.HasValue || pair.Value.LockedUntilUtc.Value <= utcNow))
            {
                _entries.TryRemove(pair.Key, out _);
            }
        }
    }
}
