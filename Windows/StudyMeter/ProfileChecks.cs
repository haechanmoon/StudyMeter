using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace StudyMeter;

// Runs only in --ui-check. Send actual WPF control events while pumping the
// dispatcher so the hover timer and the presentation clocks both advance.
internal sealed partial class Desk
{
    internal void CheckProfileMotion(string motionFolder)
    {
        if (!demo || !IsLoaded) throw new InvalidOperationException("Profile checks require the isolated preview window.");
        var limit = Stopwatch.StartNew();
        void Verify(bool ok, string name)
        {
            if (!ok) throw new InvalidOperationException("Tier profile: " + name);
        }
        void WaitFor(Func<bool> ready, string name, int ms = 1250)
        {
            var watch = Stopwatch.StartNew();
            var frame = new DispatcherFrame();
            var tick = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(9) };
            bool passed = false;
            tick.Tick += (_, _) =>
            {
                passed = ready();
                if (passed || watch.ElapsedMilliseconds >= ms || limit.ElapsedMilliseconds > 16500) frame.Continue = false;
            };
            tick.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { tick.Stop(); }
            Verify(passed, name);
        }
        void Wait(int ms)
        {
            var start = limit.ElapsedMilliseconds;
            WaitFor(() => limit.ElapsedMilliseconds - start >= ms, "dispatcher wait");
        }
        static void Hover(UIElement target, bool on) => target.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
        {
            RoutedEvent = on ? Mouse.MouseEnterEvent : Mouse.MouseLeaveEvent
        });

        var observations = new List<string> { "cycle,elapsed_ms,opacity,scale" };
        foreach (bool animate in new[] { true, false })
        {
            System.Windows.Controls.Primitives.Popup popup = null!;
            Func<bool> pinned = null!;
            var anchor = MakeProfile(animate, (p, check) => { popup = p; pinned = check; });
            anchor.Width = 175;
            anchor.HorizontalAlignment = HorizontalAlignment.Center;
            anchor.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(anchor, 1);
            shell.Children.Add(anchor);
            void Click() => anchor.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            UIElement Prepare()
            {
                Hover(anchor, true);
                // Run queued hover work without sleeping across the reveal deadline.
                Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
                Verify(!popup.IsOpen && popup.Child is { IsMeasureValid: true, IsArrangeValid: true },
                    "card laid out before reveal");
                return popup.Child!;
            }
            bool Between() => popup.IsOpen && popup.Child is { Opacity: > 0 and < 1, RenderTransform.Value.IsIdentity: true };
            bool Settled() => popup.IsOpen && popup.Child is { Opacity: 1, RenderTransform.Value.IsIdentity: true };
            try
            {
                UpdateLayout();
                WaitFor(() => anchor.IsLoaded, "anchor loaded");
                Hover(anchor, true);
                Verify(!popup.IsOpen, "hover must not flash open");
                Hover(anchor, false);
                Wait(235);
                Verify(!popup.IsOpen && popup.Child == null, "cancelled hover");
                if (animate)
                {
                    // Collect actual WPF presentation values, not a theoretical
                    // FPS estimate or a hidden window's display refresh rate.
                    for (int cycle = 1; cycle <= 5; cycle++)
                    {
                        var clock = Stopwatch.StartNew();
                        void Sample(object? sender, EventArgs e)
                        {
                            if (!popup.IsOpen || popup.Child is not { } c) return;
                            observations.Add(FormattableString.Invariant($"{cycle},{clock.Elapsed.TotalMilliseconds:0.00},{c.Opacity:0.0000},{c.RenderTransform.Value.M11:0.0000}"));
                        }
                        CompositionTarget.Rendering += Sample;
                        try
                        {
                            Hover(anchor, true);
                            WaitFor(Settled, "repeat open");
                            Verify(clock.ElapsedMilliseconds >= 170, "early reveal");
                            Hover(anchor, false);
                            WaitFor(() => !popup.IsOpen, "repeat dismissal");
                        }
                        finally { CompositionTarget.Rendering -= Sample; }
                    }
                    File.WriteAllLines(Path.Combine(motionFolder, "tier.csv"), observations);
                }
                Prepare();
                Hover(anchor, false);
                Verify(!popup.IsOpen && popup.Child == null, "cancelled preparation released");
                var panel = Prepare();
                WaitFor(() => popup.IsOpen, "hover shows panel");
                Verify(ReferenceEquals(panel, popup.Child), "reuse prepared card");
                if (animate)
                {
                    WaitFor(Between, "opening midpoint");
                    WaitFor(Settled, "opening endpoint");
                }
                else Verify(panel.Opacity == 1 && !panel.HasAnimatedProperties, "reduced motion");
                Hover(anchor, false);
                Hover(panel, true);
                Wait(190);
                Verify(popup.IsOpen && !pinned(), "crossing to panel");
                Hover(panel, false);
                if (animate)
                {
                    WaitFor(Between, "closing midpoint");
                    Hover(anchor, true);
                    WaitFor(Settled, "reverse fade");
                    Wait(140);
                    Verify(ReferenceEquals(panel, popup.Child), "stale close ignored");
                    Hover(anchor, false);
                }
                WaitFor(() => !popup.IsOpen, "hover dismiss");
                Click();
                Verify(popup.IsOpen && pinned(), "click pin");
                Hover(anchor, false);
                Wait(320);
                Verify(popup.IsOpen && pinned(), "pinned survives mouse exit");
                Click();
                Verify(!popup.IsOpen && !pinned(), "click unpin");
                var original = fixture;
                try
                {
                    var stale = Prepare();
                    fixture = Roster with { Name = ProfileName + "2" };
                    Click();
                    Verify(popup.IsOpen && pinned() && popup.Child != null && !ReferenceEquals(stale, popup.Child),
                        "click during hover uses updated profile");
                    Click();
                }
                finally { fixture = original; }
            }
            finally
            {
                if (pinned()) Click();
                popup.IsOpen = false;
                shell.Children.Remove(anchor);
            }
        }
        // Use the real collapsed and expanded controls, not the disposable
        // animation probes. No network, sensor, tray or history writes.
        bool previousRailHidden = railHidden;
        try
        {
            foreach (bool collapsed in new[] { true, false })
            {
                railHidden = collapsed;
                Draw(); UpdateLayout();
                if (profileHost?.Child is not Button anchor || anchor.Tag is not System.Windows.Controls.Primitives.Popup popup)
                    throw new InvalidOperationException("Missing profile anchor");
                WaitFor(() => anchor.IsLoaded, "profile loaded");
                Hover(anchor, true);
                WaitFor(() => popup.IsOpen, "visible profile opens on hover");
                var card = popup.Child;
                RefreshMeasurements(); UpdateLayout();
                Wait(60);
                Verify(ReferenceEquals(popup.Child, card) && popup.IsOpen, "hover retained through redraw");
                anchor.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Hover(anchor, false);
                Verify(popup.IsOpen && card != null, "profile opens");
                for (int n = 0; n < 3; n++)
                {
                    RefreshMeasurements(); UpdateLayout();
                    Wait(40);
                    Verify(anchor.IsLoaded && ReferenceEquals(profileHost?.Child, anchor)
                        && popup.IsOpen && ReferenceEquals(card, popup.Child), "profile retained through sample redraw");
                }
                anchor.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Verify(!popup.IsOpen, "profile dismisses after redraw");
            }
        }
        finally { railHidden = previousRailHidden; Draw(); UpdateLayout(); }
        Console.WriteLine("PASS WPF tier profile hover, enter/exit animation, reversal, pin and reduced motion");
    }
}
