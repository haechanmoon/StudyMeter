using System.Windows.Controls.Primitives;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using Microsoft.Win32;
namespace StudyMeter;

internal static class UI
{
    public static bool Dark = IsDark();
    public static bool IsDark() => Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;
    public static readonly FontFamily Face = new(new Uri("pack://application:,,,/"), "./Assets/Fonts/#Pretendard, Segoe UI, Malgun Gothic");
    public static SolidColorBrush Paint(uint a, uint b = 0)
    {
        var rgb = Dark && b != 0 ? b : a;
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }
    public static Brush Paper => Paint(0xffffff, 0x1d1e22);
    public static Brush Rail => Paint(0xf7f7f8, 0x161618);
    public static Brush Quiet => Paint(0xf4f4f6, 0x27282c);
    public static Brush Pick => Paint(0xe8e8eb, 0x2c2c30);
    public static Brush Ink => Paint(0x1c1c20, 0xf6f6f8);
    public static Brush Muted => Paint(0x63646e, 0xb3b3bc);
    public static Brush Stroke => Paint(0xdfdfe3, 0x3b3c40);
    public static Brush Accent => Paint(0x504ee3, 0xa2a4ff);
    public static Brush Strong => Paint(0x504ee3, 0x5953de);
    public static Brush Grass => Paint(0x087353, 0x63d5ae);
    public static Brush WarningInk => Paint(0xb83e34, 0xff9186);
    public static string Duration(int mins) => mins >= 60 ? $"{mins / 60}시간" + (mins % 60 == 0 ? "" : $" {mins % 60:00}분") : $"{Math.Max(0, mins)}분";
    public static string Brief(long ms) => ms > 0 && ms < 60_000 ? "1분 미만" : Duration((int)(ms / 60_000));
    public static string KindLabel(StudyKind k) => k switch { StudyKind.Study => "공부", StudyKind.Distract => "제외", StudyKind.Unclear => "미분류", _ => "자리 비움" };
    public static readonly System.Globalization.CultureInfo Korean = System.Globalization.CultureInfo.GetCultureInfo("ko-KR");
    public static string FullDate(DateOnly d) => d.ToString("M월 d일 dddd", Korean);
    public static string SpanText(DateOnly a, DateOnly b) => $"{a:M월 d일} – " + b.ToString(a.Month == b.Month ? "d일" : "M월 d일", Korean);
    public static int HourIndex => (DateTimeOffset.UtcNow.Hour + 4) % 24;
    public static bool Motion => SystemParameters.ClientAreaAnimation;
    public static void Fade(UIElement e, double seconds = .18)
    {
        if (Motion) e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(seconds)) { FillBehavior = FillBehavior.Stop });
    }
    public static T Place<T>(T e, double l = 0, double t = 0, double r = 0, double b = 0) where T : FrameworkElement
    { e.Margin = new(l, t, r, b); return e; }
    public static T Center<T>(T e) where T : FrameworkElement
    { e.HorizontalAlignment = HorizontalAlignment.Center; e.VerticalAlignment = VerticalAlignment.Center; return e; }
    public static TextBlock Txt(string text, double size = 14, bool bold = false, Brush? color = null, bool wrap = false)
    {
        var t = new TextBlock
        {
            Text = text,
            FontSize = size,
            FontFamily = Face,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = color ?? Ink,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis
        };
        if (wrap) t.LineHeight = Math.Ceiling(size * 1.45);
        return t;
    }
    public static TextBlock Sym(string glyph, double size = 15, Brush? color = null)
    {
        var s = Txt(glyph, size, false, color); s.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        s.TextAlignment = TextAlignment.Center; s.Width = size + 3;
        return s;
    }
    public static StackPanel Col(params UIElement?[] items)
    {
        var p = new StackPanel(); foreach (var item in items) if (item != null) p.Children.Add(item); return p;
    }
    public static StackPanel Row(params UIElement?[] items)
    { var p = Col(items); p.Orientation = Orientation.Horizontal; p.VerticalAlignment = VerticalAlignment.Center; return p; }
    public static Grid Pair(UIElement left, UIElement right, double gap = 10, bool fixedLeft = false)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new() { Width = fixedLeft ? GridLength.Auto : new(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new() { Width = new(gap) });
        grid.ColumnDefinitions.Add(new() { Width = fixedLeft ? new(1, GridUnitType.Star) : GridLength.Auto });
        Grid.SetColumn(right, 2); grid.Children.Add(left); grid.Children.Add(right); return grid;
    }
    public static Grid Split(UIElement left, UIElement right, double gap = 20, double share = .5)
    {
        var g = Pair(left, right, gap); g.ColumnDefinitions[0].Width = new(share, GridUnitType.Star);
        g.ColumnDefinitions[2].Width = new(1 - share, GridUnitType.Star); return g;
    }
    public static Border Box(UIElement? body, Brush? fill = null, double radius = 12, double padding = 0, Brush? line = null) =>
        new()
        {
            Child = body,
            CornerRadius = new(radius),
            Padding = new(padding),
            Background = fill ?? Brushes.Transparent,
            BorderBrush = line ?? Brushes.Transparent,
            BorderThickness = new(line == null ? 0 : 1)
        };
    public static Border Card(UIElement body, double pad = 18) => Box(body, Paper, 15, pad, Stroke);
    public static Border Rule(double y = 10) => new() { Height = 1, Background = Stroke, Margin = new(0, y, 0, y) };
    public static ScrollViewer Scroll(UIElement child, double max = double.PositiveInfinity) =>
        new()
        {
            Content = child,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = max,
            PanningMode = PanningMode.VerticalOnly
        };
    static readonly ControlTemplate ButtonSkin = (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate TargetType="Button" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
         <Border Background="{TemplateBinding Background}" CornerRadius="8" Padding="{TemplateBinding Padding}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1">
           <Grid>
            <ContentPresenter HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="Center"/>
            <Border Name="shade" Margin="0" CornerRadius="6" IsHitTestVisible="False"/>
           </Grid>
         </Border>
         <ControlTemplate.Triggers>
          <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="shade" Property="Background" Value="#13787894"/></Trigger>
          <Trigger Property="IsKeyboardFocused" Value="True"><Setter Property="BorderBrush" Value="#8385F0"/></Trigger>
          <Trigger Property="IsPressed" Value="True"><Setter TargetName="shade" Property="Background" Value="#31787894"/></Trigger>
          <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value=".44"/></Trigger>
         </ControlTemplate.Triggers>
        </ControlTemplate>
        """);
    public static Button Btn(UIElement body, Action action, string label = "", Brush? bg = null, double height = 32, double pad = 7, bool stretch = false)
    {
        var b = new Button
        {
            Content = body,
            Height = height,
            Background = bg ?? Brushes.Transparent,
            BorderBrush = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Template = ButtonSkin,
            Padding = new(pad, 0, pad, 0),
            HorizontalContentAlignment = stretch ? HorizontalAlignment.Stretch : HorizontalAlignment.Center
        };
        b.Click += (_, _) => action();
        if (label != "") { AutomationProperties.SetName(b, label); b.ToolTip = label; }
        return b;
    }
    public static Button Link(string name, Action click, Brush? color = null, double size = 13) => Btn(Txt(name, size, true, color ?? Accent), click, name);
    public static Button Cmd(string text, Action action, bool primary = true, string glyph = "", double height = 36)
    {
        var c = primary ? Brushes.White : Ink;
        var body = Box(Row(glyph == "" ? null : Place(Sym(glyph, 13, c), 0, 0, 6), Txt(text, 14, true, c)), primary ? Strong : Quiet, height / 2);
        body.Padding = new(17, 0, 17, 0); body.Height = height - 2;
        return Btn(body, action, text, null, height, 0);
    }
    public static Button IconBtn(string icon, string name, Action act, double size = 15) => Btn(Sym(icon, size, Muted), act, name, null, 30, 5);
    public static FrameworkElement Meter(double fraction, Brush? ink = null, double h = 4)
    {
        var g = new Grid { Height = h }; g.Children.Add(Box(null, Paint(0xdcdce4, 0x393940), h));
        var bar = Box(null, ink ?? Accent, h); bar.RenderTransform = new ScaleTransform(Math.Clamp(fraction, 0, 1), 1);
        g.Children.Add(bar); return g;
    }
    public static FrameworkElement Segment(string[] names, int picked, Action<int> choose)
    {
        var p = new UniformGrid { Rows = 1 };
        for (int i = 0; i < names.Length; i++)
        {
            int j = i;
            p.Children.Add(Btn(Txt(names[i], 12, i == picked, i == picked ? Ink : Muted), () => choose(j), names[i], i == picked ? Paper : null, 25, 3));
        }
        return Box(p, Pick, 8, 2);
    }
    public static TextBox Entry(string initial = "", int limit = 128)
    {
        var t = new TextBox
        {
            Text = initial,
            FontFamily = Face,
            FontSize = 14,
            MaxLength = limit,
            Padding = new(9, 6, 9, 6),
            VerticalContentAlignment = VerticalAlignment.Center,
            Foreground = Ink,
            Background = Paper,
            BorderBrush = Stroke,
            BorderThickness = new(1),
            CaretBrush = Ink,
            MinHeight = 37
        };
        t.Resources[typeof(Border)] = (Style)XamlReader.Parse("""
            <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Border">
            <Setter Property="CornerRadius" Value="9"/></Style>
            """);
        return t;
    }
    public static CheckBox Check(string label, bool value, Action<bool> changed)
    {
        var c = new CheckBox
        {
            Content = Txt(label, 14, true),
            IsChecked = value,
            VerticalContentAlignment = VerticalAlignment.Center,
            MinHeight = 32,
            Padding = new Thickness(6, 0, 0, 0),
            Cursor = Cursors.Hand
        };
        c.Click += (_, _) => changed(c.IsChecked == true); return c;
    }
    public static FrameworkElement Crest(StudyTier tier, double w)
    {
        var url = new Uri($"pack://application:,,,/Assets/TierCrests/{tier.Grade.ToLowerInvariant()}.png");
        return new Image { Source = new BitmapImage(url), Width = w, Height = w, Stretch = Stretch.Uniform };
    }
    public static string ErrorText(Exception ex) => ex switch
    {
        RoomException => ex.Message,
        IOException or UnauthorizedAccessException => "파일을 열 수 없어요. 저장 공간과 폴더 권한을 확인해 주세요.",
        ArgumentException => "입력 내용을 확인해 주세요.",
        _ => "요청을 처리하지 못했어요. 잠시 후 다시 시도해 주세요."
    };
}
