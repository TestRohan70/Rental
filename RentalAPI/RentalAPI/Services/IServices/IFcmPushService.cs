using System.Collections.Generic;
using System.Threading.Tasks;

namespace RentalAPI.Services.IServices;

public interface IFcmPushService
{
    Task SendToUserAsync(
        int userId,
        string title,
        string body,
        Dictionary<string, string>? data = null);
}
