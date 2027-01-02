using System;
using Browser.Core.AdBlocking;
using Browser.Core.Core;
using Microsoft.Web.WebView2.Core;
using Windows.Foundation;

namespace Browser.AdBlocking;

public sealed class WebResourceBlockerService
{
    private readonly FilterEngine _engine;
    private readonly BrowserSettings _settings;

    public WebResourceBlockerService(FilterEngine engine, BrowserSettings settings)
    {
        _engine = engine;
        _settings = settings;
    }

    public string GetCosmeticHideCss(string? documentUrl)
    {
        if (!_settings.AdBlockingEnabled || string.IsNullOrWhiteSpace(documentUrl))
        {
            return string.Empty;
        }

        if (!Uri.TryCreate(documentUrl, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https"))
        {
            return string.Empty;
        }

        return _engine.BuildCosmeticHideCssForHost(uri.Host);
    }

    public IDisposable AttachToWebView(
        CoreWebView2 core,
        Func<string?> currentDocumentUrlProvider,
        Action<string> onBlockedCallback)
    {
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Script);
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Image);
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.XmlHttpRequest);
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Fetch);
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Ping);
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Media);
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Other);

        string? cachedDocUrl = null;
        string? cachedDocHost = null;

        TypedEventHandler<CoreWebView2, CoreWebView2WebResourceRequestedEventArgs> handler = (sender, args) =>
        {
            if (!_settings.AdBlockingEnabled)
            {
                return;
            }

            if (!Uri.TryCreate(args.Request.Uri, UriKind.Absolute, out var reqUri))
            {
                return;
            }

            if (reqUri.Scheme is not ("http" or "https"))
            {
                return;
            }

            string? docHost;
            var docUrl = currentDocumentUrlProvider();
            if (string.Equals(docUrl, cachedDocUrl, StringComparison.Ordinal))
            {
                docHost = cachedDocHost;
            }
            else
            {
                docHost = Uri.TryCreate(docUrl, UriKind.Absolute, out var docUri) ? docUri.Host : null;
                cachedDocUrl = docUrl;
                cachedDocHost = docHost;
            }

            var ctx = new BlockCheckContext(
                args.Request.Uri,
                reqUri.Host,
                docHost,
                MapResourceContext(args.ResourceContext));

            var decision = _engine.Evaluate(ctx);
            if (decision.ShouldBlock)
            {
                args.Response = sender.Environment.CreateWebResourceResponse(
                    null,
                    403,
                    "Blocked",
                    "Content-Type: text/plain");
                onBlockedCallback(args.Request.Uri);
            }
        };

        core.WebResourceRequested += handler;
        return new DetachHandle(core, handler);
    }

    private sealed class DetachHandle(
        CoreWebView2 core,
        TypedEventHandler<CoreWebView2, CoreWebView2WebResourceRequestedEventArgs> handler) : IDisposable
    {
        public void Dispose()
        {
            try
            {
                core.WebResourceRequested -= handler;
            }
            catch
            {
            }
        }
    }

    private static BlockResourceType MapResourceContext(CoreWebView2WebResourceContext ctx) => ctx switch
    {
        CoreWebView2WebResourceContext.Script => BlockResourceType.Script,
        CoreWebView2WebResourceContext.Image => BlockResourceType.Image,
        CoreWebView2WebResourceContext.XmlHttpRequest or CoreWebView2WebResourceContext.Fetch => BlockResourceType.XhrOrFetch,
        CoreWebView2WebResourceContext.Ping => BlockResourceType.Ping,
        CoreWebView2WebResourceContext.Media => BlockResourceType.Media,
        _ => BlockResourceType.Other
    };
}
