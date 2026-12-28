using Browser.Core.Navigation;
using Xunit;

namespace Browser.Tests;

public class AddressInputParserTests
{
    private static readonly SearchEngineInfo Google = SearchEngineRegistry.GetById("google");

    [Fact]
    public void Parse_EmptyInput_ReturnsEmpty()
    {
        var result = AddressInputParser.Parse("   ", Google);
        Assert.Equal(ParsedInputKind.Empty, result.Kind);
    }

    [Fact]
    public void Parse_BareDomain_UpgradesToHttps()
    {
        var result = AddressInputParser.Parse("github.com/dotnet", Google, preferHttps: true);
        Assert.Equal(ParsedInputKind.DirectUrl, result.Kind);
        Assert.Equal("https://github.com/dotnet", result.TargetUri);
    }

    [Fact]
    public void Parse_LocalhostWithPort_UsesHttp()
    {
        var result = AddressInputParser.Parse("localhost:5173/dashboard", Google);
        Assert.Equal(ParsedInputKind.DirectUrl, result.Kind);
        Assert.Equal("http://localhost:5173/dashboard", result.TargetUri);
    }

    [Fact]
    public void Parse_SearchQueryWithSpaces_BuildsSearchEngineUrl()
    {
        var result = AddressInputParser.Parse("winui 3 webview2 memory", Google);
        Assert.Equal(ParsedInputKind.SearchQuery, result.Kind);
        Assert.Equal("https://www.google.com/search?q=winui%203%20webview2%20memory", result.TargetUri);
    }

    [Fact]
    public void Parse_SingleWordWithoutTld_DefaultsToSearch()
    {
        var result = AddressInputParser.Parse("weather", Google);
        Assert.Equal(ParsedInputKind.SearchQuery, result.Kind);
        Assert.Equal("https://www.google.com/search?q=weather", result.TargetUri);
    }

    [Fact]
    public void Parse_ExplicitHttpUrl_PreservesHttp()
    {
        var result = AddressInputParser.Parse("http://example.com/test", Google);
        Assert.Equal(ParsedInputKind.DirectUrl, result.Kind);
        Assert.Equal("http://example.com/test", result.TargetUri);
    }

    [Fact]
    public void Parse_InternalMewUri_ReturnsInternal()
    {
        var result = AddressInputParser.Parse("mew://newtab", Google);
        Assert.Equal(ParsedInputKind.InternalUri, result.Kind);
        Assert.Equal("mew://newtab", result.TargetUri);
    }

    [Fact]
    public void SearchEngineRegistry_RejectsUnsafeCustomSearchSchemes()
    {
        var fallback = SearchEngineRegistry.GetById("custom", "javascript:{query}");
        Assert.Equal("google", fallback.Id);

        var valid = SearchEngineRegistry.GetById("custom", "https://example.org/search?q={query}");
        Assert.Equal("custom", valid.Id);
    }

    [Fact]
    public void Parse_QuestionMarkPrefix_ForcesSearchEvenForDomainLikeText()
    {
        var result = AddressInputParser.Parse("? node.js", Google);
        Assert.Equal(ParsedInputKind.SearchQuery, result.Kind);
        Assert.Equal("https://www.google.com/search?q=node.js", result.TargetUri);
    }
}
