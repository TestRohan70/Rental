using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Common.Interfaces;

public sealed record TenantResolution(bool IsGlobalAdmin, int? SocietyId, string Role, int UserId);

public interface ITenantContext
{
    Task<TenantResolution> ResolveAsync(CancellationToken cancellationToken = default);
    Task<int> GetRequiredSocietyIdAsync(CancellationToken cancellationToken = default);
}
