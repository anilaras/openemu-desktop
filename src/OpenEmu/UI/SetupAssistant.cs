using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using OpenEmu.Core;

namespace OpenEmu.UI;

/// <summary>
/// İlk açılıştaki kurulum asistanı (SetupAssistant.swift): açılış, hoş geldin, çekirdek seçimi, bitiş.
/// Orijinaldeki Quartz Composer animasyonunun yerinde logo ve yıldızlı bir geçiş vardır. Hiçbir çekirdek kullanıcı "Next" demeden indirilmez.
/// </summary>
public sealed class SetupAssistant : Panel
{
    readonly Action _done; readonly Panel _stage = new() { Width = 504, Height = 335, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly List<(CoreInfo Core, MacCheck Check)> _cores = new(); int _step; bool _requested; readonly DispatcherTimer _intro;
    static string O(string k) => L.T(k, "OEControls");

    public SetupAssistant(Action done)
    {
        _done = done; Children.Add(new Sky()); Children.Add(_stage); _stage.Transitions = new() { new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromSeconds(0.5) } }; _stage.Opacity = 0;
        // Her açık konsol için önerilen çekirdek işaretli gelir.
        var wanted = Systems.Enabled.Select(s => CoreStore.For(s).FirstOrDefault()).OfType<CoreInfo>().ToHashSet(); foreach (var c in CoreStore.Listed.Where(c => wanted.Contains(c)).Concat(CoreStore.Listed.Where(c => !wanted.Contains(c)))) _cores.Add((c, new MacCheck(c.Name, wanted.Contains(c) && !c.Installed, null) { IsEnabled = !c.Installed }));
        _intro = new(TimeSpan.FromSeconds(4), DispatcherPriority.Background, (_, _) => Begin()); _intro.Start(); PointerPressed += (_, _) => Begin(); Focusable = true; KeyDown += (_, e) => { if (e.Key is Key.Enter or Key.Space or Key.Escape) Begin(); };
    }
    void Begin() { if (_step != 0) return; _intro.Stop(); Go(1); }

    internal void Go(int step)
    {
        var back = step < _step; _step = step; if (step > 3) { _done(); return; }
        if (step == 3 && !_requested) { _requested = true; _ = CoreStore.InstallMany(_cores.Where(c => c.Check.On && !c.Core.Installed).Select(c => c.Core).ToList()); foreach (var c in _cores.Where(c => c.Check.On)) c.Check.IsEnabled = false; }
        if (step != 3) _requested = false;
        var c0 = new Canvas(); void Text(string s, double y, double size, FontWeight w) => c0.Children.Add(T.Block(s, size, w, Dk.B(0xEDEDED)).At(37, y, 430));
        switch (step)
        {
            case 1:
                Text(O("Welcome to OpenEmu!"), 40, 13, FontWeight.Bold); Text(O("An exciting world of video games is within your grasp. To help you get started, we’d like to ask you a few quick questions which will guide you through the following…\n\n• Ensure you are running the correct system plugins (cores)."), 64, 13, FontWeight.Normal); Text(O("Click on the ‘Next’ button to begin!"), 178, 13, FontWeight.Normal); break;
            case 2:
                Text(O("System Cores Installation"), 26, 13, FontWeight.Bold); Text(O("OpenEmu is modular, and thanks to the work of other great open source projects, it can emulate a wide variety of video game systems (‘cores’). A select few require you tick and confirm that you want to install and use them. Your favorite game systems and games may not run without these cores."), 48, 11.5, FontWeight.Normal);
                var rows = new StackPanel(); foreach (var (core, check) in _cores)
                {
                    if (check.Parent is Panel old) old.Children.Remove(check); var g = new Grid { ColumnDefinitions = new("185,*"), Height = 20, Background = rows.Children.Count % 2 == 0 ? Dk.B(0x1B1B1B) : Dk.B(0x252525) }; check.Margin = new(8, 1, 0, 0); g.Children.Add(check);
                    var s = T.Block(string.Join(", ", core.SystemList.Select(x => x.Name)), 11, FontWeight.Normal, Dk.Dim); s.TextWrapping = TextWrapping.NoWrap; s.TextTrimming = TextTrimming.CharacterEllipsis; s.VerticalAlignment = VerticalAlignment.Center; Grid.SetColumn(s, 1); g.Children.Add(s); rows.Children.Add(g);
                }
                c0.Children.Add(new Border { Background = Dk.B(0x1B1B1B), BorderBrush = Dk.B(0x4A4A4A), BorderThickness = new(1), Child = Kit.Scroll(rows) }.At(38, 134, 428, 140)); break;
            case 3:
                Text(O("Let’s Go!"), 40, 13, FontWeight.Bold); Text(O("Great! You are all setup now and ready to get gaming!\n\nRemember you can change both your keyboard and gamepad controls for yourself and other players via the Preferences at any time."), 64, 13, FontWeight.Normal); Text(O("Click the ‘Go’ button to begin your adventure."), 160, 13, FontWeight.Normal); break;
        }
        c0.Children.Add(new MacButton(O(step == 3 ? "Go" : "Next"), () => Go(step + 1), true).At(378, 291, 103)); if (step > 1) c0.Children.Add(new MacButton(O("Back"), () => Go(step - 1)).At(24, 291, 103));
        Motion.Swap(_stage, new Border { Background = Dk.B(0x262626, 0.94), BorderBrush = Dk.B(0xFFFFFF, 0.14), BorderThickness = new(1), CornerRadius = new(8), Child = c0, BoxShadow = BoxShadows.Parse("0 8 30 0 #90000000") }, back ? -40 : 40, 320); _stage.ClipToBounds = false; _stage.Opacity = 1;
    }

    /// <summary>Logolu, yavaşça akan yıldızlı zemin.</summary>
    sealed class Sky : Control
    {
        readonly DispatcherTimer _t; readonly DateTime _t0 = DateTime.Now; readonly (double X, double Y, double Z)[] _stars;
        public Sky() { var r = new Random(7); _stars = Enumerable.Range(0, 140).Select(_ => (r.NextDouble() * 2 - 1, r.NextDouble() * 2 - 1, r.NextDouble())).ToArray(); _t = new(TimeSpan.FromMilliseconds(33), DispatcherPriority.Background, (_, _) => InvalidateVisual()); _t.Stop(); }
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) => _t.Start();
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) => _t.Stop();
        public override void Render(DrawingContext c)
        {
            double w = Bounds.Width, h = Bounds.Height, t = (DateTime.Now - _t0).TotalSeconds; c.FillRectangle(Brushes.Black, new Rect(Bounds.Size)); var bg = Img.Get("about_background"); var k = Math.Max(w / bg.W, h / bg.H); var z = k * (1 + 0.03 * Math.Exp(-t));
            using (c.PushClip(new Rect(Bounds.Size))) using (c.PushOpacity(Math.Min(1, t / 1.2)))
            {
                bg.Draw(c, new Rect((w - bg.W * z) / 2, h / 2 - bg.H * z * 0.33, bg.W * z, bg.H * z));
                foreach (var (x, y, d) in _stars) { var p = (d + t * 0.05) % 1; var s = 0.15 + p * p * 1.6; double sx = w / 2 + x * w * s, sy = h / 2 + y * h * s; if (sx < 0 || sy < 0 || sx > w || sy > h) continue; c.DrawEllipse(Dk.B(0xFFFFFF, Math.Round(Math.Min(0.9, p) * 0.7, 1)), null, new Point(sx, sy), 0.5 + p, 0.5 + p); }
            }
        }
    }
}
