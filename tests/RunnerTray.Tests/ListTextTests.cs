using Xunit;

namespace RunnerTray.Tests;

/// <summary>The one-line list text in Settings (Mute workflows): every entry comes back the same.</summary>
public class ListTextTests
{
    [Fact]
    public void A_workflow_name_with_a_comma_survives_format_and_parse()
    {
        var muted = new List<string> { "api", "acme/web/Build, test", "web/Lint; format", "ops/Say \"hi\"" };
        var text = ListText.Format(muted);
        Assert.Equal("api, \"acme/web/Build, test\", \"web/Lint; format\", \"ops/Say \"\"hi\"\"\"", text);
        Assert.Equal(muted, ListText.Parse(text));
        Assert.Equal(muted, ListText.Parse(ListText.Format(ListText.Parse(text)))); // saving again changes nothing
    }

    [Theory]
    [InlineData("api, web/CI", new[] { "api", "web/CI" })]
    [InlineData("api;web/CI", new[] { "api", "web/CI" })]
    [InlineData(" api , , ", new[] { "api" })]
    [InlineData("acme/web/\"Build, test\"", new[] { "acme/web/Build, test" })]
    [InlineData("\"web/Build, test", new[] { "web/Build, test" })]
    [InlineData("", new string[0])]
    public void Typed_text_is_read_like_the_user_means(string text, string[] expected) =>
        Assert.Equal(expected, ListText.Parse(text));

    [Fact]
    public void Plain_names_are_not_quoted() =>
        Assert.Equal("api, acme/web/CI", ListText.Format(new[] { "api", "acme/web/CI" }));
}
