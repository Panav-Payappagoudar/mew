namespace Browser.BrowserEngine;

public sealed record ErrorPageInfo(
    string FailedUrl,
    string ErrorCode,
    string Headline,
    string Detail);
