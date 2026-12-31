using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Controls.Primitives;
using static StudyMeter.UI;

namespace StudyMeter;

internal sealed partial class Desk
{
    readonly Dictionary<string, int> lastRank = [];
    void SelectRoom(string? id, bool popup)
    {
        if (popup) menuRoom = id;
        else { prefs.Room = id; Save(); lastRank.Clear(); }
        DrawSide(); UpdateTray();
    }
    void SwitchRoom(Button anchor, StudyRoom? selected, bool popup)
    {
        var r = Roster;
        var options = new List<(string, Action)>();
        if (popup) options.Add(($"전체 멤버   {r.Count}명 공부 중", () => SelectRoom(null, true)));
        foreach (var room in r.Rooms)
        {
            var count = popup ? r.InRoom(room.Id).Count(p => p.Studying) : room.Ids.Count;
            options.Add(((selected == room ? "✓  " : "") + room.Name + "    " + count + (popup ? "명 공부 중" : "명"), () => SelectRoom(room.Id, popup)));
        }
        if (!popup)
        {
            options.Add(("＋   스터디방 만들기", () => RoomForm(false)));
            options.Add(("초대 코드로 참여", () => RoomForm(true)));
            if (selected != null) options.Add((selected.Owner == r.Me ? "멤버 관리" : "멤버 보기", () => Manage(selected.Id)));
        }
        Options(anchor, options);
    }
    FrameworkElement RoomBoard(bool popup)
    {
        var r = Roster;
        var active = r.Rooms.FirstOrDefault(item => item.Id == (popup ? menuRoom : prefs.Room)) ?? (popup ? null : r.Rooms.FirstOrDefault());
        var layout = new DockPanel();
        var top = Col();
        if (!popup)
        {
            var add = IconBtn("\uE710", "스터디방 추가", () => { }, 14);
            add.Click += (_, _) => Options(add, [("스터디방 만들기", () => RoomForm(false)), ("초대 코드로 참여", () => RoomForm(true))]);
            top.Children.Add(Pair(Txt("스터디방", 13, true, Muted), add));
        }
        if (r.Error != null) top.Children.Add(Link("다시 연결", async () => { try { if (cloud != null) await cloud.RefreshAsync(); } catch (RoomException ex) { Popup("스터디방", Txt(ex.Message, 14, false, Muted, true)); } }, WarningInk));
        if (!popup && active == null)
        {
            if (top.Children.Count > 0) top.Children.RemoveAt(0);
            top.Children.Insert(0, Place(Row(Sym("\uE716", 15, Muted), Place(Txt("스터디방", 14, true), 7)), 2, 8, 0, 10));
            top.Children.Add(Btn(Pair(Txt("방 만들기", 13.5, true), Sym("\uE710", 13, Muted)), () => RoomForm(false), "스터디방 만들기", Paper, 36, 10, true));
            top.Children.Add(Place(Btn(Pair(Txt("초대 코드로 참여", 13, true, Muted), Sym("\uE76C", 11, Muted)), () => RoomForm(true), "초대 코드로 참여", null, 36, 9, true), 0, 3));
            return top;
        }
        var name = active?.Name ?? "전체 멤버";
        var selector = Btn(Pair(Pair(Sym("\uE716", 15, Muted), Txt(name, 14, true), 7, true), Sym("\uE70D", 11, Muted), 5), () => { }, name, null, 34, 2, true);
        selector.Click += (_, _) => SwitchRoom(selector, active, popup);
        top.Children.Add(selector);
        if (!popup) top.Children.Add(Place(Segment(["오늘", "이번 주"], weekRanks ? 1 : 0, index => { weekRanks = index == 1; DrawSide(); UpdateTray(); }), 0, 6, 0, 8));
        DockPanel.SetDock(top, Dock.Top); layout.Children.Add(top);
        var list = Col();
        var rows = r.Ranks(active?.Id, weekRanks, store.Day(today).Minutes, store.WeekMinutes(today), store.Complete ? store.Tier.Units : null, currentStudy, store.RunMinutes);
        foreach (var item in rows) list.Children.Add(Member(item, popup));
        if (rows.Count == 0)
        {
            list.Children.Add(Place(Center(Txt("아직 다른 멤버가 없어요.", 12, false, Muted)), 0, 16));
            if (active != null && !popup && (active.AllowInvites || active.Owner == r.Me)) list.Children.Add(Center(Link("초대 코드 보기", () => Invite(active.Id))));
        }
        if (!popup && active != null)
        {
            var canInvite = active.Owner == r.Me || active.AllowInvites;
            var link = canInvite ? Link("멤버 초대", () => Invite(active.Id), Muted, 12.5) : Link("멤버 보기", () => Manage(active.Id), Muted, 12.5);
            if (rows.Count > 0) list.Children.Add(Center(link));
        }
        layout.Children.Add(Scroll(list, popup ? 248 : double.PositiveInfinity)); return layout;
    }
    FrameworkElement Member(RoomRank item, bool popup)
    {
        var p = item.Person;
        var rank = Txt(item.Rank?.ToString() ?? "–", 12.5, true, item.IsMe ? Accent : Muted); rank.Width = 16;
        var title = Txt(p.Name + (item.IsMe ? "  나" : ""), 13, true);
        var pen = Sym("\uE70F", 11, Grass);
        if (p.Studying && Motion)
        {
            var t = new TranslateTransform(); pen.RenderTransform = t;
            t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-1, 1.8, TimeSpan.FromMilliseconds(500))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            });
        }
        var body = Col(Pair(title, Txt(item.Minutes is int min ? Duration(min) : "—", 12.5, true, item.IsMe ? Accent : Muted), 3),
            p.Studying ? Place(Row(pen, Place(Txt("공부 중", 11.5, true, Grass), 3)), 0, 3) : null);
        var outer = Col(Pair(rank, body, 2, true));
        if (p.TierUnits is long units)
        {
            var t = new StudyTier(units);
            var extra = Place(Pair(Crest(t, 21), Col(Txt(t.Name, 11.5, true, Muted), Place(Meter(t.Progress, null, 3), 0, 3)), 6, true), 17, 6);
            extra.Visibility = Visibility.Collapsed; outer.Children.Add(extra);
            outer.MouseEnter += (_, _) => { extra.Visibility = Visibility.Visible; Fade(extra); };
            outer.MouseLeave += (_, _) => extra.Visibility = Visibility.Collapsed;
        }
        var b = Btn(outer, () =>
        {
            if (popup) { HideTray(); OpenDesk(); }
            if (item.IsMe) { RoomPreferences(); return; }
            var label = prefs.Alerts.Contains(p.Id) ? "공부 시작 알림 끄기" : "공부 시작 알림 켜기";
            var h = Dialog(p.Name, 336);
            h.Content = Box(Col(Txt(p.Name, 18, true), Place(Txt(p.StatusText, 13, true, p.Studying ? Grass : Muted), 0, 5),
                p.TierUnits is long u ? Place(Pair(Crest(new(u), 36), Txt(new StudyTier(u).Name, 15, true), 9, true), 0, 12) : null, Rule(),
                Pair(Txt("오늘"), Txt(p.Minutes is int m ? Duration(m) : "—", 14, true)),
                Place(Pair(Txt("이번 주"), Txt(p.WeekMinutes is int w ? Duration(w) : "—", 14, true)), 0, 9, 0, 16),
                Center(Cmd(label, () => { if (!prefs.Alerts.Add(p.Id)) prefs.Alerts.Remove(p.Id); Save(); h.Close(); }, false))), Paper, 0, 20);
            h.ShowDialog();
        }, p.Name + "   " + p.StatusText, item.IsMe ? Paint(0xe9e9fc, 0x31314d) : null, double.NaN, 6, true);
        b.Padding = new(6, 7, 6, 7); b.MinHeight = 36;
        if (!popup && item.Rank is int now)
        {
            if (lastRank.TryGetValue(p.Id, out int prior) && prior != now && Motion)
            {
                var t = new TranslateTransform(); b.RenderTransform = t;
                t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(Math.Sign(prior - now) * 12, 0, TimeSpan.FromMilliseconds(230)));
            }
            lastRank[p.Id] = now;
        }
        return Place(b, 0, 0, 0, 2);
    }
    static TextBlock HelpText(string text) => Txt(text, 13, false, Muted, true);
    bool HasService()
    {
        if (cloud != null) return true;
        Popup("스터디방", HelpText(uiWarning ?? "이 빌드에는 서버가 연결되지 않았어요. 공식 Windows 테스트 버전을 사용해 주세요."));
        return false;
    }
    void RoomForm(bool join)
    {
        if (!HasService()) return;
        var host = Dialog(join ? "초대 코드로 참여" : "스터디방 만들기", 408);
        host.Content = Scroll(Box(RoomFormView(host, join), Paper, 0, 24)); host.ShowDialog();
    }
    FrameworkElement RoomFormView(Window host, bool join)
    {
        var nickname = Entry(Roster.Name, 20); var input = Entry("", join ? 12 : 24);
        if (join) input.CharacterCasing = CharacterCasing.Upper;
        System.Windows.Automation.AutomationProperties.SetName(input, join ? "초대 코드" : "방 이름");
        System.Windows.Automation.AutomationProperties.SetName(nickname, "내 닉네임");
        var subtitle = HelpText(join ? "받은 코드를 입력하고 방을 확인해 주세요." : "함께 공부할 사람을 초대해 보세요.");
        var hint = Txt("", 13, false, WarningInk, true); var preview = Box(null, Quiet, 9, 12); preview.Visibility = Visibility.Collapsed;
        RoomPreview? target = null;
        var button = Cmd("", () => { }); var area = Box(null);
        void Reset()
        {
            target = null; preview.Visibility = Visibility.Collapsed;
            button = Cmd(join ? "방 확인" : "만들기", () => _ = Submit()); button.IsDefault = true;
            area.Child = button; hint.Text = "";
        }
        async Task Submit()
        {
            if (!host.IsEnabled || cloud == null) return;
            host.IsEnabled = false; hint.Text = ""; string? invite = null;
            try
            {
                if (join && target == null)
                {
                    target = await cloud.PreviewAsync(input.Text);
                    if (!host.IsVisible) return;
                    preview.Child = Col(Txt(target.Name, 16, true), Place(HelpText($"방장 {target.OwnerName}    멤버 {target.Count}명"), 0, 5));
                    preview.Visibility = Visibility.Visible;
                    button = Cmd("참여하기", () => _ = Submit()); button.IsDefault = true; area.Child = button;
                    nickname.Focus(); return;
                }
                if (target != null) { await cloud.JoinAsync(nickname.Text, input.Text, target.Id); SelectRoom(target.Id, false); }
                else { var room = await cloud.CreateAsync(nickname.Text, input.Text); invite = room.Id; SelectRoom(invite, false); }
                if (host.IsVisible) host.Close();
                if (welcome != null) FinishWelcome(); else Publish();
            }
            catch (Exception ex) { hint.Text = ErrorText(ex); }
            finally { host.IsEnabled = true; }
            if (invite != null && !leaving) Invite(invite);
        }
        Reset(); input.TextChanged += (_, _) => Reset();
        host.ContentRendered += (_, _) => input.Focus();
        return Col(Center(Box(Sym("\uE716", 24, Accent), Quiet, 16, 14)),
            Place(Center(Txt(join ? "스터디방 참여" : "새 스터디방", 22, true)), 0, 14, 0, 6), Center(subtitle),
            Place(Txt(join ? "초대 코드" : "방 이름", 13, true), 0, 20, 0, 7), input, Place(preview, 0, 10),
            Place(Txt("내 닉네임", 13, true), 0, 8, 0, 7), nickname,
            Place(HelpText("닉네임, 공부 상태, 오늘과 이번 주 공부 시간, 티어를 공유해요.\n앱과 사이트, 대화 제목은 공유하지 않아요."), 0, 12),
            hint, Place(Center(Row(Cmd("취소", host.Close, false), Place(area, 8))), 0, 19));
    }
    void Manage(string id) => RoomActions(id, false);
    void Invite(string id) => RoomActions(id, true);
    void RoomActions(string id, bool invite)
    {
        if (!HasService()) return;
        var host = Dialog(invite ? "멤버 초대" : "스터디방 멤버", 408);
        var hint = Txt("", 13, false, WarningInk, true);
        async Task Run(Func<Task> action)
        {
            if (!host.IsEnabled) return;
            host.IsEnabled = false;
            try { await action(); hint.Text = ""; if (host.IsVisible) Refresh(); }
            catch (Exception e) { if (host.IsVisible) Refresh(); hint.Text = ErrorText(e); }
            finally { host.IsEnabled = true; }
        }
        void Refresh()
        {
            var state = Roster;
            if (state.Rooms.FirstOrDefault(r => r.Id == id) is not { } room) { if (host.IsVisible) host.Close(); return; }
            bool owner = state.Me == room.Owner;
            var content = Col(Txt(room.Name, 20, true), Rule(14));
            if (invite)
            {
                if (!owner && !room.AllowInvites) content.Children.Add(HelpText("방장만 초대할 수 있어요."));
                else if (room.Code is { Length: 8 } code && room.ExpiresAt is { } until && until > DateTimeOffset.UtcNow)
                {
                    var field = code.Insert(4, "-");
                    content.Children.Add(Center(Txt(field, 30, true, Accent)));
                    content.Children.Add(Place(Center(HelpText($"이 PC 시간으로 {until.ToLocalTime():M월 d일 HH:mm}까지 유효해요.")), 0, 8, 0, 18));
                    content.Children.Add(Center(Cmd("코드 복사", () =>
                    {
                        if (until <= DateTimeOffset.UtcNow) { Refresh(); return; }
                        try { Clipboard.SetText(field); hint.Text = "클립보드에 복사했어요."; } catch (System.Runtime.InteropServices.ExternalException) { hint.Text = "복사할 수 없어요. 코드를 직접 입력해 주세요."; }
                    }, true, "\uE8C8")));
                    content.Children.Add(Center(Link("코드 만료시키기", () => _ = Run(() => cloud!.RevokeAsync(id)), Muted)));
                }
                else content.Children.Add(Center(Cmd("초대 코드 만들기", () => _ = Run(() => cloud!.InviteAsync(id)))));
            }
            else
            {
                content.Children.Add(Pair(Txt(state.Name + "  (나)", 14, true), HelpText(owner ? "방장" : "멤버")));
                foreach (var p in state.InRoom(id))
                {
                    var peer = p;
                    var right = owner ? Link("내보내기", () =>
                    {
                        if (MessageBox.Show(host, peer.Name + "님을 이 방에서 내보낼까요?", room.Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                            _ = Run(() => cloud!.RemoveAsync(id, peer.Id));
                    }, WarningInk) : (FrameworkElement)HelpText(p.Id == room.Owner ? "방장" : "멤버");
                    content.Children.Add(Place(Pair(Txt(p.Name, 14, true), right), 0, 5));
                }
                content.Children.Add(Rule());
                if (owner) content.Children.Add(Check("멤버도 초대할 수 있어요", room.AllowInvites, allow => _ = Run(() => cloud!.PolicyAsync(id, allow))));
                else content.Children.Add(Link("방 나가기", () =>
                {
                    if (MessageBox.Show(host, "이 방의 멤버와 공부 상태 공유를 중단할까요?", room.Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes)
                        _ = Run(() => cloud!.LeaveAsync(id));
                }, WarningInk));
            }
            var feedback = Txt(hint.Text, 13, false, WarningInk, true); hint = feedback;
            host.Content = Scroll(Box(Col(content, Place(hint, 0, 8), Place(Center(Cmd("닫기", host.Close, false)), 0, 12)), Paper, 0, 22));
        }
        Refresh();
        if (host.Content != null) host.ShowDialog();
    }
}
