using DeskManager.App.Controls;

namespace DeskManager.App.Tests.Controls;

public sealed class SafeMarkdownPolicyTests
{
    [Theory]
    [InlineData("https://example.test/path", true)]
    [InlineData("http://example.test/path", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("file:///C:/private.txt", false)]
    [InlineData("/relative", false)]
    public void FR028_OnlyAbsoluteHttpLinksCanBeOpened(string value, bool expected)
    {
        Assert.Equal(expected, SafeMarkdownView.IsAllowedLink(value, out _));
    }
}
