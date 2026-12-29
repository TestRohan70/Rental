using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RentalAPI.Models;
using RentalAPI.Services.IServices;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace RentalAPI.Services;

public class FcmPushService : IFcmPushService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<FcmPushService> _logger;
    private readonly IConfiguration _configuration;
    private readonly object _initLock = new();
    private bool _initialized;
    private bool _enabled;

    public FcmPushService(
        IServiceScopeFactory scopeFactory,
        ILogger<FcmPushService> logger,
        IConfiguration configuration)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _configuration = configuration;
    }

    private bool EnsureInitialized()
    {
        if (_initialized) return _enabled;

        lock (_initLock)
        {
            if (_initialized) return _enabled;
            _initialized = true;

            try
            {
                if (FirebaseApp.DefaultInstance != null)
                {
                    _enabled = true;
                    return true;
                }

                GoogleCredential? credential = null;

                var credJson = Environment.GetEnvironmentVariable("FIREBASE_CREDENTIALS_JSON")
                               ?? _configuration["Firebase:CredentialsJson"];

                var credPath = Environment.GetEnvironmentVariable("FIREBASE_CREDENTIALS_PATH")
                               ?? _configuration["Firebase:CredentialsPath"];

                if (!string.IsNullOrWhiteSpace(credJson))
                {
                    credential = GoogleCredential.FromJson(credJson);
                }
                else if (!string.IsNullOrWhiteSpace(credPath) && File.Exists(credPath))
                {
                    credential = GoogleCredential.FromFile(credPath);
                }

                if (credential == null)
                {
                    _logger.LogWarning(
                        "Firebase FCM is not configured. Set FIREBASE_CREDENTIALS_JSON or FIREBASE_CREDENTIALS_PATH to enable mobile push notifications.");
                    _enabled = false;
                    return false;
                }

                FirebaseApp.Create(new AppOptions { Credential = credential });
                _enabled = true;
                _logger.LogInformation("Firebase Admin SDK initialized for FCM push notifications.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to initialize Firebase Admin SDK.");
                _enabled = false;
            }

            return _enabled;
        }
    }

    public async Task SendToUserAsync(
        int userId,
        string title,
        string body,
        Dictionary<string, string>? data = null)
    {
        if (!EnsureInitialized())
        {
            return;
        }

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var tokens = await db.DeviceTokens
                .Where(t => t.UserId == userId && t.IsActive)
                .ToListAsync();

            if (tokens.Count == 0)
            {
                return;
            }

            var messaging = FirebaseMessaging.DefaultInstance;
            if (messaging == null)
            {
                return;
            }

            var payloadData = data ?? new Dictionary<string, string>();
            var isVisitorApproval =
                payloadData.TryGetValue("type", out var msgType) &&
                string.Equals(msgType, "visitor_approval", StringComparison.OrdinalIgnoreCase);

            var invalidTokens = new List<DeviceToken>();

            foreach (var device in tokens)
            {
                var isAndroid = string.Equals(device.Platform, "android", StringComparison.OrdinalIgnoreCase);

                Message message;
                if (isVisitorApproval && isAndroid)
                {
                    // High-priority data-only Android FCM message so firebaseMessagingBackgroundHandler
                    // ALWAYS runs even when the app is killed or locked, triggering the full-screen alarm UI.
                    message = new Message
                    {
                        Token = device.Token,
                        Data = payloadData,
                        Android = new AndroidConfig
                        {
                            Priority = Priority.High,
                            TimeToLive = TimeSpan.FromSeconds(60)
                        }
                    };
                }
                else
                {
                    message = new Message
                    {
                        Token = device.Token,
                        Notification = new FirebaseAdmin.Messaging.Notification
                        {
                            Title = title,
                            Body = body
                        },
                        Data = payloadData,
                        Android = new AndroidConfig
                        {
                            Priority = Priority.High,
                            Notification = new AndroidNotification
                            {
                                ChannelId = isVisitorApproval ? "premisus_gate_alarm" : "premisus_alerts",
                                Sound = "default",
                                DefaultSound = true,
                                DefaultVibrateTimings = true,
                                Priority = NotificationPriority.MAX,
                                ClickAction = "FLUTTER_NOTIFICATION_CLICK"
                            }
                        },
                        Apns = new ApnsConfig
                        {
                            Aps = new Aps
                            {
                                Sound = "default",
                                Badge = 1,
                                ContentAvailable = true
                            }
                        }
                    };
                }

                try
                {
                    await messaging.SendAsync(message);
                }
                catch (FirebaseMessagingException ex) when (
                    ex.MessagingErrorCode == MessagingErrorCode.Unregistered ||
                    ex.MessagingErrorCode == MessagingErrorCode.InvalidArgument)
                {
                    _logger.LogInformation(
                        "Deactivating stale FCM token Id={Id} for UserId={UserId}",
                        device.Id, userId);
                    invalidTokens.Add(device);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex,
                        "FCM send failed for UserId={UserId}, TokenId={Id}",
                        userId, device.Id);
                }
            }

            if (invalidTokens.Count > 0)
            {
                foreach (var dead in invalidTokens)
                {
                    dead.IsActive = false;
                    dead.UpdatedDate = DateTime.UtcNow;
                }
                await db.SaveChangesAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "FCM push error for UserId={UserId}", userId);
        }
    }
}
