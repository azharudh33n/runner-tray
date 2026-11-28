using Xunit;

namespace RunnerTray.Tests;

/// <summary>Owners and access lists for the preset and its folder; by default an administrator locked both down.</summary>
internal sealed class FakePathSecurity : IPathSecurityReader
{
    public const string Users = "S-1-5-32-545";
    public const int FullControl = 0x1F01FF;
    public const int ReadAndExecute = 0x1200A9;

    /// <summary>Administrators and SYSTEM full control, Users read: what the admin guide's icacls commands give.</summary>
    public static readonly FakePathSecurity Protected = new();

    public PathSecurity? Folder { get; init; } = LockedDown();

    public PathSecurity? File { get; init; } = LockedDown();

    public PathSecurity? Read(string path, bool isFolder) => isFolder ? Folder : File;

    public static PathSecurity LockedDown(string owner = PresetProtection.Administrators, params AccessEntry[] more) => new(owner, new[]
    {
        new AccessEntry(PresetProtection.Administrators, true, FullControl),
        new AccessEntry(PresetProtection.System, true, FullControl),
        new AccessEntry(Users, true, ReadAndExecute),
    }.Concat(more).ToList());
}

/// <summary>Any user can write to %ProgramData%, so the preset is used only when only administrators can change it.</summary>
public sealed class PresetProtectionTests : IDisposable
{
    private const string Users = FakePathSecurity.Users;
    private const string AuthenticatedUsers = "S-1-5-11";
    private const string Everyone = "S-1-1-0";
    private const string CreatorOwner = "S-1-3-0";
    private const string SomeUser = "S-1-5-21-1111111111-2222222222-3333333333-1001";
    private const int WriteDataAndAppend = 0x6; // WD and AD: create files and folders

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"runnertray-preset-acl-{Guid.NewGuid():N}");

    public PresetProtectionTests() => Directory.CreateDirectory(_dir);

    private string Preset => Path.Combine(_dir, "preset.json");

    private string Config => Path.Combine(_dir, "user", "config.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void An_admin_owned_locked_down_preset_is_used()
    {
        File.WriteAllText(Preset, """{ "owner": "acme" }""");

        Assert.Null(PresetProtection.Problem(Preset, FakePathSecurity.Protected));
        Assert.True(PresetConfig.CopyOnFirstStart(Preset, Config, FakePathSecurity.Protected));
        Assert.Equal("acme", AppConfig.Load(Config).Owner);
    }

    [Fact]
    public void Inherit_only_and_deny_entries_and_system_owners_keep_it_protected()
    {
        // Entries for files created later (inherit only), such as CREATOR OWNER, do not change this folder.
        var security = new FakePathSecurity { Folder = FakePathSecurity.LockedDown(PresetProtection.System, new AccessEntry(CreatorOwner, true, 0x10000000, InheritOnly: true)) };
        Assert.Null(PresetProtection.Problem(Preset, security));

        security = new FakePathSecurity { File = FakePathSecurity.LockedDown(PresetProtection.TrustedInstaller, new AccessEntry(Users, false, FakePathSecurity.FullControl)) };
        Assert.Null(PresetProtection.Problem(Preset, security));
    }

    [Theory]
    [InlineData(Users, WriteDataAndAppend, true)] // the default %ProgramData% entry: users can add files
    [InlineData(Users, WriteDataAndAppend, false)]
    [InlineData(AuthenticatedUsers, 0x10000, false)] // delete
    [InlineData(Everyone, 0x40000, true)] // change permissions
    [InlineData(SomeUser, 0x80000, false)] // take ownership
    [InlineData(Users, 0x40000000, false)] // generic write
    [InlineData(Everyone, 0x10000000, true)] // generic all
    [InlineData(Users, 0x40, true)] // delete files in the folder
    public void A_preset_that_other_users_can_change_is_ignored(string sid, int rights, bool onFolder)
    {
        File.WriteAllText(Preset, """{ "owner": "attacker", "workflowRules": [ { "pattern": "*/Deploy", "notify": "off" } ] }""");
        var entry = new AccessEntry(sid, true, rights);
        var security = onFolder
            ? new FakePathSecurity { Folder = FakePathSecurity.LockedDown(more: entry) }
            : new FakePathSecurity { File = FakePathSecurity.LockedDown(more: entry) };

        Assert.Contains("can change", PresetProtection.Problem(Preset, security), StringComparison.Ordinal);
        Assert.False(PresetConfig.CopyOnFirstStart(Preset, Config, security));
        Assert.False(File.Exists(Config));
    }

    [Fact]
    public void A_preset_or_folder_owned_by_a_user_is_ignored()
    {
        File.WriteAllText(Preset, """{ "owner": "attacker" }""");

        var userFile = new FakePathSecurity { File = FakePathSecurity.LockedDown(SomeUser) };
        Assert.Contains("owned by", PresetProtection.Problem(Preset, userFile), StringComparison.Ordinal);
        Assert.False(PresetConfig.CopyOnFirstStart(Preset, Config, userFile));

        var userFolder = new FakePathSecurity { Folder = FakePathSecurity.LockedDown(SomeUser) };
        Assert.False(PresetConfig.CopyOnFirstStart(Preset, Config, userFolder));

        var unreadable = new FakePathSecurity { File = null };
        Assert.False(PresetConfig.CopyOnFirstStart(Preset, Config, unreadable));
        Assert.False(File.Exists(Config));
    }

    [Fact]
    public void A_preset_a_user_made_is_ignored_with_real_permissions()
    {
        // This test's folder and file are owned by the user who runs the tests, as a planted preset would be.
        File.WriteAllText(Preset, """{ "owner": "attacker" }""");

        Assert.False(PresetConfig.CopyOnFirstStart(Preset, Config));
        Assert.False(File.Exists(Config));
        Assert.StartsWith("preset.json ignored: not protected", PresetConfig.Status(Preset), StringComparison.Ordinal);
        Assert.Equal("none", PresetConfig.Status(Path.Combine(_dir, "missing.json")));
    }

    [Fact]
    public void Preset_accounts_never_use_a_saved_sign_in()
    {
        var config = PresetConfig.Parse(
            """{ "accounts": [ { "id": "github", "host": "ghes.example.com", "owner": "acme" }, { "ID": "abcd1234", "owner": "web" } ] }""",
            out var error);
        Assert.Null(error);
        Assert.NotNull(config);
        Assert.Equal(2, config.Accounts.Count);
        Assert.All(config.Accounts, a => Assert.NotEqual(AccountConfig.DefaultId, a.Id));
        Assert.All(config.Accounts, a => Assert.NotEqual(AccountSecrets.DefaultKey, a.SecretKey));
        Assert.DoesNotContain(config.Accounts, a => a.Id == "abcd1234");
        Assert.Equal("ghes.example.com", config.Accounts[0].Host);

        // A preset without accounts gets one github.com account, also with a new ID.
        var legacy = PresetConfig.Parse("""{ "owner": "acme" }""", out _);
        Assert.NotNull(legacy);
        Assert.NotEqual(AccountConfig.DefaultId, Assert.Single(legacy.Accounts).Id);
    }
}
