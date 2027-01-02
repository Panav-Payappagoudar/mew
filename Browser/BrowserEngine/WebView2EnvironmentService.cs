using System;
using System.Threading;
using System.Threading.Tasks;
using Browser.Core.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;

namespace Browser.BrowserEngine;

public sealed class WebView2EnvironmentService : IWebView2EnvironmentService
{
    private readonly AppPaths _paths;
    private readonly BrowserSettings _settings;
    private readonly ILogger<WebView2EnvironmentService> _logger;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private CoreWebView2Environment? _environment;

    public CoreWebView2Environment? CurrentEnvironment => _environment;

    public WebView2EnvironmentService(AppPaths paths, BrowserSettings settings, ILogger<WebView2EnvironmentService> logger)
    {
        _paths = paths;
        _settings = settings;
        _logger = logger;
    }

    public async Task<CoreWebView2Environment> GetOrCreateEnvironmentAsync(CancellationToken cancellationToken = default)
    {
        if (_environment is not null)
        {
            return _environment;
        }

        await _initLock.WaitAsync(cancellationToken);
        try
        {
            if (_environment is not null)
            {
                return _environment;
            }

            _paths.EnsureDirectoriesExist();

            var options = new CoreWebView2EnvironmentOptions
            {
                AllowSingleSignOnUsingOSPrimaryAccount = true,
                AreBrowserExtensionsEnabled = _settings.BrowserExtensionsEnabled,
                // Keep SmartScreen + Site Isolation enabled; pool same-site renderers, cap process sprawl, and disable unused background bloat
                AdditionalBrowserArguments =
                    "--disable-features=TranslateUI,OptimizationHints,MediaEngagementBypassAutoplayPolicies " +
                    "--autoplay-policy=user-gesture-required " +
                    "--disable-component-update " +
                    "--disable-domain-reliability " +
                    "--disable-sync " +
                    "--process-per-site " +
                    "--renderer-process-limit=4"
            };
            if (!string.IsNullOrWhiteSpace(_settings.PreferredLanguage))
            {
                options.Language = _settings.PreferredLanguage.Trim();
            }

            _logger.LogInformation("Initializing shared CoreWebView2Environment");
            _environment = await CoreWebView2Environment.CreateWithOptionsAsync(
                browserExecutableFolder: null,
                userDataFolder: _paths.WebView2UserDataDirectory,
                options: options);

            return _environment;
        }
        finally
        {
            _initLock.Release();
        }
    }

    public void InvalidateEnvironment()
    {
        _environment = null;
    }
}
