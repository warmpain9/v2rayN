using System.Runtime.CompilerServices;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Animation;

namespace v2rayN.Common;

public static class SmoothScrollHelper
{
    private static bool _initialized;
    private static readonly ConditionalWeakTable<ScrollViewer, ScrollState> _states = new();

    private sealed class ScrollState
    {
        public double TargetOffset { get; set; }
        public bool IsAnimating { get; set; }
        public bool IsInternalScroll { get; set; }
        public bool ScrollChangedAttached { get; set; }
    }

    public static readonly DependencyProperty AnimatedVerticalOffsetProperty =
        DependencyProperty.RegisterAttached(
            "AnimatedVerticalOffset",
            typeof(double),
            typeof(SmoothScrollHelper),
            new PropertyMetadata(0.0, OnAnimatedVerticalOffsetChanged));

    public static void Initialize()
    {
        if (_initialized)
        {
            return;
        }
        _initialized = true;

        EventManager.RegisterClassHandler(
            typeof(ScrollViewer),
            UIElement.PreviewMouseWheelEvent,
            new MouseWheelEventHandler(OnPreviewMouseWheel),
            false);
    }

    private static void OnAnimatedVerticalOffsetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer sv)
        {
            return;
        }

        var state = _states.GetOrCreateValue(sv);
        state.IsInternalScroll = true;
        try
        {
            sv.ScrollToVerticalOffset((double)e.NewValue);
        }
        finally
        {
            state.IsInternalScroll = false;
        }
    }

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || e.Delta == 0 || sender is not ScrollViewer sv || sv.ScrollableHeight <= 0)
        {
            return;
        }

        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0)
        {
            return;
        }

        if (sv.TemplatedParent is TextBoxBase)
        {
            return;
        }

        if (sv.CanContentScroll)
        {
            if (sv.TemplatedParent is not DependencyObject parent
                || VirtualizingPanel.GetScrollUnit(parent) != ScrollUnit.Pixel)
            {
                return;
            }
        }

        var state = _states.GetOrCreateValue(sv);
        var step = (e.Delta / 120.0) * (SystemParameters.WheelScrollLines * 24.0);
        var startOffset = state.IsAnimating ? state.TargetOffset : sv.VerticalOffset;
        var targetOffset = Math.Clamp(startOffset - step, 0.0, sv.ScrollableHeight);

        if (Math.Abs(targetOffset - sv.VerticalOffset) < 0.5)
        {
            return;
        }

        e.Handled = true;
        state.TargetOffset = targetOffset;
        state.IsAnimating = true;

        if (!state.ScrollChangedAttached)
        {
            state.ScrollChangedAttached = true;
            sv.ScrollChanged += (_, args) =>
            {
                if (!state.IsInternalScroll && args.VerticalChange != 0 && state.IsAnimating)
                {
                    state.IsAnimating = false;
                    sv.BeginAnimation(AnimatedVerticalOffsetProperty, null);
                }
            };
        }

        var anim = new DoubleAnimation
        {
            From = sv.VerticalOffset,
            To = targetOffset,
            Duration = TimeSpan.FromMilliseconds(150),
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        };

        var refreshRate = DisplayRefreshRateHelper.GetWindowRefreshRate(Window.GetWindow(sv));
        Timeline.SetDesiredFrameRate(anim, refreshRate);

        anim.Completed += (_, _) => state.IsAnimating = false;
        sv.BeginAnimation(AnimatedVerticalOffsetProperty, anim, HandoffBehavior.SnapshotAndReplace);
    }
}
