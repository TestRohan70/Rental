using Premisus.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Premisus.Application.Features.ResidentManagement.Services;

/// <summary>
/// Shared deterministic D3.1 / D3.2 rules for primary operational contact assignment and succession.
/// Approved Owners always take precedence over Tenants; multiple eligible candidates require explicit SocietyAdmin selection.
/// </summary>
internal static class ResidentPrimaryPolicy
{
    public static bool IsTenant(string? ownershipType) =>
        string.Equals(ownershipType?.Trim(), "Tenant", StringComparison.OrdinalIgnoreCase);

    public static bool ApplyOnActivation(ResidentFlatMapping targetMapping, List<ResidentFlatMapping> activeApprovedPeers)
    {
        var isTenant = IsTenant(targetMapping.OwnershipType);
        var activeOwners = activeApprovedPeers.Where(p => !IsTenant(p.OwnershipType)).ToList();

        if (!isTenant)
        {
            var hasPrimaryOwner = activeOwners.Any(p => p.IsPrimary);
            if (!hasPrimaryOwner)
            {
                // Approved Owners supersede any operational primary Tenant.
                foreach (var peer in activeApprovedPeers.Where(p => IsTenant(p.OwnershipType) && p.IsPrimary))
                {
                    peer.IsPrimary = false;
                }

                targetMapping.IsPrimary = true;
                return true;
            }

            targetMapping.IsPrimary = false;
            return false;
        }

        // Sole approved Tenant may hold operational primary only when zero approved Owners exist and no occupant already holds primary.
        var shouldBecomePrimary = activeOwners.Count == 0 && activeApprovedPeers.Count == 0;
        targetMapping.IsPrimary = shouldBecomePrimary;
        return shouldBecomePrimary;
    }

    public static void ResolveSuccessionOnDeactivation(
        ResidentFlatMapping departingMapping,
        List<ResidentFlatMapping> remainingApprovedPeers,
        int? successorResidentId)
    {
        if (!departingMapping.IsPrimary)
        {
            departingMapping.IsPrimary = false;
            return;
        }

        var eligibleOwners = remainingApprovedPeers.Where(p => !IsTenant(p.OwnershipType)).ToList();
        var eligibleTenants = remainingApprovedPeers.Where(p => IsTenant(p.OwnershipType)).ToList();
        var eligibleCandidates = eligibleOwners.Count > 0 ? eligibleOwners : eligibleTenants;

        if (eligibleCandidates.Count == 0)
        {
            departingMapping.IsPrimary = false;
            return;
        }

        // Preserve any already-designated primary owner (e.g. legacy multi-primary cleanup).
        var existingPrimaryOwner = eligibleOwners.FirstOrDefault(p => p.IsPrimary);
        if (existingPrimaryOwner is not null)
        {
            departingMapping.IsPrimary = false;
            EnsureSinglePrimary(remainingApprovedPeers, existingPrimaryOwner);
            return;
        }

        if (eligibleCandidates.Count == 1)
        {
            var soleCandidate = eligibleCandidates[0];
            if (successorResidentId.HasValue && successorResidentId.Value != soleCandidate.ResidentId)
            {
                throw new InvalidOperationException(
                    $"Selected successorResidentId {successorResidentId.Value} is not an eligible approved resident mapped to flat {departingMapping.SocietyWingFlatConfigId}.");
            }

            departingMapping.IsPrimary = false;
            EnsureSinglePrimary(remainingApprovedPeers, soleCandidate);
            return;
        }

        if (!successorResidentId.HasValue)
        {
            throw new InvalidOperationException(
                $"Multiple eligible approved residents remain for flat {departingMapping.SocietyWingFlatConfigId}. Specify a valid successorResidentId before deactivating the primary resident.");
        }

        var chosen = eligibleCandidates.FirstOrDefault(p => p.ResidentId == successorResidentId.Value)
            ?? throw new InvalidOperationException(
                $"Selected successorResidentId {successorResidentId.Value} is not an eligible approved resident mapped to flat {departingMapping.SocietyWingFlatConfigId} in this society.");

        departingMapping.IsPrimary = false;
        EnsureSinglePrimary(remainingApprovedPeers, chosen);
    }

    private static void EnsureSinglePrimary(List<ResidentFlatMapping> peers, ResidentFlatMapping primary)
    {
        foreach (var peer in peers)
        {
            peer.IsPrimary = ReferenceEquals(peer, primary);
        }
    }
}
