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
    private readonly ILogger<WebView2EnvironmentService> _logger;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private CoreWebView2Environment? _environment;

    public CoreWebView2Environment? CurrentEnvironment => _environment;

    public WebView2EnvironmentService(AppPaths paths, ILogger<WebView2EnvironmentService> logger)
    {
        _paths = paths;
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
                // Keep Chromium resource footprint restrained: disable unused heavy features where safe
                AdditionalBrowserArguments = "--disable-features=msSmartScreenProtection,TranslateUI --autoplay-policy=user-gesture-required"
            };

            _logger.LogInformation("Initializing shared CoreWebView2Environment at {Path}", _paths.WebView2UserDataDirectory);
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
}
