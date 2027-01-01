using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using static StudyMeter.UI;

namespace StudyMeter;

internal sealed partial class Desk
{
    void Settings()
    {
        var host = Dialog("측정 설정", 500);
        host.Content = Scroll(SettingsView(host), host.MaxHeight - 48);
        host.ShowDialog();
    }

    static TextBlock SettingNote(string content) => Txt(content, 12.5, false, Muted, true);
    static FrameworkElement SettingTitle(string glyph, string label) =>
        Row(Place(Sym(glyph, 15, Muted), 0, 0, 8), Txt(label, 13.5, true));

    static Button SettingAction(string title, Action click) =>
        Btn(Txt(title, 12.5, true), click, title, Paint(0xebebed, 0x303136), 26, 11);

    CheckBox LoginSwitch(TextBlock note, bool showLabel)
    {
        const string label = "로그인할 때 앱 열기";
        var original = note.Text;
        bool? current = demo ? false : AtLoginEnabled();
        var toggle = Check(showLabel ? label : "", current == true, _ => { });
        toggle.HorizontalAlignment = showLabel ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        AutomationProperties.SetName(toggle, label);
        toggle.IsEnabled = current.HasValue;
        void Explain(bool failed)
        {
            note.Text = failed ? "Windows 시작 앱 설정과 앱 위치를 확인해 주세요." : original;
            note.Foreground = failed ? WarningInk : Muted;
            note.Visibility = note.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        Explain(!current.HasValue);
        toggle.Click += (_, _) =>
        {
            bool ok = demo || SetAtLogin(toggle.IsChecked == true);
            if (!ok) toggle.IsChecked = AtLoginEnabled() == true;
            Explain(!ok);
        };
        return toggle;
    }

    FrameworkElement OcrOptions()
    {
        var note = SettingNote("");
        void Refresh() => note.Text = prefs.Ocr && !OfflineOcr.Available
            ? OfflineOcr.FallbackMessage
            : "미분류 앱의 현재 창에서 한국어와 영어를 인식해요. 이미지와 인식한 글자는 저장하지 않아요.";
        var toggle = Check("화면 글자 인식", prefs.Ocr, on =>
        {
            prefs.Ocr = on;
            if (sensors != null) sensors.OcrEnabled = on;
            Save();
            Refresh();
        });
        Refresh();
        return Col(Pair(toggle, SettingAction("오픈소스 안내", OcrNotices)), Place(note, 0, 4));
    }

    FrameworkElement CameraOptions(Window host)
    {
        var controls = Box(null);
        var note = SettingNote("");
        void Refresh()
        {
            controls.Visibility = prefs.Camera ? Visibility.Visible : Visibility.Collapsed;
            controls.Child = prefs.Camera ? CameraSettings(host) : null;
            note.Text = prefs.Camera ? "입력이 1분간 없으면 얼굴이나 상반신이 보이는지 확인해요. 영상은 저장하지 않아요." :
                "입력이 3분간 없으면 자리 비움으로 기록해요.";
        }
        var toggle = Check("자리 확인에 카메라 사용", prefs.Camera, on =>
        {
            prefs.Camera = on;
            if (sensors != null) sensors.CameraEnabled = on;
            Save();
            Refresh();
        });
        Refresh();
        host.Closed += (_, _) => sensors?.CancelCameraTest();
        return Col(Pair(toggle, SettingAction("오픈소스 안내", PresenceNotices)), Place(note, 0, 4), controls);
    }

    void SensorSetup(bool camera)
    {
        var title = camera ? "카메라로 자리 확인" : "화면 글자 인식";
        var host = Dialog(title, 442);
        var intro = Pair(SettingTitle(camera ? "\uE714" : "\uE7F4", title), SettingAction("완료", host.Close));
        var options = camera ? CameraOptions(host) : OcrOptions();
        host.Content = Scroll(Box(Col(intro, Rule(14), options), Paper, 0, 22), host.MaxHeight - 48);
        host.ShowDialog();
        if (welcome == 1) Draw();
    }

    internal static string BrowserResult(BrowserIssue issue) => issue switch
    {
        BrowserIssue.None => "주소 인식 정상",
        BrowserIssue.Editing => "B1  주소창 대신 페이지 안을 클릭해 주세요.",
        BrowserIssue.Privacy => "B2-P  프로필에서 시크릿 또는 게스트 표시를 감지했어요.",
        BrowserIssue.CaptionUnavailable => "B2-W  창 제목을 읽지 못했어요. 브라우저를 다시 열어 주세요.",
        BrowserIssue.AmbiguousCaption => "B2-T  창 제목으로 모드를 구분할 수 없어요. 새 일반 창에서 확인해 주세요.",
        BrowserIssue.ToolbarPrivacy => "B2-U  도구 모음에서 일반 프로필을 확인할 수 없어요.",
        BrowserIssue.FullScreen => "B3  전체 화면을 종료해 주세요.",
        BrowserIssue.Missing => "B4  주소창을 찾지 못했어요.",
        BrowserIssue.Value => "B5  주소창의 값을 읽지 못했어요.",
        BrowserIssue.Format => "B6  웹 주소를 확인할 수 없어요.",
        BrowserIssue.Access => "B7  브라우저 창에 접근하지 못했어요.",
        BrowserIssue.Timeout => "B8  브라우저 응답이 늦어요.",
        BrowserIssue.Limit => "B9  도구 모음을 확인하지 못했어요.",
        _ => "B0  창이나 탭이 바뀌었어요."
    };

    FrameworkElement SettingsView(Window host)
    {
        var intro = Pair(Txt("측정 설정", 17, true), SettingAction("완료", host.Close));
        var startupIssue = SettingNote("");
        var startup = LoginSwitch(startupIssue, true);
        var rooms = Pair(SettingTitle("\uE716", "스터디방"),
            SettingAction("닉네임과 공부 시작 알림", RoomPreferences));
        var sites = Pair(SettingTitle("\uE774", "Chrome 및 Edge 사이트"), SettingAction("사이트 관리", Sites));
        var last = sensors?.BrowserCheck;
        var status = last is { } probe && DateTimeOffset.Now - probe.At < TimeSpan.FromMinutes(5)
            ? Place(SettingNote($"{probe.App}  {probe.At:HH:mm:ss}   {BrowserResult(probe.Issue)}"), 0, 6)
            : null;
        var updates = Check("자동 업데이트", prefs.AutoUpdate, value => { prefs.AutoUpdate = value; Save(); });
        var check = SettingAction("업데이트 확인", () => { host.Close(); if (!demo) _ = Update(true); });
        var version = typeof(Desk).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion.Split('+')[0] ?? typeof(Desk).Assembly.GetName().Version?.ToString(3);
        var about = Pair(Txt("StudyMeter  " + version, 12.5, false, Muted),
            Link("시작 안내", () => { host.Close(); ShowWelcome(); }));
        return Box(Col(Place(intro, 24, 18, 24, 18), Rule(0),
            Place(Col(startup, startupIssue, Rule(14), rooms, Rule(14), sites, status,
                Place(SettingNote("맨 앞에 열린 탭만 확인해요. 시크릿 창이나 주소를 읽을 수 없는 탭은 미분류로 남아요."), 0, 6),
                Place(SettingNote("ChatGPT 대화 제목은 이 PC에만 저장해요."), 0, 3),
                Rule(14), OcrOptions(), Rule(14), CameraOptions(host), Rule(14), Pair(updates, check),
                Place(about, 0, 6)), 24, 15, 24, 16)), Paper, 0);
    }

    void OcrNotices()
    {
        using var notices = typeof(Desk).Assembly.GetManifestResourceStream("StudyMeter.Ocr.Notices");
        if (notices == null) return;
        using var reader = new StreamReader(notices);
        Popup("화면 글자 인식 오픈소스 안내", Txt(reader.ReadToEnd(), 13, false, Ink, true), 600);
    }

    void PresenceNotices()
    {
        using var resource = typeof(Desk).Assembly.GetManifestResourceStream("StudyMeter.Presence.Notices");
        if (resource == null) return;
        using var reader = new StreamReader(resource);
        var text = new TextBox
        {
            Text = reader.ReadToEnd(), IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5, Foreground = Ink, Background = Paper, BorderThickness = new Thickness(0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Height = Math.Min(435, Math.Max(220, SystemParameters.WorkArea.Height - 180))
        };
        Popup("자리 확인 오픈소스 안내", text, 630);
    }

    FrameworkElement CameraSettings(Window host)
    {
        var status = SettingNote(sensors?.CameraStatus ?? "");
        var cameraList = Box(null);
        var selected = Txt("카메라 확인 중…", 13, true);
        var choose = Btn(Pair(selected, Sym("\uE70D", 12, Muted)), () =>
        {
            cameraList.Visibility = cameraList.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        }, "카메라 선택", Quiet, 34, 10, true);
        cameraList.Visibility = Visibility.Collapsed;
        choose.IsEnabled = false;
        bool testing = false;
        var title = Txt("연결 테스트", 13, true, Accent);
        var test = Btn(title, () => { }, "카메라 연결 테스트");
        test.IsEnabled = false;
        test.Click += async (_, _) =>
        {
            if (sensors == null) return;
            if (testing) { sensors.CancelCameraTest(); return; }
            testing = true;
            choose.IsEnabled = false;
            cameraList.Visibility = Visibility.Collapsed;
            status.Text = "영상을 확인하고 있어요…";
            title.Text = "테스트 취소";
            try { status.Text = await sensors.TestCameraAsync(); }
            catch (Exception) { status.Text = "Windows 카메라 설정과 연결을 확인해 주세요."; }
            finally { testing = false; title.Text = "연결 테스트"; choose.IsEnabled = true; }
        };
        async Task ReadCameras()
        {
            if (testing || sensors == null) return;
            test.IsEnabled = choose.IsEnabled = false;
            cameraList.Visibility = Visibility.Collapsed;
            selected.Text = "카메라 확인 중…";
            var cameras = await sensors.CamerasAsync();
            if (!prefs.Camera || !host.IsVisible || !selected.IsLoaded) return;
            string Label(string? id) => string.IsNullOrEmpty(id) ? "기본 카메라" :
                cameras.FirstOrDefault(c => c.Id == id)?.Name ?? "선택한 카메라 연결 끊김";
            void RefreshSelection()
            {
                selected.Text = cameras.Count == 0 ? "연결된 카메라 없음" : Label(prefs.Device);
                choose.ToolTip = selected.Text;
                choose.IsEnabled = cameras.Count > 0;
                test.IsEnabled = cameras.Count > 0 &&
                    (string.IsNullOrEmpty(prefs.Device) || cameras.Any(c => c.Id == prefs.Device));
            }
            var list = Col();
            foreach (var id in cameras.Select(c => (string?)c.Id).Prepend(null))
            {
                var label = Label(id);
                list.Children.Add(Btn(Txt(label, 13), () =>
                {
                    prefs.Device = id;
                    if (sensors != null) sensors.CameraId = id;
                    Save(); RefreshSelection(); cameraList.Visibility = Visibility.Collapsed;
                    status.Text = "";
                }, label, null, 32, 8, true));
            }
            cameraList.Child = Scroll(list, 128);
            RefreshSelection();
        }
        var reload = IconBtn("\uE72C", "카메라 다시 찾기", () => _ = ReadCameras(), 13);
        var permission = Link("Windows 카메라 설정", () => OpenPrivacyPage(true, status), Muted, 12.5);
        var body = Col(Place(Pair(choose, Row(reload, test), 5), 0, 9), cameraList, Pair(status, permission));
        body.Loaded += (_, _) => _ = ReadCameras();
        return body;
    }

    void RoomPreferences()
    {
        var host = Dialog("스터디방 설정", 448);
        host.Content = Scroll(RoomPreferencesView(host), host.MaxHeight - 48);
        host.ShowDialog();
    }

    FrameworkElement RoomPreferencesView(Window host)
    {
        var heading = Row(Place(Sym("\uE716", 19, Muted), 0, 0, 10), Txt("스터디방 설정", 18, true));
        var view = Col(Place(heading, 0, 0, 0, 18));
        var roster = Roster;
        if (roster.Rooms.Count > 0)
        {
            var name = Entry(roster.Name, 40);
            AutomationProperties.SetName(name, "닉네임");
            var feedback = SettingNote("");
            var apply = Cmd("저장", () => { });
            apply.IsEnabled = false;
            name.TextChanged += (_, _) => apply.IsEnabled = name.Text.Trim().Length > 0 && name.Text.Trim() != Roster.Name;
            apply.Click += async (_, _) =>
            {
                if (cloud == null) return;
                name.IsEnabled = apply.IsEnabled = false;
                feedback.Text = "저장 중…";
                try { await cloud.RenameAsync(name.Text); name.Text = Roster.Name; feedback.Text = "모든 스터디방에서 이름을 바꿨어요."; }
                catch (Exception ex) { feedback.Text = ErrorText(ex); }
                finally { name.IsEnabled = true; apply.IsEnabled = name.Text.Trim().Length > 0 && name.Text.Trim() != Roster.Name; }
            };
            view.Children.Add(Col(Pair(Txt("내 닉네임", 13.5, true), Pair(name, apply), 12, true), feedback, Rule(12)));
        }
        var peers = Col();
        foreach (var peer in roster.Members.OrderBy(p => p.Name, StringComparer.Create(Korean, true)))
        {
            var enabled = Check("", prefs.Alerts.Contains(peer.Id), on =>
            {
                if (on) prefs.Alerts.Add(peer.Id);
                else prefs.Alerts.Remove(peer.Id);
                Save();
            });
            AutomationProperties.SetName(enabled, peer.Name + " 공부 시작 알림");
            enabled.ToolTip = "같은 멤버의 공부 시작은 1시간에 한 번까지 알려요.";
            var groups = Txt(string.Join(", ", roster.Rooms.Where(r => r.Ids.Contains(peer.Id)).Select(r => r.Name)), 12, false, Muted);
            groups.HorizontalAlignment = HorizontalAlignment.Left;
            groups.ToolTip = groups.Text;
            var person = Txt(peer.Name, 13.5, true);
            person.MaxWidth = 130;
            person.ToolTip = peer.Name;
            peers.Children.Add(Place(Pair(Pair(person, groups, 9, true), enabled), 0, 2, 0, 2));
        }
        var status = SettingNote("");
        var tryAlert = Link("테스트 알림", () =>
        {
            if (demo || tray == null) return;
            tray.ShowBalloonTip(5000, "StudyMeter", "이 PC에서만 보낸 공부 시작 테스트 알림이에요.", System.Windows.Forms.ToolTipIcon.None);
            status.Text = "배너가 보이지 않으면 Windows 알림 설정과 방해 금지를 확인해 주세요.";
        });
        var notificationSettings = Link("Windows 알림 설정", () => OpenPrivacyPage(false, status), Muted);
        tryAlert.HorizontalAlignment = HorizontalAlignment.Left;
        view.Children.Add(Col(SettingTitle("\uE7ED", "공부 시작 알림"),
            Place(SettingNote(roster.Members.Count > 0 ? "내가 공부 중이 아닐 때만 알려요." : "스터디방에 다른 멤버가 생기면 알림을 받을 사람을 고를 수 있어요."), 0, 6, 0, 8),
            Scroll(peers, 168), Rule(10), Pair(tryAlert, notificationSettings), status));
        var close = Cmd("완료", host.Close);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        view.Children.Add(Place(close, 0, 14));
        return Box(view, Paper, 0, 24);
    }

    void OpenPrivacyPage(bool camera, TextBlock status)
    {
        if (demo) return;
        try { Process.Start(new ProcessStartInfo(camera ? "ms-settings:privacy-webcam" : "ms-settings:notifications") { UseShellExecute = true }); }
        catch (Exception) { status.Text = "Windows 설정에서 " + (camera ? "카메라" : "알림") + " 항목을 열어 주세요."; }
    }

    // This user only. Never request elevation or modify startup without a click.
    const string LoginKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string LoginValue = "StudyMeter.Windows";
    static string? LoginCommand()
    {
        string? file = Environment.ProcessPath;
        if (file == null || file.Contains('"') || !file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileNameWithoutExtension(file).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) return null;
        string argument = "\"" + file + "\" --background";
        return argument.Length < 260 ? argument : null;
    }
    static bool? AtLoginEnabled()
    {
        var command = LoginCommand();
        if (command == null) return null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(LoginKey);
            return string.Equals(key?.GetValue(LoginValue) as string, command, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception) { return null; }
    }
    static bool SetAtLogin(bool on)
    {
        var command = LoginCommand();
        if (command == null) return false;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(LoginKey);
            if (on) key.SetValue(LoginValue, command, RegistryValueKind.String);
            else if (string.Equals(key.GetValue(LoginValue) as string, command, StringComparison.OrdinalIgnoreCase))
                key.DeleteValue(LoginValue, false);
            return AtLoginEnabled() == on;
        }
        catch (Exception) { return false; }
    }
}
