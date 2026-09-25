using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Oversight.Systems.Endpoints;
using Oversight.Systems.Http;

namespace Oversight.Systems;

/// <summary>
/// Hosts the mock systems inside any ASP.NET Core application: the standalone Systems host, the
/// evaluation harness and the demo web app all call these two methods.
/// </summary>
public static class EnterpriseSystemsExtensions
{
    public const string RateLimitPolicy = "enterprise-systems";

    public static IServiceCollection AddEnterpriseSystems(this IServiceCollection services, Action<EnterpriseSystemsOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        OptionsBuilder<EnterpriseSystemsOptions> builder = services.AddOptions<EnterpriseSystemsOptions>();
        if (configure is not null)
        {
            builder.Configure(configure);
        }

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<Persistence.SystemsDatabase>();
        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.AddPolicy(RateLimitPolicy, context =>
            {
                EnterpriseSystemsOptions options = context.RequestServices.GetRequiredService<IOptions<EnterpriseSystemsOptions>>().Value;
                return RateLimitPartition.GetFixedWindowLimiter("all-clients", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = Math.Max(1, options.RequestsPerMinute),
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true,
                });
            });
            limiter.OnRejected = async (context, cancellationToken) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = "60";
                await context.HttpContext.Response.WriteAsJsonAsync(Problems.TooManyRequests(), cancellationToken);
            };
        });

        return services;
    }

    public static IServiceCollection AddEnterpriseSystems(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddEnterpriseSystems();
        services.Configure<EnterpriseSystemsOptions>(configuration.GetSection(EnterpriseSystemsOptions.SectionName));
        return services;
    }

    /// <summary>Maps the API under /api and turns on the rate limiter. Call once per application.</summary>
    public static WebApplication MapEnterpriseSystems(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseRateLimiter();
        EnterpriseSystemsOptions options = app.Services.GetRequiredService<IOptions<EnterpriseSystemsOptions>>().Value;
        RouteGroupBuilder api = app.MapGroup("/api").RequireRateLimiting(RateLimitPolicy);
        ReadEndpoints.Map(api);
        WriteEndpoints.Map(api, options);
        return app;
    }
}
