using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Controls.Primitives;
using static StudyMeter.UI;

namespace StudyMeter;

// The Windows runner exercises real WPF views with isolated sample data.
// This path never starts acquisition, contacts a room or opens the user's history.
internal sealed partial class Desk
{
    internal static int CheckUI(string folder)
    {
        var scratch=Directory.CreateTempSubdirectory("StudyMeter-check-");
        Directory.CreateDirectory(folder);
        try{
            System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
            SensorChecks.Run();
            var window=new Desk(scratch.FullName,true);
            window.ShowInTaskbar=false;
            window.WindowStartupLocation=WindowStartupLocation.Manual;
            window.Left=-10000;
            window.Show();
            window.Exercise(folder);
            window.Close();
            File.WriteAllText(Path.Combine(folder,"PASS.txt"),"WPF, protected local history, sensor rules, tray, navigation and room views passed.");
            return 0;
        }catch(Exception e){
            File.WriteAllText(Path.Combine(folder,"failure.txt"),e.ToString());return 1;
        }finally{scratch.Delete(true);}
    }
    void Exercise(string destination)
    {
        void Require(bool value,string check){if(!value)throw new InvalidOperationException(check);}
        void Shot(string name,FrameworkElement? element=null,int width=0,int height=0){
            var target=element??shell;
            if(element!=null){
                element.Measure(new Size(width,height>0?height:double.PositiveInfinity));
                if(height==0)height=(int)Math.Ceiling(element.DesiredSize.Height);
                element.Arrange(new Rect(0,0,width,height));
            }
            target.UpdateLayout();
            int x=(int)Math.Ceiling(target.ActualWidth),y=(int)Math.Ceiling(target.ActualHeight);
            Require(x>100&&y>50&&x<4000&&y<5000,name);
            var b=new RenderTargetBitmap(x,y,96,96,PixelFormats.Pbgra32);
            b.Render(target);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(b));
            using var dest=File.Create(Path.Combine(destination,name+".png"));png.Save(dest);
            Require(dest.Length>900,"empty screen "+name);
        }
        Dark=false;
        Draw();Shot("empty");
        for(int i=0;i<4;i++){welcome=i;Draw();Shot($"intro-{i+1}");}
        welcome=null;
        var sessions=new StudySample[]{new("ChatGPT",ChatTitle:"트랜잭션 격리 수준"),new("Google Chrome","codetree.ai"),
            new("Windows Terminal"),new("Google Chrome","uricpa.com"),new("Google Chrome","github.com"),
            new("ChatGPT", ChatTitle:"재고 캐시 업데이트")};
        for(int offset=6;offset>=0;offset--){
            DateOnly date=today.AddDays(-offset);
            var start=new DateTimeOffset(date.ToDateTime(new TimeOnly(offset%2==1?8:10,15)),TimeSpan.FromHours(9));
            var end=offset==0?318:offset%2==1?486:188;
            for(int i=0;i<=end*4;i++){
                var when=start.AddSeconds(15*i);
                store.Tick(i==end*4?null:sessions[Math.Min(sessions.Length-1,i*sessions.Length/(end*4))],when,when.ToUnixTimeMilliseconds());
            }
        }
        var stats=store.Day(today);
        Require(stats.Chats.Count==2&&stats.Minutes>=100,"Chat time by title");
        store.Flush();
        using(var reopened=new StudyStore(Path.Combine(folder,"History"),Launcher.Protect,Launcher.Read))
            Require(reopened.Day(today).Chats.SequenceEqual(stats.Chats),"protected title recovery");
        var peers=new RoomPeer[]{
            new("a","하린",376,1865,719_567_000,"study",35,DateTimeOffset.UtcNow),
            new("b","유진",254,1504,108_000_000,"rest",null,DateTimeOffset.UtcNow),
            new("c","지우",130,1222,423_000_000,"study",24,DateTimeOffset.UtcNow)};
        fixture=new RoomState("민서","my",[new("1","아침 스터디","my",["my","a","b","c"],true),
            new("2","알고리즘","c",["my","a","c"],false),new("3","자격증","b",["my","b"],true)],peers);
        Require(Roster.Count==2&&Roster.InRoom("3").Count==1,"unique members");
        prefs.Running=true;
        store.Tick(sessions[0]);
        foreach(int count in new[]{0,1,9,10,22})for(int i=0;i<3;i++){
            using var icon=TrayImage(count,true,i);
            Require(icon.Handle!=0,"tray");
        }
        foreach(bool dark in new[]{false,true}){
            Dark=dark;
            string theme=dark?"dark":"light";
            foreach(var size in new[]{(1060,746),(820,540),(1366,868)}){
                Width=size.Item1;Height=size.Item2;UpdateLayout();
                for(page=0;page<3;page++){
                    Draw();Shot($"{theme}-{size.Item1}-{page}");
                }
            }
            page=0;
            foreach(var r in fixture.Rooms){
                SelectRoom(r.Id,true);SelectRoom(r.Id,false);
                Require(menuRoom==r.Id&&prefs.Room==r.Id,"room selection");
                weekRanks=!weekRanks;Draw();UpdateLayout();
            }
            SelectRoom(null,true);SelectRoom("1",false);
            Shot(theme+"-tray",TrayPanel(),320);
            Shot(theme+"-tier",Box(TierView(),Paper,0,20),448);
            Shot(theme+"-settings",SettingsView(this),470);
            Shot(theme+"-alerts",RoomPreferencesView(this),436);
            Shot(theme+"-rules",SitesView(this),464);
            Shot(theme+"-minutes",MinuteView(day),556);
            Shot(theme+"-edit",EditView(this,day,stats.Activities.First(a=>!a.IsChat)),424);
            Shot(theme+"-create",Box(RoomFormView(this,false),Paper,0,24),408);
            Shot(theme+"-join",Box(RoomFormView(this,true),Paper,0,24),408);
        }
        for(int i=0;i<30;i++){
            railHidden=i%2==0;page=i%3;Draw();UpdateLayout();
            Require(shell.Children.Count==(railHidden?1:2),"sidebar switch");
        }
    }
}
