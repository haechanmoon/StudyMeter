using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace StudyMeter;

public static partial class SensorChecks
{
    // --ui-check only. Bind the real UIA query to one synthetic WPF HWND.
    // Never ask Windows for the focused element or activate the fixture.
    public static void CheckChatNavigation()
    {
        static ListBoxItem Item(string name)
        {
            var item = new ListBoxItem { Content = name };
            AutomationProperties.SetName(item, name);
            AutomationProperties.SetIsOffscreenBehavior(item, IsOffscreenBehavior.Onscreen);
            return item;
        }
        var other = new ListBox { Items = { Item("Unrelated") }, SelectedIndex = 0 };
        var first = Item("자료구조");
        var second = Item("자료형");
        var chats = new ListBox { SelectionMode = SelectionMode.Multiple, Items = { first, second } };
        AutomationProperties.SetAutomationId(chats, "ConversationList");
        AutomationProperties.SetIsOffscreenBehavior(chats, IsOffscreenBehavior.Onscreen);
        var window = new Window
        {
            ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -10000, Width = 320, Height = 240, Title = "ChatGPT",
            Content = new StackPanel { Children = { other, chats, new TextBox { Text = "Ignore input" } } }
        };
        var dispatcher = window.Dispatcher;
        try
        {
            window.Show();
            window.UpdateLayout();
            var handle = new WindowInteropHelper(window).Handle;
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var stop = limit.Token;
            var test = Task.Run(() =>
            {
                // A just-created HWND can precede registration of the WPF provider.
                // Retry only that transient failure, never a selection mismatch.
                AutomationElement ReadFixture()
                {
                    for (int attempt=0; ; attempt++)
                    {
                        stop.ThrowIfCancellationRequested();
                        try { return AutomationElement.FromHandle(handle); }
                        catch (System.Runtime.InteropServices.COMException ex)
                            when (ex.HResult == unchecked((int)0x80004005) && attempt < 4)
                        { stop.WaitHandle.WaitOne(100 * (attempt + 1)); }
                    }
                }
                var root = ReadFixture();
                if (root.Current.ProcessId != Environment.ProcessId) throw new InvalidOperationException("UIA test window");
                void Expect(string? expected, string step)
                {
                    stop.ThrowIfCancellationRequested();
                    string? title = ConversationTitle.Desktop("ChatGPT", "ChatGPT", null,
                        () => WindowProbe.SelectedConversation(root, () => !stop.IsCancellationRequested));
                    if (title != expected) throw new InvalidOperationException("Chat navigation: " + step);
                }
                Expect(null, "ignore unrelated selection and edits");
                dispatcher.Invoke(() => { first.IsSelected = true; });
                Expect("자료구조", "first selected conversation");
                dispatcher.Invoke(() => { second.IsSelected = true; });
                Expect(null, "ambiguous selection");
                dispatcher.Invoke(() => { first.IsSelected = false; });
                Expect("자료형", "selection changed");
                if (WindowProbe.SelectedConversation(root, () => false) != null)
                    throw new InvalidOperationException("Inactive chat navigation");
            }, stop).WaitAsync(stop);

            // The UI thread must continue serving this process's UIA provider.
            var frame = new DispatcherFrame();
            _ = test.ContinueWith(_ => dispatcher.InvokeAsync(() => frame.Continue = false), TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
            test.GetAwaiter().GetResult();
            Console.WriteLine("PASS synthetic ChatGPT navigation selection via Windows UI Automation");
        }
        finally { window.Close(); }
    }
}
