using System.Diagnostics;
using Microsoft.AI.Foundry.Local;
using Microsoft.Extensions.Logging;

namespace Oversight.FoundryLocal;

/// <summary>The running endpoint and the model it serves.</summary>
public sealed record FoundryLocalEndpoint(Uri BaseAddress, string ModelId, string Alias, double? FileSizeMb, bool? SupportsToolCalling);

/// <summary>
/// Starts the Foundry Local runtime inside the current process, makes sure the requested model is on
/// disk and loaded, and starts the OpenAI-compatible web service. Downloads happen only when the model
/// is not already cached. Dispose stops the service and unloads the model.
/// </summary>
public sealed class FoundryLocalHost : IAsyncDisposable
{
    private readonly IModel _model;
    private readonly ILogger _logger;
    private bool _disposed;

    private FoundryLocalHost(IModel model, FoundryLocalEndpoint endpoint, ILogger logger)
    {
        _model = model;
        Endpoint = endpoint;
        _logger = logger;
    }

    public FoundryLocalEndpoint Endpoint { get; }

    public static async Task<FoundryLocalHost> StartAsync(
        FoundryLocalHostOptions options,
        ILogger logger,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        if (!FoundryLocalManager.IsInitialized)
        {
            var configuration = new Configuration
            {
                AppName = "agent-oversight-lab",
                ModelCacheDir = options.ModelCacheDirectory,
                Web = new Configuration.WebService { Urls = options.ServiceUrl },
                DisableNonessentialTelemetry = true,
            };
            await FoundryLocalManager.CreateAsync(configuration, logger, cancellationToken);
        }

        FoundryLocalManager manager = FoundryLocalManager.Instance;

        if (options.RegisterExecutionProviders)
        {
            EpDownloadResult result = await manager.DownloadAndRegisterEpsAsync(cancellationToken);
            logger.LogInformation("Execution providers registered: {Registered}; failed: {Failed}", string.Join(",", result.RegisteredEps), string.Join(",", result.FailedEps));
        }

        ICatalog catalog = await manager.GetCatalogAsync(cancellationToken);
        IModel model = await catalog.GetModelAsync(options.ModelAlias, cancellationToken)
            ?? throw new InvalidOperationException($"Model alias '{options.ModelAlias}' is not in the Foundry Local catalog.");

        IModel variant = model.Variants.FirstOrDefault(v => v.Id.Contains(options.VariantFilter, StringComparison.OrdinalIgnoreCase))
            ?? (model.Variants.Count > 0 ? model.Variants[0] : null)
            ?? throw new InvalidOperationException($"Model '{options.ModelAlias}' has no variants.");
        model.SelectVariant(variant);

        var stopwatch = Stopwatch.StartNew();
        if (!await model.IsCachedAsync(cancellationToken))
        {
            progress?.Report($"downloading {variant.Id} ({variant.Info.FileSizeMb:0} MB)");
            int lastBucket = -1;
            await model.DownloadAsync(
                percent =>
                {
                    int bucket = (int)(percent / 10);
                    if (bucket != lastBucket)
                    {
                        lastBucket = bucket;
                        progress?.Report($"download {percent:0}%");
                    }
                },
                cancellationToken);
            logger.LogInformation("Downloaded {Model} in {Elapsed}", variant.Id, stopwatch.Elapsed);
        }

        stopwatch.Restart();
        progress?.Report($"loading {variant.Id}");
        await model.LoadAsync(cancellationToken);
        logger.LogInformation("Loaded {Model} in {Elapsed}", variant.Id, stopwatch.Elapsed);

        if (manager.Urls is null || manager.Urls.Length == 0)
        {
            await manager.StartWebServiceAsync(cancellationToken);
        }

        string baseUrl = (manager.Urls ?? [options.ServiceUrl])[0].TrimEnd('/');
        var endpoint = new FoundryLocalEndpoint(
            new Uri(baseUrl + "/v1"),
            variant.Id,
            options.ModelAlias,
            variant.Info.FileSizeMb,
            variant.Info.SupportsToolCalling);
        progress?.Report($"serving {variant.Id} at {endpoint.BaseAddress}");

        return new FoundryLocalHost(model, endpoint, logger);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            if (FoundryLocalManager.IsInitialized)
            {
                await FoundryLocalManager.Instance.StopWebServiceAsync(CancellationToken.None);
            }

            await _model.UnloadAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Foundry Local shutdown reported a problem; the process exit will release the runtime.");
        }
    }
}
