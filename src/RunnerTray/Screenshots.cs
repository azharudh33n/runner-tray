using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace RunnerTray;

/// <summary>
/// Renders images of the popup:
///   RunnerTray.exe --screenshot docs          README images from made-up demo data
///   RunnerTray.exe --screenshot out --live    popup.png from your real data (to check your settings)
///   RunnerTray.exe --screenshot docs --lang de   only popup-de.png and settings-de.png, in that language
/// </summary>
internal static class Screenshots
{
    public static void RenderAll(string folder, bool live = false)
    {
        Directory.CreateDirectory(folder);
        _assets = Path.GetFullPath(Path.Combine(folder, "..", "assets"));
        using var services = live ? Services.Create(AppConfig.Load()) : null;
        IDataSource source = services?.First is { } first ? first.Source : new DemoSource();
        var snapshot = Task.Run(() => source.FetchAsync(CancellationToken.None)).GetAwaiter().GetResult();
        var local = Task.Run(() => source.FetchLocalAsync(CancellationToken.None)).GetAwaiter().GetResult();

        if (!live && Lang.Setting is not ("en" or Lang.System))
        {
            // One language: the panel and Settings, to check a translation (docs/popup-de.png in the README).
            RenderPopup(snapshot, local, ThemeModes.Dark, Path.Combine(folder, $"popup-{Lang.Setting}.png")).Dispose();
            using var translated = new SettingsForm(new AppConfig { Accounts = DemoSource.Accounts(), Language = Lang.Setting }, _ => Strings.AccountStateDemo, StartupState.On, true);
            SaveWindow(translated, Path.Combine(folder, $"settings-{Lang.Setting}.png"));
            SaveWelcome(Path.Combine(folder, $"welcome-{Lang.Setting}.png"));
            return;
        }

        using var panel = RenderPopup(snapshot, local, ThemeModes.Dark, Path.Combine(folder, "popup.png"));
        if (live)
        {
            return;
        }

        // The same panel in the light theme, grouped by repository.
        RenderPopup(snapshot, local, ThemeModes.Light, Path.Combine(folder, "popup-light.png"), RunGroupings.Repository).Dispose();

        // Two accounts, a personal one on github.com and a work one on a GitHub Enterprise Server: one section each.
        var accounts = DemoSource.Accounts();
        var work = Task.Run(() => new DemoSource(enterprise: true).FetchAsync(CancellationToken.None)).GetAwaiter().GetResult();
        RenderPopup(snapshot, local, ThemeModes.Dark, Path.Combine(folder, "popup-accounts.png"), sections: new[]
        {
            new PanelSection(accounts[0], snapshot, null),
            new PanelSection(accounts[1], work, null),
        }).Dispose();

        using var hero = Hero(panel);
        hero.Save(Path.Combine(folder, "hero.png"), ImageFormat.Png);

        // docs/social.png (the share card) is made by tools/render-og.ps1 from tools/og/og.html.

        using var states = States();
        states.Save(Path.Combine(folder, "tray-states.png"), ImageFormat.Png);

        using var toast = Toast();
        toast.Save(Path.Combine(folder, "notification.png"), ImageFormat.Png);

        using (var signIn = new SignInForm(
            _ => Task.FromResult(new DeviceCode("demo", "WDJB-MJHT", "https://github.com/login/device", TimeSpan.FromMinutes(15), TimeSpan.FromSeconds(5))),
            (_, ct) => Task.Delay(Timeout.Infinite, ct).ContinueWith<TokenSet>(_ => throw new OperationCanceledException(), TaskScheduler.Default)))
        {
            SaveWindow(signIn, Path.Combine(folder, "sign-in.png"));
        }

        SaveWelcome(Path.Combine(folder, "welcome.png"));

        using (var settings = new SettingsForm(new AppConfig { Accounts = DemoSource.Accounts() }, _ => Lang.Format(Strings.AccountStateSignedInAs, "octo-dev", "GitHub"), StartupState.On, true))
        {
            SaveWindow(settings, Path.Combine(folder, "settings.png"));
        }
    }

    /// <summary>Renders the panel with a theme, saves it with rounded corners and returns the square image.</summary>
    private static Bitmap RenderPopup(
        Snapshot snapshot, IReadOnlyList<LocalJob> local, string theme, string path, string groupBy = RunGroupings.None, IReadOnlyList<PanelSection>? sections = null)
    {
        using var popup = new PopupForm { AutoHide = false, Opacity = 0, Location = new Point(-4000, -4000) };
        popup.ApplyAppearance(theme, groupBy, compactRows: false);
        popup.Show();
        if (sections is null) popup.ShowSnapshot(snapshot);
        else popup.ShowAccounts(sections);
        popup.ShowLocal(local);
        popup.PerformLayout();
        Application.DoEvents();

        var panel = new Bitmap(popup.Width, popup.Height);
        popup.DrawToBitmap(panel, new Rectangle(Point.Empty, popup.Size));
        using var rounded = RoundCorners(panel, 10);
        rounded.Save(path, ImageFormat.Png);
        popup.Close();
        Theme.Use(ThemeModes.Dark); // the other images are dark
        return panel;
    }

    /// <summary>The popup above a mock Windows desktop and taskbar, with a notification.</summary>
    private static Bitmap Hero(Bitmap panel)
    {
        const int w = 1280, h = 800, taskbar = 48;
        var bmp = new Bitmap(w, h);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        // Desktop wallpaper: deep blue gradient with two soft glows.
        using (var bg = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(20, 30, 52), Color.FromArgb(10, 14, 26), 55f))
        {
            g.FillRectangle(bg, 0, 0, w, h);
        }

        Glow(g, new RectangleF(-200, -260, 900, 700), Color.FromArgb(40, 242, 107, 58));
        Glow(g, new RectangleF(520, 300, 700, 600), Color.FromArgb(26, 88, 166, 255));

        // Taskbar with tray icon and clock.
        using (var tb = new SolidBrush(Color.FromArgb(240, 22, 25, 31))) g.FillRectangle(tb, 0, h - taskbar, w, taskbar);
        using var clockFont = new Font("Segoe UI", 9f);
        TextRenderer.DrawText(g, "12:45\n13-11-2026", clockFont, new Rectangle(w - 104, h - taskbar, 96, taskbar), Color.White,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        using (var tray = Icons.Tray(TrayState.Busy, false, 24)) g.DrawImage(tray, w - 142, h - taskbar + 12, 24, 24);
        using (var hl = new Pen(Color.FromArgb(120, 255, 255, 255))) g.DrawLine(hl, w - 146, h - 6, w - 112, h - 6);

        // Popup with a soft shadow, right above the tray icon.
        var x = w - panel.Width - 24;
        var y = h - taskbar - panel.Height - 12;
        Shadow(g, new RectangleF(x, y, panel.Width, panel.Height), 10);
        using (var clip = Theme.Rounded(new RectangleF(x, y, panel.Width, panel.Height), 10))
        {
            g.SetClip(clip);
            g.DrawImage(panel, x, y);
            g.ResetClip();
            using var border = new Pen(Theme.Border);
            g.DrawPath(border, clip);
        }

        // Notification card, left of the popup.
        using (var toast = Toast())
        {
            var tx = x - toast.Width - 28;
            var ty = h - taskbar - toast.Height - 24;
            Shadow(g, new RectangleF(tx, ty, toast.Width, toast.Height), 8);
            g.DrawImage(toast, tx, ty);
        }

        // Title and feature list.
        using var mid = new Font("Segoe UI", 15f);
        using var small = new Font("Segoe UI", 11.5f);
        DrawLockup(g, 64, 64, 400);
        TextRenderer.DrawText(g, "GitHub Actions in your Windows tray", mid, new Point(70, 156), Color.FromArgb(201, 209, 217));
        var features = new (Glyph Glyph, Color Color, string Text)[]
        {
            (Glyph.Play, Theme.Blue, "Live jobs with timers"),
            (Glyph.Cross, Theme.Red, "Failure notifications"),
            (Glyph.Check, Theme.Green, "Self-hosted runner status"),
            (Glyph.Dots, Theme.Yellow, "Keyboard and screen reader ready"),
        };
        for (var i = 0; i < features.Length; i++)
        {
            var fy = 214 + i * 40;
            Badge.Draw(g, new RectangleF(72, fy + 3, 20, 20), features[i].Color, features[i].Glyph);
            TextRenderer.DrawText(g, features[i].Text, small, new Point(104, fy), Color.FromArgb(230, 237, 243));
        }

        return bmp;
    }

    /// <summary>A Windows-style notification for a failed run.</summary>
    private static Bitmap Toast()
    {
        const int w = 360, h = 104;
        var bmp = new Bitmap(w, h);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        using (var card = Theme.Rounded(new RectangleF(0, 0, w - 1, h - 1), 8))
        using (var fill = new SolidBrush(Color.FromArgb(32, 32, 36)))
        using (var edge = new Pen(Color.FromArgb(60, 60, 66)))
        {
            g.FillPath(fill, card);
            g.DrawPath(edge, card);
        }

        using var appFont = new Font("Segoe UI", 8.5f);
        using var titleFont = new Font("Segoe UI Semibold", 10.5f);
        using var bodyFont = new Font("Segoe UI", 9.5f);
        using (var icon = Icons.Tray(TrayState.Failing, false, 16)) g.DrawImage(icon, 14, 12); // the icon a failed run shows
        TextRenderer.DrawText(g, "RunnerTray", appFont, new Point(36, 11), Color.FromArgb(200, 200, 205));
        Badge.Draw(g, new RectangleF(16, 44, 34, 34), Theme.Red, Glyph.Cross);
        TextRenderer.DrawText(g, "atlas-mobile failed", titleFont, new Point(62, 40), Color.White);
        TextRenderer.DrawText(g, "Android release on release/3.2, by jlee", bodyFont, new Point(62, 64), Color.FromArgb(210, 210, 215));
        return bmp;
    }

    /// <summary>The five tray icon states with captions.</summary>
    private static Bitmap States()
    {
        var items = new[] { TrayState.Idle, TrayState.Busy, TrayState.Failing, TrayState.Error, TrayState.Unknown };
        const int cell = 170;
        var bmp = new Bitmap(cell * items.Length, 104);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Theme.Bg);
        for (var i = 0; i < items.Length; i++)
        {
            using var icon = Icons.Tray(items[i], false, 40);
            g.DrawImage(icon, i * cell + (cell - 40) / 2, 14);
            TextRenderer.DrawText(g, Icons.Words(items[i]), Theme.Body, new Rectangle(i * cell, 64, cell, 26), Theme.Fg,
                TextFormatFlags.HorizontalCenter);
        }

        return bmp;
    }

    private static Bitmap RoundCorners(Bitmap src, int radius)
    {
        var bmp = new Bitmap(src.Width, src.Height);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);
        using var path = Theme.Rounded(new RectangleF(0, 0, src.Width - 1, src.Height - 1), radius);
        using var brush = new TextureBrush(src);
        g.FillPath(brush, path);
        using var border = new Pen(Theme.Border);
        g.DrawPath(border, path);
        return bmp;
    }

    private static void Glow(Graphics g, RectangleF r, Color c)
    {
        using var path = new GraphicsPath();
        path.AddEllipse(r);
        using var brush = new PathGradientBrush(path) { CenterColor = c, SurroundColors = new[] { Color.Transparent } };
        g.FillEllipse(brush, r);
    }

    private static void Shadow(Graphics g, RectangleF r, float radius)
    {
        for (var i = 14; i > 0; i--)
        {
            using var shadow = new SolidBrush(Color.FromArgb(7, 0, 0, 0));
            float grow = i;
            using var path = Theme.Rounded(new RectangleF(r.X - grow, r.Y - grow + 8f, r.Width + 2f * grow, r.Height + 2f * grow), radius + grow);
            g.FillPath(shadow, path);
        }
    }

    /// <summary>The welcome window of a new install (Start with Windows on), before the sign-in. For review on CI, not the README.</summary>
    private static void SaveWelcome(string path)
    {
        using var welcome = new WelcomeForm(new WelcomeOptions(
            _ => Task.FromResult(TokenKind.None), _ => false, _ => Task.FromException<OwnerList>(new OperationCanceledException()), StartupState.On, ""));
        SaveWindow(welcome, path);
    }

    /// <summary>Shows a window off screen, lets it finish loading, and saves an image of it.</summary>
    private static void SaveWindow(Form form, string path)
    {
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-4000, -4000);
        form.Show();
        for (var i = 0; i < 20; i++)
        {
            Application.DoEvents();
            Thread.Sleep(25);
        }

        using var bmp = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bmp, new Rectangle(Point.Empty, form.Size));
        bmp.Save(path, ImageFormat.Png);
        form.Close();
    }

    /// <summary>The reversed horizontal lockup (symbol and wordmark), drawn from assets/lockup-horizontal-reversed.png.</summary>
    private static string? _assets;

    private static void DrawLockup(Graphics g, int x, int y, int width)
    {
        var file = _assets is null ? null : Path.Combine(_assets, "lockup-horizontal-reversed.png");
        if (file is null || !File.Exists(file))
        {
            using var f = new Font("Segoe UI Semibold", width / 9f);
            TextRenderer.DrawText(g, "RunnerTray", f, new Point(x, y), Color.White);
            return;
        }

        using var img = Image.FromFile(file);
        g.DrawImage(img, x, y, width, width * img.Height / img.Width);
    }
}