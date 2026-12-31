using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using static StudyMeter.UI;

namespace StudyMeter;

// Interactive hardware check for release testing. No history, preferences,
// room session or image files. Each sample requires a fresh button press.
internal static class SeatingCheck
{
    internal static int Run()
    {
        var host = new Window
        {
            Title = "StudyMeter · 자리 확인 테스트", Width = 440, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = Paper, FontFamily = Face
        };
        using var lifetime = new CancellationTokenSource();
        host.Closed += (_,_) => lifetime.Cancel();
        var stages = new[]
        {
            ("정면을 바라봐 주세요", "얼굴이 보이도록 평소 공부하는 위치에 앉으세요.", 2),
            ("상반신을 확인할게요", "양쪽 어깨와 상체가 화면 가운데 오도록 앉아 주세요. 얼굴이 보여도 괜찮아요.", 4),
            ("잠시 자리를 비워 주세요", "카메라에 아무도 보이지 않도록 옆으로 비켜 주세요.", 7)
        };
        int index = 0;
        var step = Txt("", 13, true, Accent);
        var heading = Txt("", 22, true, wrap:true);
        var hint = Txt("", 14, false, Muted, true);
        var result = Txt("", 14, true, Grass, true);
        var label = Txt("카메라로 확인", 14, true, Brushes.White);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var action = Btn(label, () => { }, "", Strong, 40, 12, true);
        var note = Txt("버튼을 누를 때마다 기본 카메라를 잠깐 켭니다. 영상은 저장하거나 전송하지 않아요. 검사 결과만 이 PC의 임시 폴더에 남습니다.", 12.5, false, Muted, true);
        host.Content = Place(Col(step, Place(heading,0,9), Place(hint,0,8), Place(result,0,18),
            Place(action,0,16), Place(note,0,14)), 26,24,26,24);
        string? log = null;
        void Draw()
        {
            step.Text = $"{Math.Min(index + 1,3)} / 3";
            if (index == stages.Length)
            {
                heading.Text = "자리 확인 테스트를 마쳤어요";
                hint.Text = "정면, 상반신, 빈자리까지 확인했어요.";
                label.Text = "닫기";
                return;
            }
            (heading.Text,hint.Text,_) = stages[index];
            label.Text = $"{stages[index].Item3}초 후 카메라로 확인";
        }
        action.Click += async (_, _) =>
        {
            if (index == stages.Length) { host.Close(); return; }
            action.IsEnabled = false;
            try
            {
                var token = lifetime.Token;
                log ??= Path.Combine(Directory.CreateTempSubdirectory("StudyMeter-seating-").FullName,"checks.txt");
                result.Foreground = Muted;
                for (int i = stages[index].Item3; i > 0; i--)
                {
                    result.Text = $"{i}초 후에 확인해요.";
                    await Task.Delay(1000,token);
                }
                result.Text = "확인하고 있어요…";
                var sample = await PresenceProbe.CheckAsync(null, () => !token.IsCancellationRequested, token,
                    requireTorsoTest: index == 1);
                token.ThrowIfCancellationRequested();
                string expected = new[] { "face","torso","empty" }[index];
                bool ok = sample.Source == expected;
                File.AppendAllText(log, $"{expected} {sample.Source ?? "unavailable"} {(ok ? "PASS" : "RETRY")}\n");
                result.Foreground = ok ? Grass : WarningInk;
                result.Text = ok ? $"{index+1}단계 완료   {sample.Status}" :
                    index == 1 && sample.Source == "empty" ? "상반신을 찾지 못했어요. 어깨가 보이도록 카메라 각도를 조절해 주세요." :
                    sample.Status + " 다시 시도해 주세요.";
                if (ok) index++;
                Draw();
            }
            catch (OperationCanceledException) { }
            catch (Exception) { result.Text = "테스트를 완료하지 못했어요. 카메라와 임시 폴더를 확인해 주세요."; }
            finally { action.IsEnabled = true; }
        };
        action.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty, new System.Windows.Data.Binding("Text") { Source = label });
        Draw();
        host.ShowDialog();
        return index == stages.Length ? 0 : 1;
    }
}
