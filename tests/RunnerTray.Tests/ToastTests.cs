using Microsoft.Win32;
using Xunit;

namespace RunnerTray.Tests;

public class ToastCommandTests
{
    [Theory]
    [InlineData(ToastAction.Open, "https://github.com/acme/api/actions/runs/1", 0L, null)]
    [InlineData(ToastAction.Open, null, 0L, null)]
    [InlineData(ToastAction.OpenLogs, "https://github.com/acme/api/actions/runs/42?a=1&b=2", 42L, null)]
    [InlineData(ToastAction.Mute, null, 0L, "acme/api/Build; test = all")]
    public void Commands_survive_the_trip_through_Windows(ToastAction action, string? url, long runId, string? mute)
    {
        var command = new ToastCommand(action, url, runId, mute);
        Assert.Equal(command, ToastCommand.Parse(command.Format()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("action=delete;url=https%3A%2F%2Fgithub.com")]
    [InlineData("action=mute")]
    public void Unknown_text_is_ignored(string? text) => Assert.Null(ToastCommand.Parse(text));

    [Theory]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("http://example.com")]
    [InlineData("not a url")]
    public void Only_https_pages_are_opened(string url)
    {
        var command = ToastCommand.Parse($"action=open;url={Uri.EscapeDataString(url)}");
        Assert.NotNull(command);
        Assert.Null(command.Url);
    }
}

public sealed class ToastRegistrationTests : IDisposable
{
    private readonly string _base = $@"Software\RunnerTray-Tests\{Guid.NewGuid():N}";
    private readonly string _apps = Path.Combine(Path.GetTempPath(), $"runnertray-toasts-{Guid.NewGuid():N}");
    private readonly ToastRegistration _registration;

    public ToastRegistrationTests()
    {
        _registration = new ToastRegistration(Registry.CurrentUser, _base, _apps);
    }

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_base, throwOnMissingSubKey: false);
        if (Directory.Exists(_apps)) Directory.Delete(_apps, recursive: true);
    }

    private void Add(string aumid, string clsid, string command)
    {
        using (var id = Registry.CurrentUser.CreateSubKey($@"{_base}\AppUserModelId\{aumid}"))
        {
            id.SetValue("DisplayName", "RunnerTray");
            id.SetValue("CustomActivator", clsid);
        }

        using (var server = Registry.CurrentUser.CreateSubKey($@"{_base}\CLSID\{clsid}\LocalServer32"))
        {
            server.SetValue(null, command);
        }

        Directory.CreateDirectory(Path.Combine(_apps, ToastRegistration.FolderName(aumid)));
    }

    [Theory]
    [InlineData(@"""C:\Users\a\AppData\Local\RunnerTray\current\RunnerTray.exe"" -ToastActivated", true)]
    [InlineData(@"""c:\users\A\appdata\local\runnertray\current\RunnerTray.exe"" -ToastActivated", true)]
    [InlineData(@"C:\Users\a\AppData\Local\RunnerTray\RunnerTray.exe -ToastActivated", true)]
    [InlineData(@"""C:\Users\a\AppData\Local\RunnerTray\current\RunnerTray.exe""", false)]
    [InlineData(@"""C:\Users\a\AppData\Local\RunnerTray-other\RunnerTray.exe"" -ToastActivated", false)]
    [InlineData(@"""C:\Program Files\Other\Other.exe"" -ToastActivated", false)]
    [InlineData(null, false)]
    public void Recognises_its_own_click_handler(string? command, bool ours) =>
        Assert.Equal(ours, ToastRegistration.IsOurs(command, @"C:\Users\a\AppData\Local\RunnerTray\"));

    [Fact]
    public void Folder_names_follow_the_library()
    {
        Assert.Equal("RunnerTray.App", ToastRegistration.FolderName("RunnerTray.App"));
        Assert.Equal("612F6200-0000-0000-0000-000000000000", ToastRegistration.FolderName("a/b"));
        Assert.Matches("^[0-9A-F]{8}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{12}$", ToastRegistration.FolderName("C:/Users/a/AppData/Local/RunnerTray/current/RunnerTray.exe"));
    }

    [Fact]
    public void Remove_deletes_only_this_apps_registrations()
    {
        const string app = @"C:\Users\a\AppData\Local\RunnerTray";
        Add("C:/Users/a/AppData/Local/RunnerTray/current/RunnerTray.exe", "{11111111-0000-0000-0000-000000000000}", $"\"{app}\\current\\RunnerTray.exe\" -ToastActivated");
        Add("velopack.RunnerTray", "{22222222-0000-0000-0000-000000000000}", $"\"{app}\\current\\RunnerTray.exe\" -ToastActivated");
        Add("Other.App", "{33333333-0000-0000-0000-000000000000}", "\"C:\\Program Files\\Other\\Other.exe\" -ToastActivated");

        Assert.Equal(2, _registration.Find(app).Count);
        Assert.Equal(2, _registration.Remove(app));

        Assert.Empty(_registration.Find(app));
        using var ids = Registry.CurrentUser.OpenSubKey($@"{_base}\AppUserModelId")!;
        Assert.Equal(new[] { "Other.App" }, ids.GetSubKeyNames());
        using var clsids = Registry.CurrentUser.OpenSubKey($@"{_base}\CLSID")!;
        Assert.Equal(new[] { "{33333333-0000-0000-0000-000000000000}" }, clsids.GetSubKeyNames());
        Assert.Equal(new[] { "Other.App" }, Directory.GetDirectories(_apps).Select(Path.GetFileName));
    }

    [Fact]
    public void Remove_without_registrations_does_nothing() => Assert.Equal(0, _registration.Remove(@"C:\nowhere"));
}
