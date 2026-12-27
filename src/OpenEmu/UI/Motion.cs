using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpenEmu.Core;

namespace OpenEmu.UI;

/// <summary>
/// Arayüzdeki bütün hareketler buradan geçer (macOS'taki NSAnimationContext karşılığı). Kareler ekranın yenilemesine bağlıdır; hareket bitince
/// hiç kare istenmez. Tercihler'den ya da işletim sisteminin "animasyonları göster" ayarından kapatılırsa her şey son hâline anında geçer.
/// </summary>
public static class Motion
{
    public static bool Enabled { get => Settings.Get("animations", true); set => Settings.Set("animations", value); }
    static readonly bool Wanted = SystemWants();
    public static bool On => Wanted && Enabled;

    [DllImport("user32.dll")] static extern bool SystemParametersInfoW(uint action, uint p, out int value, uint f);
    static bool SystemWants() { try { return !OperatingSystem.IsWindows() || !SystemParametersInfoW(0x1042, 0, out var on, 0) || on != 0; } catch { return true; } } // SPI_GETCLIENTAREAANIMATION

    static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
    /// <summary>Milisaniye. Environment.TickCount64 Windows'ta 15 ms'lik adımlarla ilerler, hareketi titretir.</summary>
    public static long Now => Clock.ElapsedMilliseconds + 1000;

    public static double Out(double t) => 1 - Math.Pow(1 - t, 3);
    public static double InOut(double t) => t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
    public static double Mix(double a, double b, double t) => a + (b - a) * t;

    /// <summary>Süren bir hareket. Stop: olduğu yerde bırakır; Finish: son hâline getirir.</summary>
    public sealed class Run
    {
        internal Action<double> Step = null!; internal Action? Done; internal Func<double, double> Curve = Out; internal long Start; internal double Ms; bool _over;
        public bool Active => !_over;
        public void Stop() => _over = true;
        public void Finish() { if (_over) return; _over = true; Step(1); Done?.Invoke(); }
        internal void Frame(TopLevel top)
        {
            if (_over) return; if (Start == 0) Start = Motion.Now - 8; var t = (Motion.Now - Start) / Ms; if (t >= 1) { Finish(); return; }
            Step(Curve(t)); top.RequestAnimationFrame(_ => Frame(top));
        }
    }

    /// <summary>step'i 0→1 arasında, ekranın kare hızında çağırır.</summary>
    public static Run Play(Visual v, double ms, Action<double> step, Action? done = null, Func<double, double>? curve = null)
    {
        var r = new Run { Step = step, Done = done, Curve = curve ?? Out, Ms = ms };
        if (!On || TopLevel.GetTopLevel(v) is not { } top) { r.Finish(); return r; }
        step(0); top.RequestAnimationFrame(_ => r.Frame(top));
        DispatcherTimer.RunOnce(r.Finish, TimeSpan.FromMilliseconds(ms + 400)); // pencere simge durumundaysa kare gelmez; yarım kalmasın
        return r;
    }

    // ---- Görünme ve sayfa geçişi ----
    static readonly ConditionalWeakTable<Control, Run> Appearing = new();
    static void Pose(Control c, double a, double dx, double dy, double scale)
    {
        c.Opacity = a; if (dx == 0 && dy == 0 && scale == 1) { c.RenderTransform = null; return; }
        c.RenderTransformOrigin = RelativePoint.Center; c.RenderTransform = new MatrixTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(dx, dy));
    }
    /// <summary>Denetimi saydamdan, istenirse kayarak ya da hafifçe büyüyerek getirir.</summary>
    public static Run Appear(Control c, double ms = 170, double dx = 0, double dy = 0, double scale = 1, Action? done = null)
    {
        if (Appearing.TryGetValue(c, out var old)) { old.Stop(); Appearing.Remove(c); }
        var r = Play(c, ms, t => Pose(c, t, dx * (1 - t), dy * (1 - t), Mix(scale, 1, t)), done); Appearing.AddOrUpdate(c, r); return r;
    }

    static readonly ConditionalWeakTable<Panel, Run> Swaps = new();
    /// <summary>host'un içindekini next ile değiştirir: yenisi, eskisinin üzerinde belirir ve yerine kayar.</summary>
    public static void Swap(Panel host, Control next, double dx = 0, double ms = 210, double scale = 1)
    {
        if (Swaps.TryGetValue(host, out var busy)) { busy.Finish(); Swaps.Remove(host); }
        if (host.Children is [var only] && ReferenceEquals(only, next)) return;
        var old = host.Children.LastOrDefault(); if (old is null || !On || !host.IsEffectivelyVisible || TopLevel.GetTopLevel(host) is null) { host.Children.Clear(); Pose(next, 1, 0, 0, 1); host.Children.Add(next); return; }
        host.Children.Remove(next); host.ClipToBounds = true; old.IsHitTestVisible = false; host.Children.Add(next);
        Swaps.AddOrUpdate(host, Play(host, ms, t => { Pose(next, t, dx * (1 - t), 0, Mix(scale, 1, t)); if (dx != 0) Pose(old, 1, -dx * 0.35 * t, 0, 1); },
            () => { host.Children.Remove(old); Pose(old, 1, 0, 0, 1); old.IsHitTestVisible = true; Pose(next, 1, 0, 0, 1); }));
    }

    // ---- Yumuşak kaydırma ----
    sealed class Glide { public double Target, Last; public long At; public bool Running; }
    static readonly ConditionalWeakTable<ScrollViewer, Glide> Glides = new();
    const double Notch = 90; // farenin bir tekerlek adımı

    /// <summary>Dikey konumu yumuşakça hedefe götürür; üst üste gelen istekler birleşir.</summary>
    public static void ScrollTo(ScrollViewer s, double y)
    {
        y = Math.Clamp(y, 0, Math.Max(0, s.Extent.Height - s.Viewport.Height)); var g = Glides.GetOrCreateValue(s);
        if (!On || TopLevel.GetTopLevel(s) is not { } top) { g.Running = false; s.Offset = new(s.Offset.X, y); return; }
        g.Target = y; if (g.Running) return; g.Running = true; g.Last = s.Offset.Y; g.At = Motion.Now; top.RequestAnimationFrame(_ => Frame());
        void Frame()
        {
            // Kullanıcı kaydırma çubuğunu tuttuysa ya da içerik değiştiyse bırakılır.
            if (!g.Running || Math.Abs(s.Offset.Y - g.Last) > 1 || TopLevel.GetTopLevel(s) is null) { g.Running = false; return; }
            var now = Motion.Now; var dt = Math.Clamp(now - g.At, 1, 50); g.At = now; var left = g.Target - g.Last; g.Last = Math.Abs(left) < 0.5 ? g.Target : g.Last + left * (1 - Math.Exp(-dt / 58.0));
            s.Offset = new(s.Offset.X, g.Last); g.Last = s.Offset.Y; if (Math.Abs(g.Target - g.Last) < 0.5) { g.Running = false; return; } top.RequestAnimationFrame(_ => Frame());
        }
    }
    public static void StopScroll(ScrollViewer s) { if (Glides.TryGetValue(s, out var g)) g.Running = false; }

    static void Wheel(ScrollViewer s, PointerWheelEventArgs e)
    {
        var d = e.Delta.Y; if (!On || e.Handled || d == 0 || Math.Abs(e.Delta.X) > Math.Abs(d) || (e.KeyModifiers & (KeyModifiers.Shift | KeyModifiers.Control)) != 0) return;
        // Dokunmatik yüzey zaten küçük adımlarla, kendi ivmesiyle gelir.
        if (Math.Abs(d - Math.Round(d)) > 0.001) { StopScroll(s); return; }
        static bool Can(ScrollViewer v, double d) { var max = v.Extent.Height - v.Viewport.Height; var y = Glides.TryGetValue(v, out var g) && g.Running ? g.Target : v.Offset.Y; return max > 0.5 && (d > 0 ? y > 0.5 : y < max - 0.5); }
        // İç içe kaydırıcılarda en içteki, hareket edebiliyorsa alır; edemiyorsa dıştaki.
        if ((e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<ScrollViewer>().FirstOrDefault(v => Can(v, d)) != s) return;
        e.Handled = true; ScrollTo(s, (Glides.TryGetValue(s, out var now) && now.Running ? now.Target : s.Offset.Y) - d * Notch);
    }

    /// <summary>Uygulama açılırken bir kez: tekerlek, menüler, ipuçları.</summary>
    public static void Hook()
    {
        InputElement.PointerWheelChangedEvent.AddClassHandler<ScrollViewer>(Wheel, RoutingStrategies.Tunnel);
        Control.LoadedEvent.AddClassHandler<PopupRoot>((p, _) => { if (p.GetVisualChildren().FirstOrDefault() is Control c) Appear(c, 110, dy: -5); });
    }
}

/// <summary>Kendini çizen denetimlerdeki tek bir sayı: hedef değişince denetimi yumuşakça yeniden çizdirir.</summary>
public sealed class Ease
{
    readonly Control _c; readonly double _ms; double _from; long _t0; bool _run; public double Target { get; private set; }
    public Ease(Control c, double ms = 130, double start = 0) { _c = c; _ms = ms; _from = Target = start; }
    public double V { get { if (!_run) return Target; var t = (Motion.Now - _t0) / _ms; return t >= 1 ? Target : Motion.Mix(_from, Target, Motion.Out(Math.Max(0, t))); } }
    public void Set(double v) { Target = v; _run = false; _c.InvalidateVisual(); }
    public void To(double v)
    {
        if (v == Target) return; if (!Motion.On || TopLevel.GetTopLevel(_c) is not { } top) { Set(v); return; }
        _from = V; Target = v; _t0 = Motion.Now; _c.InvalidateVisual(); if (_run) return; _run = true; top.RequestAnimationFrame(_ => Frame(top));
    }
    public void To(bool on) => To(on ? 1 : 0);
    void Frame(TopLevel top) { if (!_run) return; if ((Motion.Now - _t0) >= _ms) _run = false; _c.InvalidateVisual(); if (_run) top.RequestAnimationFrame(_ => Frame(top)); }
}