using Microsoft.Win32;
using Xunit;

namespace RunnerTray.Tests;

/// <summary>Start with Windows, against a temporary key HKCU\Software\RunnerTray-Tests-{guid} (never the real Run key).</summary>
public sealed class StartupEntryTests : IDisposable
{
    private const string AppPath = @"C:\Users\me\AppData\Local\RunnerTray\RunnerTray.exe";

    private readonly string _base = $@"Software\RunnerTray-Tests-{Guid.NewGuid():N}";
    private readonly StartupEntry _entry;

    public StartupEntryTests()
    {
        _entry = new StartupEntry(Registry.CurrentUser, RunPath, ApprovedPath);
    }

    private string RunPath => _base + @"\Run";

    private string ApprovedPath => _base + @"\StartupApproved\Run";

    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_base, throwOnMissingSubKey: false);

    private void MarkInTaskManager(byte firstByte)
    {
        using var key = Registry.CurrentUser.CreateSubKey(ApprovedPath);
        key.SetValue(StartupEntry.DefaultValueName, new byte[] { firstByte, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
    }

    private object? ApprovedValue()
    {
        using var key = Registry.CurrentUser.OpenSubKey(ApprovedPath);
        return key?.GetValue(StartupEntry.DefaultValueName);
    }

    [Fact]
    public void Off_when_there_is_no_entry_and_no_key()
    {
        Assert.Equal(StartupState.Off, _entry.State);
        Assert.Null(_entry.Command);
    }

    [Fact]
    public void Turning_on_creates_a_missing_run_key_with_a_quoted_path()
    {
        Assert.True(_entry.Set(true, AppPath));
        Assert.Equal(StartupState.On, _entry.State);
        Assert.Equal($"\"{AppPath}\"", _entry.Command);
    }

    [Fact]
    public void Turning_off_removes_the_entry()
    {
        _entry.Set(true, AppPath);
        Assert.True(_entry.Set(false, AppPath));
        Assert.Equal(StartupState.Off, _entry.State);
    }

    [Theory]
    [InlineData(0x03)]
    [InlineData(0x07)]
    public void Turned_off_in_task_manager_is_not_on(byte flag)
    {
        _entry.Set(true, AppPath);
        MarkInTaskManager(flag);
        Assert.Equal(StartupState.DisabledInWindows, _entry.State);
        Assert.False(_entry.IsOn);
    }

    [Theory]
    [InlineData(0x02)]
    [InlineData(0x06)]
    public void Turned_on_in_task_manager_is_on(byte flag)
    {
        _entry.Set(true, AppPath);
        MarkInTaskManager(flag);
        Assert.Equal(StartupState.On, _entry.State);
    }

    [Fact]
    public void Turning_on_clears_the_task_manager_mark()
    {
        _entry.Set(true, AppPath);
        MarkInTaskManager(0x03);
        _entry.Set(true, AppPath);
        Assert.Equal(StartupState.On, _entry.State);
        Assert.Null(ApprovedValue());
    }

    [Fact]
    public void Remove_clears_both_values()
    {
        _entry.Set(true, AppPath);
        MarkInTaskManager(0x03);
        _entry.Remove();
        Assert.Equal(StartupState.Off, _entry.State);
        Assert.Null(ApprovedValue());
    }

    [Fact]
    public void Repair_points_an_old_entry_at_this_copy_and_keeps_the_task_manager_mark()
    {
        _entry.Set(true, @"D:\old\RunnerTray.exe");
        MarkInTaskManager(0x03);
        Assert.True(_entry.Repair(AppPath));
        Assert.Equal($"\"{AppPath}\"", _entry.Command);
        Assert.Equal(StartupState.DisabledInWindows, _entry.State);
    }

    [Fact]
    public void Repair_does_nothing_when_off_or_already_right()
    {
        Assert.False(_entry.Repair(AppPath));
        Assert.Equal(StartupState.Off, _entry.State);
        _entry.Set(true, AppPath);
        Assert.False(_entry.Repair(AppPath.ToUpperInvariant()));
    }

    [Fact]
    public void Repair_leaves_an_entry_for_another_copy_that_still_exists()
    {
        // A portable or development copy starts: the installed copy keeps Start with Windows.
        _entry.Set(true, AppPath);
        Assert.False(_entry.Repair(@"D:\portable\RunnerTray.exe", installRoot: null, fileExists: _ => true));
        Assert.Equal($"\"{AppPath}\"", _entry.Command);
    }

    [Fact]
    public void Repair_points_an_old_version_inside_this_install_at_the_launcher()
    {
        const string root = @"C:\Users\me\AppData\Local\RunnerTray";
        _entry.Set(true, root + @"\app-1.2.0\RunnerTray.exe");
        Assert.True(_entry.Repair(AppPath, root, fileExists: _ => true));
        Assert.Equal($"\"{AppPath}\"", _entry.Command);
    }

    [Fact]
    public void Repair_points_a_copy_that_is_gone_at_this_copy()
    {
        _entry.Set(true, @"D:\deleted\RunnerTray.exe");
        Assert.True(_entry.Repair(AppPath, installRoot: null, fileExists: _ => false));
        Assert.Equal($"\"{AppPath}\"", _entry.Command);
    }

    [Fact]
    public void Repair_does_not_treat_a_folder_with_the_same_start_as_this_install()
    {
        const string root = @"C:\Users\me\AppData\Local\RunnerTray";
        _entry.Set(true, @"C:\Users\me\AppData\Local\RunnerTray-dev\RunnerTray.exe");
        Assert.False(_entry.Repair(AppPath, root, fileExists: _ => true));
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData(@"""C:\a b\RunnerTray.exe"" --team-screen", @"C:\a b\RunnerTray.exe")]
    [InlineData(@"C:\RunnerTray.exe --team-screen", @"C:\RunnerTray.exe")]
    [InlineData(@"""C:\a b\RunnerTray.exe", @"C:\a b\RunnerTray.exe")]
    public void Program_of_a_run_command(string? command, string expected) =>
        Assert.Equal(expected, StartupEntry.Program(command));

    [Fact]
    public void Repair_and_turning_on_keep_arguments_the_user_added()
    {
        using (var key = Registry.CurrentUser.CreateSubKey(RunPath))
        {
            key.SetValue(StartupEntry.DefaultValueName, @"""D:\old\RunnerTray.exe"" --team-screen");
        }

        Assert.True(_entry.Repair(AppPath));
        Assert.Equal($"\"{AppPath}\" --team-screen", _entry.Command);
        Assert.False(_entry.Repair(AppPath));
        _entry.Set(true, AppPath);
        Assert.Equal($"\"{AppPath}\" --team-screen", _entry.Command);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData(@"""C:\a b\RunnerTray.exe""", "")]
    [InlineData(@"""C:\a b\RunnerTray.exe"" --team-screen", "--team-screen")]
    [InlineData(@"C:\RunnerTray.exe --team-screen", "")]
    public void Arguments_after_the_quoted_program(string? command, string expected) =>
        Assert.Equal(expected, StartupEntry.Arguments(command));

    [Theory]
    [InlineData(null, false)]
    [InlineData(new byte[0], false)]
    [InlineData(new byte[] { 2 }, false)]
    [InlineData(new byte[] { 3 }, true)]
    public void Task_manager_flag(byte[]? flags, bool off) => Assert.Equal(off, StartupEntry.IsTurnedOff(flags));
}
