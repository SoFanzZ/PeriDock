using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    // A correctly sized element can still have a broken binding. Check the active
    // controls after layout without tracing system-wide or logging the values.
    private static void CheckBindings(DependencyObject root, string scenario)
    {
        if (root is UIElement { Visibility: not Visibility.Visible }) return;
        var values = root.GetLocalValueEnumerator();
        while (values.MoveNext())
        {
            var entry = values.Current;
            if (entry.Value is not BindingExpressionBase { HasError: true } expression) continue;
            // The invalid-threshold scenario explicitly marks this active binding
            // invalid, verifies the error tip and then checks that correction clears it.
            if (scenario is "draft-error" or "short-draft-error" && root is FrameworkElement { Name: "CriticalEditor" } &&
                entry.Property == System.Windows.Controls.TextBox.TextProperty &&
                expression.Status == BindingStatus.Active) continue;
            string? path = (expression as BindingExpression)?.ParentBinding.Path?.Path;
            Assert.Fail($"{scenario}: {root.GetType().Name}.{entry.Property.Name} <- {path} ({expression.Status})");
        }
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int index = 0; index < count; index++)
            CheckBindings(VisualTreeHelper.GetChild(root, index), scenario);
    }
}
