using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace Browser.BrowserEngine;

public interface IWebView2EnvironmentService
{
    CoreWebView2Environment? CurrentEnvironment { get; }
    Task<CoreWebView2Environment> GetOrCreateEnvironmentAsync(CancellationToken cancellationToken = default);
    void InvalidateEnvironment();
}
