using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace GlyphSetup;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        bool uninstall = args.Any(a => a.Equals("/uninstall", StringComparison.OrdinalIgnoreCase));
        if (uninstall && Setup.RelaunchFromTempIfNeeded(args)) return;
        Setup.WaitForParent(args);
        Setup.Log("start " + string.Join(" ", args));
        bool silent = args.Any(a => a.Equals("/silent", StringComparison.OrdinalIgnoreCase));
        // the plain uninstaller (no payload) opened directly also offers removal
        if (!uninstall && Setup.FindPayload() == null) uninstall = true;
        // the full setup decides by itself: not installed -> install, installed -> uninstall (with "reinstall instead");
        // /install forces installing
        if (!uninstall && !silent && Setup.IsInstalled && !args.Any(a => a.Equals("/install", StringComparison.OrdinalIgnoreCase))) uninstall = true;
        // /silent: no window (keeps user data on uninstall, no desktop shortcut on install); exit code 1 on failure
        if (silent)
        {
            try { if (uninstall) Setup.Uninstall(false, (_, _) => { }); else Setup.Install(false, (_, _) => { }); }
            catch (Exception e) { Setup.Log("failed: " + e.Message); Environment.Exit(1); }
            return;
        }
        new Application().Run(new SetupWindow(uninstall));
    }
}

/// <summary>
/// The setup window: as simple as Orbit's setup (one rounded card, logo on top, two buttons) with a terminal
/// touch: a monospaced heading with a blinking block cursor, an [x] check box, a progress bar made of block
/// characters and a "> " status line. Black, greys and white only. Built in code to keep the setup one file.
/// </summary>
class SetupWindow : Window
{
    static readonly FontFamily Mono = new("Cascadia Mono, Cascadia Code, Consolas");
    static SolidColorBrush Grey(byte v, byte a = 255) { var b = new SolidColorBrush(Color.FromArgb(a, v, v, v)); b.Freeze(); return b; }
    static readonly Brush Card = Grey(0x12), White = Grey(0xF2), Text = Grey(0xC8), Dim = Grey(0x86), Muted = Grey(0x5A), Track = Grey(0x2E);
    const int BarCells = 28;

    readonly bool uninstall;
    readonly TextBlock status = new() { FontFamily = Mono, FontSize = 11.5, Foreground = Dim, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    readonly TextBlock bar = new() { FontFamily = Mono, FontSize = 13, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 16, 0, 0), Visibility = Visibility.Collapsed };
    readonly TextBlock option = new() { FontFamily = Mono, FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center, Cursor = Cursors.Hand };
    // block cursor as tall as the capitals, standing on the baseline
    readonly Border cursor = new() { Width = 11, Height = 17, Background = White, Margin = new Thickness(4, 0, 0, 0) };
    readonly Button primary, secondary;
    string optionText = "";
    bool optionOn, finished, busy, optionHover;
    double shown, target;
    TextBlock? reinstallLink;

    public SetupWindow(bool uninstall)
    {
        this.uninstall = uninstall;
        Title = uninstall ? "Uninstall glyph" : "glyph setup";
        Width = 440; SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
        Foreground = White;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/glyph.ico")); } catch { }

        var logo = new Image { Width = 92, Height = 92, Margin = new Thickness(0, 6, 0, 14), HorizontalAlignment = HorizontalAlignment.Center };
        try { logo.Source = new BitmapImage(new Uri("pack://application:,,,/glyph-logo.png")); } catch { }
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);

        // heading like a terminal prompt: "install glyph▌"
        bool update = !uninstall && Setup.IsInstalled;
        var heading = new TextBlock { FontFamily = Mono, FontSize = 24, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center, Foreground = White };
        heading.Inlines.Add(new Run(uninstall ? "uninstall glyph" : update ? "update glyph" : "install glyph"));
        heading.Inlines.Add(new InlineUIContainer(cursor) { BaselineAlignment = BaselineAlignment.Baseline });
        var blink = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(530) };
        blink.Tick += (_, _) => cursor.Opacity = cursor.Opacity > 0 ? 0 : 1;
        blink.Start();

        var sub = new TextBlock
        {
            Text = uninstall ? "glyph will be removed and your own\nwallpaper comes back."
                             : "Animated ASCII wallpapers for your desktop.\nInstalls for your user, no admin rights needed.",
            FontSize = 13, Foreground = Dim, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 20)
        };

        optionText = uninstall ? "also remove settings and scans" : "desktop shortcut";
        optionOn = !uninstall;
        option.MouseLeftButtonUp += (_, _) => { if (!busy && !finished) { optionOn = !optionOn; DrawOption(); } };
        option.MouseEnter += (_, _) => { optionHover = true; DrawOption(); };
        option.MouseLeave += (_, _) => { optionHover = false; DrawOption(); };
        DrawOption();

        primary = MakeButton(uninstall ? "uninstall" : update ? "update" : "install", true);
        secondary = MakeButton("cancel", false);
        primary.Click += async (_, _) => await PrimaryAsync();
        secondary.Click += (_, _) => Close();
        var buttons = new UniformGrid { Columns = 2, Margin = new Thickness(0, 22, 0, 0) };
        secondary.Margin = new Thickness(0, 0, 6, 0); primary.Margin = new Thickness(6, 0, 0, 0);
        buttons.Children.Add(secondary); buttons.Children.Add(primary);

        var close = new Button { Content = "×", FontFamily = Mono, FontSize = 16, Width = 32, Height = 32, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Foreground = Dim, Template = CloseTemplate(), ToolTip = "Close", Cursor = Cursors.Hand };
        close.Click += (_, _) => { if (!busy) Close(); };

        var stack = new StackPanel { Margin = new Thickness(34, 26, 34, 26) };
        foreach (UIElement e in new UIElement[] { logo, heading, sub, option, bar, status, buttons }) stack.Children.Add(e);
        // the full setup on an installed PC: removal first, reinstalling/updating one click away
        if (uninstall && Setup.FindPayload() != null)
        {
            var reinstall = new TextBlock { Text = "reinstall / update instead", FontFamily = Mono, FontSize = 11.5, Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0), Cursor = Cursors.Hand };
            reinstall.MouseEnter += (_, _) => reinstall.Foreground = Text;
            reinstall.MouseLeave += (_, _) => reinstall.Foreground = Muted;
            reinstall.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (busy) return;
                System.Diagnostics.Process.Start(Setup.SelfPath, "/install");
                Close();
            };
            stack.Children.Add(reinstall);
            reinstallLink = reinstall;
        }

        var root = new Grid();
        root.Children.Add(stack);
        root.Children.Add(close);
        close.Margin = new Thickness(0, 12, 12, 0);

        Content = new Border
        {
            CornerRadius = new CornerRadius(24),
            Background = Card,
            Margin = new Thickness(18),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 36, ShadowDepth = 8, Direction = 270, Opacity = .55 },
            Child = root
        };
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch { } };
        Closing += (_, e) => { if (busy) e.Cancel = true; };
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !busy) Close(); };

        // the block bar eases toward the reported progress
        var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        tick.Tick += (_, _) =>
        {
            if (bar.Visibility != Visibility.Visible || shown == target) return;
            shown += (target - shown) * 0.2;
            if (Math.Abs(target - shown) < 0.002) shown = target;
            DrawBar();
        };
        tick.Start();
    }

    void DrawOption()
    {
        option.Inlines.Clear();
        option.Inlines.Add(new Run(optionOn ? "[x] " : "[ ] ") { Foreground = optionOn ? White : Dim });
        option.Inlines.Add(new Run(optionText) { Foreground = optionHover && !busy ? White : Text });
        option.Opacity = busy ? 0.5 : 1;
    }

    void DrawBar()
    {
        int full = (int)Math.Round(shown * BarCells);
        bar.Inlines.Clear();
        bar.Inlines.Add(new Run(new string('█', full)) { Foreground = White });
        bar.Inlines.Add(new Run(new string('░', BarCells - full)) { Foreground = Track });
        bar.Inlines.Add(new Run($" {(int)Math.Round(shown * 100),3}%") { Foreground = Dim });
    }

    async Task PrimaryAsync()
    {
        if (finished)
        {
            if (!uninstall) Setup.Launch();
            Close();
            return;
        }
        busy = true;
        if (reinstallLink != null) reinstallLink.Visibility = Visibility.Collapsed;
        primary.IsEnabled = secondary.IsEnabled = false;
        DrawOption();
        bar.Visibility = Visibility.Visible;
        target = shown = 0; DrawBar();
        bool flag = optionOn;
        void Report(double p, string text) => Dispatcher.Invoke(() => { status.Text = "> " + text.ToLowerInvariant(); target = Math.Max(target, p); });
        try
        {
            if (uninstall) await Task.Run(() => Setup.Uninstall(flag, Report));
            else await Task.Run(() => Setup.Install(flag, Report));
            finished = true;
            status.Foreground = Text;
            primary.Content = uninstall ? "close" : "open glyph";
            secondary.Content = "close";
            secondary.IsEnabled = !uninstall;
            secondary.Visibility = uninstall ? Visibility.Hidden : Visibility.Visible;
        }
        catch (Exception ex)
        {
            status.Text = "> " + (uninstall ? "uninstall failed: " : "installation failed: ") + ex.Message;
            primary.Content = "try again";
            secondary.IsEnabled = true;
        }
        busy = false;
        DrawOption();
        primary.IsEnabled = true;
    }

    static Button MakeButton(string text, bool primary) => new()
    {
        Content = text, Height = 40, FontFamily = Mono, FontSize = 13.5, FontWeight = primary ? FontWeights.Bold : FontWeights.Normal,
        Foreground = primary ? Grey(0x12) : Text,
        Background = primary ? Grey(0xF2) : Grey(255, 0x16),
        Template = ButtonTemplate(), Cursor = Cursors.Hand
    };

    // rounded but not a pill: a little closer to a terminal's blocks
    static ControlTemplate ButtonTemplate()
    {
        var t = new ControlTemplate(typeof(Button));
        var b = new FrameworkElementFactory(typeof(Border), "b");
        b.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        b.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        b.AppendChild(cp);
        t.VisualTree = b;
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(UIElement.OpacityProperty, .85));
        var off = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        off.Setters.Add(new Setter(UIElement.OpacityProperty, .4));
        t.Triggers.Add(hover); t.Triggers.Add(off);
        return t;
    }

    static ControlTemplate CloseTemplate()
    {
        var t = new ControlTemplate(typeof(Button));
        var b = new FrameworkElementFactory(typeof(Border), "b");
        b.SetValue(Border.CornerRadiusProperty, new CornerRadius(16));
        b.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        b.AppendChild(cp);
        t.VisualTree = b;
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Border.BackgroundProperty, Grey(255, 0x1E), "b"));
        t.Triggers.Add(hover);
        return t;
    }
}
