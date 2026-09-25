using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Scalar.AspNetCore;

namespace Oversight.Systems;

/// <summary>Standalone host for the mock systems, with an OpenAPI document and an API reference page.</summary>
public static class Program
{
    public static void Main(string[] args)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
        builder.Services.AddEnterpriseSystems(builder.Configuration);
        builder.Services.AddOpenApi();

        WebApplication app = builder.Build();
        app.MapOpenApi();
        app.MapScalarApiReference(options => options.Title = "Enterprise systems (mock)");
        app.MapEnterpriseSystems();
        app.MapGet("/", () => Results.Redirect("/scalar/v1")).ExcludeFromDescription();
        app.Run();
    }
}
