namespace Jellyfin.Plugin.ForgeAudioSearch.Services;

/// <summary>
/// Runs at Jellyfin startup (after all plugin assemblies are loaded) and
/// registers this plugin's pages with Plugin Pages.
/// </summary>
public class PageRegistrationHostedService : IHostedService
{
    private readonly ILogger<Plugin> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PageRegistrationHostedService"/> class.
    /// </summary>
    /// <param name="logger">The logger.</param>
    public PageRegistrationHostedService(ILogger<Plugin> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        PluginPagesRegistrationService.TryRegisterPage(_logger);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        // Plugin Pages keeps pages in memory only; no unregister action needed
        // when the server (and both plugins) shut down together.
        return Task.CompletedTask;
    }
}
