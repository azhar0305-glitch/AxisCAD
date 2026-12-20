using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace AxisCAD.Desktop;

/// <summary>
/// Makes a panel of buttons one Tab stop whose buttons are reached with the arrow keys, as in a Windows toolbar (D-056).
/// Right and Down go to the next button in reading order, Left and Up to the previous one, Home and End to the first and
/// last, wrapping round at the ends. Lists and text fields inside keep their own arrow keys.
/// </summary>
public static class ArrowNavigation
{
    public static readonly DependencyProperty IsGroupProperty = DependencyProperty.RegisterAttached(
        "IsGroup", typeof(bool), typeof(ArrowNavigation), new PropertyMetadata(false, OnIsGroupChanged));

    public static bool GetIsGroup(DependencyObject element) => (bool)element.GetValue(IsGroupProperty);

    public static void SetIsGroup(DependencyObject element, bool value) => element.SetValue(IsGroupProperty, value);

    /// <summary>The index an arrow key moves to among <paramref name="count"/> buttons, wrapping round; -1 when there are none.</summary>
    public static int Step(int current, int count, Key key)
    {
        if (count <= 0)
        {
            return -1;
        }

        return key switch
        {
            Key.Home => 0,
            Key.End => count - 1,
            Key.Right or Key.Down => current < 0 ? 0 : (current + 1) % count,
            Key.Left or Key.Up => current < 0 ? count - 1 : (current - 1 + count) % count,
            _ => current,
        };
    }

    private static void OnIsGroupChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element)
        {
            return;
        }

        element.PreviewKeyDown -= OnPreviewKeyDown;
        if ((bool)e.NewValue)
        {
            KeyboardNavigation.SetTabNavigation(element, KeyboardNavigationMode.Once);
            element.PreviewKeyDown += OnPreviewKeyDown;
        }
        else
        {
            element.ClearValue(KeyboardNavigation.TabNavigationProperty);
        }
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End)
            || Keyboard.Modifiers != ModifierKeys.None
            || sender is not DependencyObject group
            || Keyboard.FocusedElement is not ButtonBase focused
            || !IsInGroup(group, focused))
        {
            return;
        }

        var buttons = new List<ButtonBase>();
        Collect(group, buttons);
        var next = Step(buttons.IndexOf(focused), buttons.Count, e.Key);
        if (next >= 0 && buttons[next].Focus())
        {
            e.Handled = true;
        }
    }

    /// <summary>True when the button belongs to this group and not to a group nested inside it.</summary>
    private static bool IsInGroup(DependencyObject group, DependencyObject element)
    {
        for (var e = VisualTreeHelper.GetParent(element); e is not null; e = VisualTreeHelper.GetParent(e))
        {
            if (ReferenceEquals(e, group))
            {
                return true;
            }

            if (GetIsGroup(e))
            {
                return false;
            }
        }

        return false;
    }

    private static void Collect(DependencyObject root, List<ButtonBase> buttons)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ButtonBase { IsVisible: true, IsEnabled: true, Focusable: true } button)
            {
                buttons.Add(button);
            }
            else if (child is UIElement { IsVisible: false } || GetIsGroup(child))
            {
                continue;
            }
            else
            {
                Collect(child, buttons);
            }
        }
    }
}
