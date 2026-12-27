using System.Windows.Input;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    private static void CheckNavigationKeys()
    {
        var vm = new PanelViewModel();
        vm.Working(false);
        vm.Display(Fixture(), Now, false);
        var window = new MainWindow(vm) { AllowClose = true };
        var actions = new List<string>();
        vm.Requested += (action, _) => actions.Add(action);
        bool Press(Key key, ModifierKeys modifiers = ModifierKeys.None) => window.TryHandleShortcut(modifiers, key);
        bool PressMouse(MouseButton button)
        {
            var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, button)
            {
                RoutedEvent = Mouse.MouseDownEvent
            };
            window.RaiseEvent(args);
            return args.Handled;
        }
        try
        {
            Assert.False(Press(Key.Left, ModifierKeys.Alt));
            Assert.False(PressMouse(MouseButton.XButton1));
            Assert.True(Press(Key.F1));
            Assert.True(Press(Key.R, ModifierKeys.Control));
            Assert.True(Press(Key.T, ModifierKeys.Control));
            vm.Working(true);
            Assert.False(Press(Key.R, ModifierKeys.Control));
            vm.Working(false);
            vm.SetPaused(true);
            Assert.False(Press(Key.R, ModifierKeys.Control));
            vm.SetPaused(false);
            Assert.Equal(["guide", "refresh", "taskbar-settings"], actions); // no browser or hardware access

            vm.Navigate(manage: true);
            Assert.True(vm.BeginSearch());
            vm.SearchText = "键盘";
            var row = Assert.Single(vm.Rows);
            vm.BeginRename.Execute(row.Id);
            Assert.NotNull(vm.Renaming);
            Assert.True(PressMouse(MouseButton.XButton1));
            Assert.NotNull(vm.Renaming);
            Assert.False(vm.OpenTaskbarSettings());
            Assert.NotNull(vm.Renaming);
            Assert.True(Press(Key.Escape));
            Assert.Null(vm.Renaming);
            vm.Open(row.Id);
            vm.Alias = "草稿";
            Assert.False(vm.OpenTaskbarSettings());
            Assert.False(vm.SettingsOpen);
            Assert.True(Press(Key.BrowserBack));
            Assert.True(vm.Details && vm.HasDraft);
            Assert.True(PressMouse(MouseButton.XButton1));
            Assert.Equal("草稿", vm.Alias);
            vm.Alias = row.Card.Options.Alias ?? "";
            Assert.False(PressMouse(MouseButton.XButton2));
            Assert.True(vm.Details);
            Assert.True(PressMouse(MouseButton.XButton1));
            Assert.True(vm.Home && vm.Manage && vm.Searching);
            Assert.Equal("键盘", vm.SearchText);
            Assert.True(Press(Key.Left, ModifierKeys.Alt));
            Assert.False(vm.Searching);
            Assert.True(Press(Key.BrowserBack));
            Assert.False(vm.Manage);

            vm.Navigate(settings: true);
            var editor = vm.TaskbarEditor;
            int original = editor.Position;
            var saved = new List<int>();
            editor.Committed += placement => saved.Add(placement.Position);
            editor.Begin.Execute(null);
            editor.Position = 76;
            Assert.True(Press(Key.Escape));
            Assert.True(editor.Locked && vm.SettingsOpen);
            Assert.Empty(saved);
            Assert.Equal(original, editor.Position);
            editor.Begin.Execute(null);
            editor.Position = 223;
            Assert.True(Press(Key.S, ModifierKeys.Control));
            Assert.True(editor.Locked && vm.SettingsOpen);
            Assert.Equal(223, Assert.Single(saved));
            Assert.False(Press(Key.S, ModifierKeys.Control));
            vm.DefaultLow = "34";
            Assert.True(Press(Key.S, ModifierKeys.Control));
            Assert.Equal("apply-reminders", actions[^1]);
            Assert.True(Press(Key.BrowserBack));
            Assert.True(vm.Home);
            vm.Navigate(settings: true);
            Assert.Equal("34", vm.DefaultLow);
            vm.DiscardTemplate.Execute(null);
            Assert.False(vm.TemplatePending);
        }
        finally { window.Close(); }
    }
}
