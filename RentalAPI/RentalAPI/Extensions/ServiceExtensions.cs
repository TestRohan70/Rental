using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Premisus.Infrastructure.Options;
using System;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace RentalAPI.Extensions
{
    public static class ServiceExtensions
    {
        public static void ValidateRuntimeConfiguration(
            IConfiguration configuration,
            IHostEnvironment environment)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            ArgumentNullException.ThrowIfNull(environment);

            var isTesting = environment.IsEnvironment("Testing") ||
                            environment.IsEnvironment("PostgresTesting");

            var databaseProvider = configuration["DatabaseProvider"];
            if (string.IsNullOrWhiteSpace(databaseProvider))
            {
                throw new InvalidOperationException("Configuration key 'DatabaseProvider' is missing.");
            }

            if (string.Equals(databaseProvider, "PostgreSQL", StringComparison.OrdinalIgnoreCase))
            {
                var pgConnection = configuration.GetConnectionString("PostgreSqlConnection");
                if (string.IsNullOrWhiteSpace(pgConnection))
                {
                    throw new InvalidOperationException(
                        "ConnectionStrings:PostgreSqlConnection is not configured. Provide it via environment variables (ConnectionStrings__PostgreSqlConnection) or dotnet user-secrets.");
                }

                var builder = new NpgsqlConnectionStringBuilder(pgConnection);
                if (string.IsNullOrWhiteSpace(builder.Host) ||
                    string.IsNullOrWhiteSpace(builder.Database) ||
                    string.IsNullOrWhiteSpace(builder.Username))
                {
                    throw new InvalidOperationException(
                        "ConnectionStrings:PostgreSqlConnection must specify Host, Database, and Username.");
                }

                if (!environment.IsDevelopment() && !isTesting && builder.IncludeErrorDetail)
                {
                    throw new InvalidOperationException(
                        "ConnectionStrings:PostgreSqlConnection must not set 'Include Error Detail=true' in non-development environments.");
                }
            }
            else if (!string.Equals(databaseProvider, "InMemory", StringComparison.OrdinalIgnoreCase))
            {
                var sqlConnection = configuration.GetConnectionString("SqlServerConnection");
                if (string.IsNullOrWhiteSpace(sqlConnection))
                {
                    throw new InvalidOperationException("ConnectionStrings:SqlServerConnection is not configured.");
                }
            }

            var corsOrigins = GetNormalizedCorsOrigins(configuration);
            if (corsOrigins.Any(o => o == "*"))
            {
                throw new InvalidOperationException(
                    "Cors:AllowedOrigins must not contain wildcard '*' when credentialed requests are allowed.");
            }

            if (!environment.IsDevelopment() && !isTesting && corsOrigins.Length == 0)
            {
                throw new InvalidOperationException(
                    "Cors:AllowedOrigins must configure at least one allowed origin in non-development environments.");
            }

            var otpSection = configuration.GetSection("VisitorOtp");
            var maxAttempts = otpSection.GetValue<int?>("MaxFailedAttempts") ?? 5;
            var lockoutMinutes = otpSection.GetValue<int?>("LockoutMinutes") ?? 15;
            if (maxAttempts <= 0 || lockoutMinutes <= 0)
            {
                throw new InvalidOperationException(
                    "VisitorOtp:MaxFailedAttempts and VisitorOtp:LockoutMinutes must be greater than zero.");
            }

            var webRoot = (environment as Microsoft.AspNetCore.Hosting.IWebHostEnvironment)?.WebRootPath ?? string.Empty;
            var (photoOptions, localOptions, s3Options, azureOptions) =
                PhotoStorageConfigurationValidator.BindOptions(configuration, environment.ContentRootPath, webRoot);

            PhotoStorageConfigurationValidator.Validate(
                photoOptions,
                localOptions,
                s3Options,
                azureOptions,
                allowInsecureHttpEndpoints: environment.IsDevelopment() || isTesting,
                requireDedicatedSigningKey: !environment.IsDevelopment() && !isTesting,
                jwtSigningKey: configuration["Jwt:Key"]);
        }

        public static string[] GetNormalizedCorsOrigins(IConfiguration configuration)
        {
            return configuration.GetSection("Cors:AllowedOrigins")
                .Get<string[]>()?
                .Where(o => !string.IsNullOrWhiteSpace(o))
                .Select(o => o.Trim().TrimEnd('/'))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray() ?? Array.Empty<string>();
        }

        public static IServiceCollection AddConfiguredCors(
            this IServiceCollection services,
            IConfiguration configuration)
        {
            var origins = GetNormalizedCorsOrigins(configuration);

            services.AddCors(options =>
            {
                options.AddPolicy("AllowFrontend", policy =>
                {
                    if (origins.Length > 0)
                    {
                        policy.WithOrigins(origins)
                              .AllowAnyHeader()
                              .AllowAnyMethod()
                              .AllowCredentials();
                    }
                });
            });

            return services;
        }

        public static IServiceCollection AddConfiguredForwardedHeaders(
            this IServiceCollection services,
            IConfiguration configuration)
        {
            var section = configuration.GetSection("ForwardedHeaders");
            var forwardLimit = section.GetValue<int?>("ForwardLimit") ?? 2;
            var knownProxies = section.GetSection("KnownProxies").Get<string[]>() ?? Array.Empty<string>();
            var knownNetworks = section.GetSection("KnownNetworks").Get<string[]>() ?? Array.Empty<string>();

            services.Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                options.ForwardLimit = forwardLimit > 0 ? forwardLimit : 2;

                // Keep loopback trust (127.0.0.1 / ::1) intact for local reverse proxies, and append explicit proxy/network entries only when configured.
                foreach (var proxyIp in knownProxies.Where(p => !string.IsNullOrWhiteSpace(p)))
                {
                    if (IPAddress.TryParse(proxyIp.Trim(), out var parsed))
                    {
                        options.KnownProxies.Add(parsed);
                    }
                    else
                    {
                        throw new InvalidOperationException($"Invalid IP address in ForwardedHeaders:KnownProxies: '{proxyIp}'.");
                    }
                }

                foreach (var cidr in knownNetworks.Where(n => !string.IsNullOrWhiteSpace(n)))
                {
                    var parts = cidr.Trim().Split('/', StringSplitOptions.TrimEntries);
                    if (parts.Length == 2 &&
                        IPAddress.TryParse(parts[0], out var prefix) &&
                        int.TryParse(parts[1], out var prefixLength))
                    {
                        options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(prefix, prefixLength));
                    }
                    else
                    {
                        throw new InvalidOperationException($"Invalid CIDR entry in ForwardedHeaders:KnownNetworks: '{cidr}'.");
                    }
                }
            });

            return services;
        }

        public static Task WriteSanitizedHealthResponseAsync(HttpContext context, HealthReport report)
        {
            context.Response.ContentType = "application/json; charset=utf-8";
            var payload = new
            {
                status = report.Status.ToString(),
                checks = report.Entries.ToDictionary(
                    entry => entry.Key,
                    entry => new
                    {
                        status = entry.Value.Status.ToString(),
                        description = entry.Value.Description ?? string.Empty
                    })
            };

            return context.Response.WriteAsync(JsonSerializer.Serialize(payload));
        }

        public static IServiceCollection AddJwtAuthentication(
            this IServiceCollection services,
            IConfiguration configuration)
        {
            services.Configure<JwtSettings>(configuration.GetSection("Jwt"));

            var jwtSettings = configuration.GetSection("Jwt").Get<JwtSettings>()
                ?? throw new InvalidOperationException("JWT configuration section 'Jwt' is missing.");

            if (string.IsNullOrWhiteSpace(jwtSettings.Key) || Encoding.UTF8.GetByteCount(jwtSettings.Key) < 32)
            {
                throw new InvalidOperationException("Jwt:Key must be configured and at least 32 bytes long.");
            }

            if (string.IsNullOrWhiteSpace(jwtSettings.Issuer) || string.IsNullOrWhiteSpace(jwtSettings.Audience))
            {
                throw new InvalidOperationException("Jwt:Issuer and Jwt:Audience must be configured.");
            }

            if (jwtSettings.DurationInMinutes <= 0)
            {
                throw new InvalidOperationException("Jwt:DurationInMinutes must be greater than zero.");
            }

            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(options =>
                {
                    options.Events = new JwtBearerEvents
                    {
                        OnMessageReceived = context =>
                        {
                            var accessToken = context.Request.Query["access_token"];
                            var path = context.HttpContext.Request.Path;
                            if (!string.IsNullOrEmpty(accessToken) &&
                                path.StartsWithSegments("/hubs/notifications"))
                            {
                                context.Token = accessToken;
                            }
                            return Task.CompletedTask;
                        }
                    };
                });

            services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
                .Configure<IOptions<JwtSettings>>((options, jwtOptions) =>
                {
                    var current = jwtOptions.Value;
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidateAudience = true,
                        ValidateLifetime = true,
                        ValidateIssuerSigningKey = true,
                        ValidIssuer = current.Issuer,
                        ValidAudience = current.Audience,
                        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(current.Key)),
                        ClockSkew = TimeSpan.FromMinutes(1)
                    };
                });

            return services;
        }
    }
}
