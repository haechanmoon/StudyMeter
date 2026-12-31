using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using static StudyMeter.UI;

namespace StudyMeter;

internal sealed partial class Desk
{
    // Only the disposable --ui-check window. Use real views and animation
    // clocks without sleeping or changing the system's motion preferences.
    void CheckCharts(Action<string>? capture = null)
    {
        if (!demo || !IsLoaded || cloud != null || sensors != null)
            throw new InvalidOperationException("Chart checks require the isolated preview window.");
        static void Check(bool condition, string step)
        {
            if (!condition) throw new InvalidOperationException("Charts: " + step);
        }
        static IEnumerable<T> All<T>(DependencyObject view) where T : DependencyObject
        {
            if (view is T match) yield return match;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(view); i++)
                foreach (var child in All<T>(VisualTreeHelper.GetChild(view, i))) yield return child;
        }
        void Layout()
        {
            mainSlot.BeginAnimation(OpacityProperty, null);
            UpdateLayout();
            Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            UpdateLayout();
        }
        void Click(string label)
        {
            var button = All<Button>(mainSlot).First(b => AutomationProperties.GetName(b) == label);
            Check(button.IsEnabled, label);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout();
        }
        static void Hover(Button button, bool enter) =>
            button.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
            { RoutedEvent = enter ? Mouse.MouseEnterEvent : Mouse.MouseLeaveEvent });

        var before = (Width, Height, Dark, railHidden);
        try
        {
            Width = 820; Height = 540; Dark = false; railHidden = false;
            Layout();
            Navigate(0); Layout();
            var chart = All<Plot>(mainSlot).Single();
            chart.Highlight(0);
            Check(chart.ToolTip == null && chart.SelectDay == null &&
                AutomationProperties.GetName(chart).StartsWith("05:00 – 06:00\n공부 ", StringComparison.Ordinal),
                "immediate hourly hint without opening a window");
            Check(chart.Description(18).StartsWith("23:00 – 00:00", StringComparison.Ordinal) &&
                chart.Description(23).StartsWith("04:00 – 05:00", StringComparison.Ordinal), "Seoul boundaries");
            Check(Plot.Amount(60, hourly: true) == "60분" && Plot.Amount(.5) == "30초", "hourly units");
            Click("상세 보기  ›");
            chart = All<Plot>(mainSlot).Single();
            int hour = Array.FindIndex(store.Day(day).ExactHours, n => n > 0);
            Check(hour >= 0, "seeded hour");
            chart.Highlight(hour);
            var hint = AutomationProperties.GetName(chart);
            foreach (var kind in categories)
            {
                string amount = Plot.Amount(store.Day(day).ExactHourly(kind)[hour], hourly: true);
                Check(hint.Contains(KindLabel(kind) + " " + amount), "category " + kind);
                Check(All<TextBlock>(mainSlot).Any(t => t.Text.StartsWith(KindLabel(kind) + " ", StringComparison.Ordinal)),
                    "legend " + kind);
            }
            Check(chart.ActualHeight >= 85 && chart.SelectDay == null, "compact stacked plot");
            capture?.Invoke("chart-detail-hover");
            var windows = Application.Current.Windows.Count;
            Click("분 단위 보기");
            Check(showMinutes && Application.Current.Windows.Count == windows &&
                All<TextBlock>(mainSlot).Any(t => t.Text.Contains("한 칸은 1분")) &&
                All<ScrollViewer>(mainSlot).Any(v => v.ScrollableHeight > 0 && All<Plot>(v).Any()), "inline minute grid");
            capture?.Invoke("chart-inline-minutes");
            Click("분 단위 접기");
            Check(!showMinutes && chartExpanded, "collapse only minutes");
            Click("분 단위 보기");
            Navigate(1); Layout();
            Check(!chartExpanded && !showMinutes, "reset on navigation");
            var calendar = heatCalendars[0]!;
            var tile = calendar.Cells.Single(c => c.Date == today.AddDays(-1));
            Hover(tile.Tile, true);
            Check(Equals(calendar.Grid.Tag, AutomationProperties.GetName(tile.Tile)), "immediate calendar readout");
            var parent = heatSlot;
            tile.Tile.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout();
            Check(parent == heatSlot && day == tile.Date && tile.Tile.IsTabStop, "calendar retained on date change");
            chart = All<Plot>(mainSlot).Single();
            chart.Highlight(3);
            Check(chart.SelectDay == null && AutomationProperties.GetName(chart).Contains("08:00 – 09:00"), "history hint");
            capture?.Invoke("chart-history-hover");
            Hover(tile.Tile, false);
            Check(Equals(calendar.Grid.Tag, ""), "calendar hover ends");
            Click("상세 보기  ›");
            Check(All<Plot>(mainSlot).Single().Description(0).Contains("자리 비움"), "daily categories");
            Click("분 단위 보기");
            Check(showMinutes && Application.Current.Windows.Count == windows, "daily grid inline");
            Dark = true; Navigate(2); Layout();
            var plots = All<Plot>(mainSlot).ToArray();
            var weekly = plots.Single(p => p.SelectDay != null);
            var pattern = plots.Single(p => p.SelectDay == null);
            weekly.Highlight(0);
            pattern.Highlight(23);
            Check(AutomationProperties.GetName(weekly).Contains(FullDate(week)) &&
                AutomationProperties.GetName(pattern).Contains("04:00 – 05:00"), "weekly and pattern hints");
            capture?.Invoke("chart-week-hover");
            weekly.SelectDay!(0);
            Layout();
            Check(day == week && page == 1 && backToWeek, "week opens selected day");

            Plot.Frame? frame = null;
            var values = new double[24];
            var previous = new Plot([new("공부", Accent, values)], ref frame, false);
            Check(previous.Transition == null && previous.Progress == 1, "reduced motion");
            values[2] = 30;
            var next = new Plot([new("공부", Accent, values)], ref frame, true);
            var controller = next.Transition!.Controller!;
            controller.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(90), TimeSeekOrigin.BeginTime);
            Check(next.Progress is > 0 and < 1, "animated intermediate frame");
            controller.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(300), TimeSeekOrigin.BeginTime);
            Check(next.Progress == 1, "animation settles");
        }
        finally
        {
            (Width, Height, Dark, railHidden) = before;
            Layout(); Navigate(0); Layout();
        }
        Console.WriteLine("PASS WPF hourly, daily and weekly hints, inline minutes, heat calendar and motion");
    }
}
