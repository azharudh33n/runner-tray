using System.Reflection;
using System.Xml.Linq;
using Xunit;

namespace RunnerTray.Tests;

/// <summary>The Group Policy template in packaging/policy matches the values RunnerTray reads.</summary>
public class PolicyTemplateTests
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions";

    private static string PolicyFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "RunnerTray.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "packaging", "policy");
    }

    private static XDocument Admx() => XDocument.Load(Path.Combine(PolicyFolder(), "RunnerTray.admx"));

    private static XDocument Adml() => XDocument.Load(Path.Combine(PolicyFolder(), "en-US", "RunnerTray.adml"));

    [Fact]
    public void Template_has_one_value_for_each_policy_RunnerTray_reads()
    {
        var expected = typeof(PolicySettings.Names).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (string)f.GetValue(null)!).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var admx = Admx();

        var valueNames = admx.Descendants(Ns + "policy")
            .SelectMany(p => new[] { (string?)p.Attribute("valueName") }
                .Concat(p.Descendants().Select(e => (string?)e.Attribute("valueName"))))
            .OfType<string>()
            .OrderBy(v => v, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(expected, valueNames);
        Assert.All(admx.Descendants(Ns + "policy"), p => Assert.Equal(@"Software\Policies\RunnerTray", (string?)p.Attribute("key")));
        Assert.All(admx.Descendants(Ns + "policy"), p => Assert.Equal("Both", (string?)p.Attribute("class")));
        Assert.Equal(RegistryPolicyStore.KeyPath, @"Software\Policies\RunnerTray");
    }

    [Fact]
    public void Every_text_and_presentation_the_template_uses_is_in_the_language_file()
    {
        var adml = Adml();
        var strings = adml.Descendants(Ns + "string").Select(s => (string)s.Attribute("id")!).ToHashSet(StringComparer.Ordinal);
        var presentations = adml.Descendants(Ns + "presentation").Select(s => (string)s.Attribute("id")!).ToHashSet(StringComparer.Ordinal);
        var refs = Admx().Descendants().SelectMany(e => e.Attributes()).Select(a => a.Value).ToList();

        var missingStrings = refs.Where(v => v.StartsWith("$(string.", StringComparison.Ordinal))
            .Select(v => v["$(string.".Length..^1]).Where(id => !strings.Contains(id)).ToList();
        var missingPresentations = refs.Where(v => v.StartsWith("$(presentation.", StringComparison.Ordinal))
            .Select(v => v["$(presentation.".Length..^1]).Where(id => !presentations.Contains(id)).ToList();

        Assert.Empty(missingStrings);
        Assert.Empty(missingPresentations);
    }

    [Fact]
    public void Update_channel_choices_are_the_channels_RunnerTray_knows()
    {
        var values = Admx().Descendants(Ns + "enum").Where(e => (string?)e.Attribute("valueName") == PolicySettings.Names.UpdateChannel)
            .Descendants(Ns + "string").Select(s => s.Value).ToList();

        Assert.Equal(new[] { UpdateChannels.Stable, UpdateChannels.Beta }, values);
    }
}
