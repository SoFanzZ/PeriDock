using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.ExceptionServices;
using PeriDock.Application;
using PeriDock.Desktop;
using PeriDock.Desktop.Shell;
using Forms = System.Windows.Forms;

namespace PeriDock.Windows.Tests;

public sealed class TrayMenuTests
{
    [Fact]
    public void MenuUsesCurrentThemeHonorsPauseAndRetainsNativeCommands()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { CheckMenu(); }
            catch (Exception ex) { failure = ex; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static void CheckMenu()
    {
        var commands = new List<string>();
        bool ready = true;
        using var menu = new TrayMenu(ThemePalette.All[0], commands.Add, () => ready);
        var entries = menu.Items.OfType<Forms.ToolStripMenuItem>().ToArray();
        var refresh = Assert.Single(entries, x => x.Name == "refresh");
        var pause = Assert.Single(entries, x => x.Name == "pause-all");
        foreach (var theme in ThemePalette.All)
        {
            bool paused = theme.Id == ColorTheme.Graphite;
            menu.UpdateState(theme, paused);
            menu.Prepare(false);
            var renderer = Assert.IsType<TrayMenuRenderer>(menu.Renderer);
            Assert.Same(theme, renderer.Theme);
            Assert.Equal(paused, renderer.Paused);
            Assert.Equal(!paused, refresh.Enabled);
            Assert.Equal(paused ? "恢复全部监控" : "暂停全部监控", pause.Text);
            menu.Prepare(false);
            Assert.Same(renderer, menu.Renderer);
            menu.Size = menu.GetPreferredSize(Size.Empty);
            menu.PerformLayout();
            Assert.All(entries, item => Assert.True(item.Height >= item.Font.Height + 6));
            Assert.False(menu.Visible);
            if (Environment.GetEnvironmentVariable("PERIDOCK_TEST_RENDER") is { Length: > 0 } dir)
            {
                Directory.CreateDirectory(dir);
                pause.Select();
                using var image = new Bitmap(menu.Width, menu.Height);
                menu.DrawToBitmap(image, new Rectangle(Point.Empty, menu.Size));
                image.Save(Path.Combine(dir, $"simulated-menu-{theme.Id}.png"), ImageFormat.Png);
            }
        }
        menu.UpdateState(ThemePalette.All[0], false);
        ready = false;
        menu.Prepare(true);
        Assert.Equal(Forms.ToolStripRenderMode.System, menu.RenderMode);
        Assert.False(menu.ShowImageMargin);
        Assert.False(refresh.Enabled);
        ready = true;
        menu.Prepare(false);
        Assert.True(refresh.Enabled);
        Assert.True(menu.ShowImageMargin);
        foreach (var entry in entries) entry.PerformClick();
        Assert.Equal(["open", "all", "settings", "refresh", "pause-all", "exit"], commands);
    }
}
