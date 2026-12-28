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
                // Keep SmartScreen enabled for security; trim only non-essential UI surfaces
                AdditionalBrowserArguments = "--disable-features=TranslateUI --autoplay-policy=user-gesture-required"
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

    public void InvalidateEnvironment()
    {
        _environment = null;
    }
}
