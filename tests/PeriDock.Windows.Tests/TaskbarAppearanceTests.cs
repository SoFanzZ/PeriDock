using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using PeriDock.Application;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    [Fact]
    public void AppearanceChangesCommitImmediatelyWithoutSavingPendingPositionOrDensity()
    {
        var editor = new TaskbarEditor();
        List<TaskbarPreferences> commits = [];
        var preview = new TaskbarPreferences();
        editor.Committed += commits.Add;
        editor.Preview += (value, _) => preview = value;
        var initial = new TaskbarPreferences(Position: 530, Density: TaskbarDensity.Regular);
        editor.Load(initial);
        Assert.Empty(commits);
        editor.Begin.Execute(null);
        editor.Position = 128;
        editor.Density = (int)TaskbarDensity.Compact;
        editor.RingStyle = true;
        editor.ShowPercentage = false;
        editor.RingStyle = true;
        editor.BarStyle = false;
        var ring = initial with { Style = TaskbarStyle.Ring };
        var iconsOnly = ring with { ShowPercentage = false };
        Assert.Equal([ring, iconsOnly], commits);
        Assert.True(editor.Editing);
        Assert.Equal(iconsOnly with { Position = 128, Density = TaskbarDensity.Compact }, preview);
        editor.Reset.Execute(null);
        Assert.Equal(new TaskbarPreferences(Style: TaskbarStyle.Ring, ShowPercentage: false), preview);
        editor.Cancel.Execute(null);
        Assert.Equal(iconsOnly, preview);
        Assert.True(editor.Locked);
        editor.Begin.Execute(null);
        editor.Position = 250;
        editor.BarStyle = true;
        Assert.Equal(initial with { ShowPercentage = false }, commits[^1]);
        editor.Save.Execute(null);
        Assert.Equal(initial with { Position = 250, ShowPercentage = false }, commits[^1]);
        Assert.Equal(preview, commits[^1]);
    }

    // Exercise the real bindings on the panel tests' WPF dispatcher.
    private static void CheckTaskbarAppearance(SettingsView settings, PanelViewModel vm)
    {
        List<TaskbarPreferences> changes = [];
        var editor = vm.TaskbarEditor;
        editor.Committed += changes.Add;
        try
        {
            Assert.True(settings.TaskbarBarStyle.IsChecked);
            Assert.False(settings.TaskbarRingStyle.IsChecked);
            Assert.True(settings.TaskbarPercentage.IsChecked);
            var ring = (ISelectionItemProvider)new RadioButtonAutomationPeer(settings.TaskbarRingStyle);
            var bar = (ISelectionItemProvider)new RadioButtonAutomationPeer(settings.TaskbarBarStyle);
            var digits = (IToggleProvider)new CheckBoxAutomationPeer(settings.TaskbarPercentage);
            ring.Select();
            Assert.True(settings.TaskbarRingStyle.IsChecked);
            Assert.False(settings.TaskbarBarStyle.IsChecked);
            digits.Toggle();
            bar.Select();
            digits.Toggle();
            Assert.True(editor.Locked);
            Assert.Equal([
                new TaskbarPreferences(Style: TaskbarStyle.Ring),
                new TaskbarPreferences(Style: TaskbarStyle.Ring, ShowPercentage: false),
                new TaskbarPreferences(ShowPercentage: false),
                new TaskbarPreferences()
            ], changes);
        }
        finally { editor.Committed -= changes.Add; }
    }
}
