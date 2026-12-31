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
    static readonly FontFamily Symbols = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    // The UI thread only needs the app palette. Key by the resolved color so
    // light and dark variants can safely share the same frozen brush cache.
    static readonly Dictionary<uint, SolidColorBrush> Palette = [];
    public static SolidColorBrush Paint(uint a, uint b = 0)
    {
        var rgb = Dark && b != 0 ? b : a;
        if (Palette.TryGetValue(rgb, out var brush)) return brush;
        brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        if (Palette.Count < 128) Palette.Add(rgb, brush);
        return brush;
    }
    public static Brush Paper => Paint(0xffffff, 0x1c1d21);
    public static Brush Rail => Paint(0xf7f7f8, 0x161618);
    public static Brush Quiet => Paint(0xf2f2f3, 0x303136);
    public static Brush Pick => Paint(0xe8e8eb, 0x2c2c30);
    public static Brush Ink => Paint(0x1c1d21, 0xf5f6f8);
    public static Brush Muted => Paint(0x63646c, 0xadaeb6);
    public static Brush Stroke => Paint(0xe8e8eb, 0x36363c);
    public static Brush Accent => Paint(0x504ee3, 0xa2a4ff);
    public static Brush Strong => Paint(0x504ee3, 0x5755d7);
    public static Brush Grass => Paint(0x08734f, 0x68d9b0);
    public static Brush WarningInk => Paint(0xb83e34, 0xff9186);
    public static string Duration(int mins) => mins >= 60 ? $"{mins / 60}시간" + (mins % 60 == 0 ? "" : $" {mins % 60:00}분") : $"{Math.Max(0, mins)}분";
    public static string Brief(long ms) => ms > 0 && ms < 60_000 ? "1분 미만" : Duration((int)(ms / 60_000));
    public static string KindLabel(StudyKind k) => k switch { StudyKind.Study => "공부", StudyKind.Distract => "제외", StudyKind.Unclear => "미분류", _ => "자리 비움" };
    public static readonly System.Globalization.CultureInfo Korean = System.Globalization.CultureInfo.GetCultureInfo("ko-KR");
    public static string FullDate(DateOnly d) => d.ToString("M월 d일 dddd", Korean);
    public static string SpanText(DateOnly a, DateOnly b) => a.Year != b.Year ? $"{a:yyyy년 M월 d일} – {b:yyyy년 M월 d일}" : $"{a:M월 d일} – " + b.ToString(a.Month == b.Month ? "d일" : "M월 d일", Korean);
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
        var s = Txt(glyph, size, false, color); s.FontFamily = Symbols;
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
    // Keep the native viewer, scroll commands and thumb. Only the vertical
    // bar's paint changes, and Windows retains control in high contrast.
    private sealed class MeterScrollViewer : ScrollViewer
    {
        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            if (Dark && !SystemParameters.HighContrast &&
                GetTemplateChild("PART_VerticalScrollBar") is ScrollBar bar)
                bar.Template = DarkBar.Value;
        }
    }

    static readonly Lazy<ControlTemplate> DarkBar = new(() => (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate TargetType="ScrollBar" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
          <ControlTemplate.Resources>
            <Style x:Key="Step" TargetType="RepeatButton">
              <Setter Property="Focusable" Value="False"/>
              <Setter Property="Template">
                <Setter.Value>
                  <ControlTemplate TargetType="RepeatButton">
                    <Border x:Name="hit" Background="Transparent" CornerRadius="4">
                      <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                    </Border>
                    <ControlTemplate.Triggers>
                      <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="hit" Property="Background" Value="#36363C"/></Trigger>
                      <Trigger Property="IsPressed" Value="True"><Setter TargetName="hit" Property="Background" Value="#4A4A52"/></Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Setter.Value>
              </Setter>
            </Style>
          </ControlTemplate.Resources>
          <Grid Background="Transparent">
            <Grid.RowDefinitions>
              <RowDefinition Height="Auto"/>
              <RowDefinition/>
              <RowDefinition Height="Auto"/>
            </Grid.RowDefinitions>
            <RepeatButton Style="{StaticResource Step}" Command="{x:Static ScrollBar.LineUpCommand}"
                          Height="{DynamicResource {x:Static SystemParameters.VerticalScrollBarButtonHeightKey}}">
              <Path Data="M0,4 L4,0 8,4" Stroke="#B8BAC4" StrokeThickness="1.25" StrokeLineJoin="Round"/>
            </RepeatButton>
            <Track Grid.Row="1" x:Name="PART_Track" Orientation="Vertical" IsDirectionReversed="True">
              <Track.DecreaseRepeatButton>
                <RepeatButton Style="{StaticResource Step}" Command="{x:Static ScrollBar.PageUpCommand}"/>
              </Track.DecreaseRepeatButton>
              <Track.Thumb>
                <Thumb Focusable="False">
                  <Thumb.Template>
                    <ControlTemplate TargetType="Thumb">
                      <Border Background="Transparent" Padding="4,0">
                        <Border x:Name="grip" Background="#787A84" CornerRadius="5"/>
                      </Border>
                      <ControlTemplate.Triggers>
                        <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="grip" Property="Background" Value="#A2A4AE"/></Trigger>
                        <Trigger Property="IsDragging" Value="True"><Setter TargetName="grip" Property="Background" Value="#C6C8D1"/></Trigger>
                      </ControlTemplate.Triggers>
                    </ControlTemplate>
                  </Thumb.Template>
                </Thumb>
              </Track.Thumb>
              <Track.IncreaseRepeatButton>
                <RepeatButton Style="{StaticResource Step}" Command="{x:Static ScrollBar.PageDownCommand}"/>
              </Track.IncreaseRepeatButton>
            </Track>
            <RepeatButton Grid.Row="2" Style="{StaticResource Step}" Command="{x:Static ScrollBar.LineDownCommand}"
                          Height="{DynamicResource {x:Static SystemParameters.VerticalScrollBarButtonHeightKey}}">
              <Path Data="M0,0 L4,4 8,0" Stroke="#B8BAC4" StrokeThickness="1.25" StrokeLineJoin="Round"/>
            </RepeatButton>
          </Grid>
        </ControlTemplate>
        """));

    public static ScrollViewer Scroll(UIElement child, double max = double.PositiveInfinity) =>
        new MeterScrollViewer()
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
    // BitmapImage defaults to the first ICO entry (16px). Keep a full-resolution
    // frame for WPF scaling, and the original multiresolution icon for Explorer.
    static readonly Lazy<BitmapFrame> IconFrame = new(() =>
    {
        var frames = new IconBitmapDecoder(new Uri("pack://application:,,,/Assets/StudyMeter.ico"),
            BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames;
        var frame = frames.MaxBy(f => f.PixelWidth)!;
        if (frame.CanFreeze) frame.Freeze();
        return frame;
    });
    public static BitmapFrame ApplicationIcon => IconFrame.Value;
    public static Image AppMark(double size)
    {
        var image = new Image { Source = ApplicationIcon, Width = size, Height = size, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    static readonly ControlTemplate SwitchSkin = (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate TargetType="CheckBox" xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
          <Border Name="focus" CornerRadius="7" Padding="1" BorderBrush="Transparent" BorderThickness="1" Background="Transparent">
            <DockPanel LastChildFill="True">
              <Border Name="track" DockPanel.Dock="Right" Background="{TemplateBinding Background}" Width="33" Height="20" CornerRadius="10">
                <Ellipse Name="knob" Fill="White" Width="16" Height="16" HorizontalAlignment="Left" Margin="2,0"/>
              </Border>
              <ContentPresenter Margin="{TemplateBinding Padding}" VerticalAlignment="Center"/>
            </DockPanel>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsChecked" Value="True">
              <Setter TargetName="track" Property="Background" Value="{Binding Foreground, RelativeSource={RelativeSource TemplatedParent}}"/>
              <Setter TargetName="knob" Property="HorizontalAlignment" Value="Right"/>
            </Trigger>
            <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="focus" Property="BorderBrush" Value="#8385F0"/></Trigger>
            <Trigger Property="IsPressed" Value="True"><Setter TargetName="track" Property="Opacity" Value=".75"/></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value=".55"/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);
    public static CheckBox Check(string label, bool value, Action<bool> changed)
    {
        var c = new CheckBox
        {
            Content = label == "" ? null : Txt(label, 13.5, true, Ink, true),
            Template = SwitchSkin,
            Background = Paint(0xcacbd1, 0x585960),
            Foreground = Strong,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            IsChecked = value,
            VerticalContentAlignment = VerticalAlignment.Center,
            MinHeight = 32,
            Padding = new Thickness(0, 0, label == "" ? 0 : 12, 0),
            Cursor = Cursors.Hand
        };
        if (label.Length > 0) AutomationProperties.SetName(c, label);
        c.Click += (_, _) => changed(c.IsChecked == true); return c;
    }
    // Keep one full-resolution source per grade. Each view owns its Image.
    static readonly BitmapImage?[] CrestSources = new BitmapImage?[StudyTier.Names.Length];
    public static FrameworkElement Crest(StudyTier tier, double w)
    {
        if (CrestSources[tier.Index] is not { } source)
        {
            source = new BitmapImage();
            source.BeginInit();
            source.CacheOption = BitmapCacheOption.OnLoad;
            source.UriSource = new Uri($"pack://application:,,,/Assets/TierCrests/{tier.Grade.ToLowerInvariant()}.png");
            source.EndInit();
            source.Freeze();
            CrestSources[tier.Index] = source;
        }
        return new Image { Source = source, Width = w, Height = w, Stretch = Stretch.Uniform };
    }
    public static string ErrorText(Exception ex) => ex switch
    {
        RoomException => ex.Message,
        IOException or UnauthorizedAccessException => "파일을 열 수 없어요. 저장 공간과 폴더 권한을 확인해 주세요.",
        ArgumentException => "입력 내용을 확인해 주세요.",
        _ => "요청을 처리하지 못했어요. 잠시 후 다시 시도해 주세요."
    };
}
