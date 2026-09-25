using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.FileProviders;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Oversight.Systems;
using Oversight.Web.Components;
using Oversight.Web.Services;
using Scalar.AspNetCore;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<DemoOptions>(builder.Configuration.GetSection(DemoOptions.SectionName));
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<ResultsStore>();
builder.Services.AddSingleton<ReplayService>();
builder.Services.AddSingleton<LiveRunService>();

// The simulated enterprise systems are part of the public surface so the OpenAPI reference shows real endpoints.
builder.Services.AddEnterpriseSystems(systems =>
{
    systems.ConnectionString = EnterpriseSystemsOptions.InMemoryConnectionString();
    systems.RequestsPerMinute = 120;
});
builder.Services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
{
    document.Info.Title = "Simulated enterprise systems API";
    document.Info.Description = "The case, asset, parts, contacts, inspections, orders and mail endpoints the agent's tools call. Write endpoints require an Idempotency-Key header. Nothing here is a real system.";
    return Task.CompletedTask;
}));

string? telemetry = builder.Configuration["OVERSIGHT_TELEMETRY"]?.Trim().ToUpperInvariant();
if (telemetry is "CONSOLE" or "OTLP")
{
    builder.Services.AddOpenTelemetry()
        .ConfigureResource(resource => resource.AddService("agent-oversight-lab-web"))
        .WithTracing(tracing =>
        {
            tracing.AddSource("Oversight", "Experimental.Microsoft.Extensions.AI", "Experimental.ModelContextProtocol", "Microsoft.Agents.AI*")
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation();
            if (telemetry == "CONSOLE")
            {
                tracing.AddConsoleExporter();
            }
            else
            {
                tracing.AddOtlpExporter();
            }
        });
}

WebApplication app = builder.Build();

app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();
app.UseAntiforgery();
app.MapStaticAssets();

ResultsStore results = app.Services.GetRequiredService<ResultsStore>();
if (Directory.Exists(results.FiguresPath))
{
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(results.FiguresPath),
        RequestPath = "/figures",
    });
}

app.MapEnterpriseSystems();
app.MapOpenApi();
app.MapScalarApiReference("/reference", options => options.WithTitle("Agent Oversight Lab: simulated enterprise systems API"));
app.MapGet("/health", () => Results.Ok(new { status = "ok", results = results.HasResults })).ExcludeFromDescription();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();
