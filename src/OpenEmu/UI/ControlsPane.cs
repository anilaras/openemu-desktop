using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using OpenEmu.Core;
using OpenEmu.Emulation;
using OpenEmu.Input;

namespace OpenEmu.UI;

/// <summary>Kontroller sayfası: ahşap zemin, oyun kolu resmi ve tuş atamaları (PrefControlsController.swift).</summary>
public sealed class ControlsPane : Canvas
{
    public const double W = 755, H = 450; GameSystem _sys; int _player = 1; uint? _pad; string? _key;
    readonly PopupButton _sysPop, _playerPop, _inputPop; readonly PadImage _image; readonly KeyList _list;
    // Görünüm (OEAppearance.ControlsPrefs): ahşap; şeffaf; ahşap zemin üzerinde şeffaf kutu.
    readonly int _look = Look.Controls; bool Wood => _look == Look.Wood; IBrush Ink => Wood ? Brushes.Black : C.Text; FontWeight Bold => Wood ? FontWeight.Bold : FontWeight.Normal;

    public ControlsPane(GameSystem? sys)
    {
        Width = W; Height = H; ClipToBounds = true; var id = Settings.Get("controlsSystem", ""); _player = Math.Max(1, Settings.Get("lastControlsPlayer", 1)); if (!Settings.Get("OEKeyboardBindingsIsSelectedKey", true)) _pad = EmuThread.Connected.FirstOrDefault(p => p.Player == _player)?.Id; _sys = sys ?? Systems.Get(id) ?? Systems.Get("openemu.system.nes") ?? Systems.All[0]; if (!_sys.Enabled && sys is null) _sys = Systems.Enabled.FirstOrDefault() ?? _sys;
        _sysPop = new(() => Systems.Enabled.Select(s => (Control)M.Item(s.Name, () => SetSystem(s), check: false, icon: Img.Load(s.IconPath))), Wood);
        _playerPop = new(() => Enumerable.Range(1, _sys.Players).Select(p => (Control)M.Item(L.F("Player %ld", p), () => { _player = p; Settings.Set("lastControlsPlayer", p); Follow(); Sync(); }, check: p == _player)), Wood);
        // Kolun yanında hangi oyuncunun kullandığı yazar; başka bir kol seçmek onu seçili oyuncuya verir (changeInputDevice).
        _inputPop = new(() => EmuThread.Connected.Select(p => (Control)M.Item($"{p.Name} — {L.F("Player %ld", p.Player)}", () => { if (p.Player != _player) EmuThread.Assign(p.Id, _player); UsePad(p.Id); }, check: _pad == p.Id)).Prepend(M.Sep).Prepend(M.Item(L.T("Keyboard"), () => UsePad(null), check: _pad is null)).Concat(EmuThread.Connected.Count == 0 ? new Control[] { M.Item(L.T("No available controllers"), null, false) } : Array.Empty<Control>()).Append(M.Sep).Append(M.Item(L.T("Add a Wiimote…"), () => _ = AddWiimote())), Wood);
        _image = new PadImage(k => Toggle(k)); _list = new KeyList(this);
        Children.Add(new Backdrop(this).At(0, 0, W, H)); Children.Add(_image.At(0, 0, 500, H)); if (_look != Look.Vibrant) Children.Add(new Shadow { IsHitTestVisible = false }.At(0, 0, W, H)); Children.Add(new Inset(this).At(498, 63, 232, 361));
        Children.Add(_sysPop.At(499, 26, 232)); Children.Add(_playerPop.At(514, 75, 199)); Children.Add(_list.At(500, 108, 227, 271)); Children.Add(_inputPop.At(553, 390, 161)); var l = T.Block(L.T("Input:", "OEControls"), 11, FontWeight.Normal, Ink, TextAlignment.Right); Children.Add(l.At(500, 394, 48)); SetSystem(_sys);
    }

    /// <summary>"Add a Wiimote…" (PrefControlsController.searchForWiimote).</summary>
    async Task AddWiimote()
    {
        Sync(); var w = TopLevel.GetTopLevel(this) as Window; if (!await Task.Run(Wiimote.BluetoothOn)) { await Alert.Info_(L.T("Bluetooth Not Enabled"), L.T("Bluetooth must be enabled to pair a Wii controller."), w); return; }
        var r = await new Alert { Message = L.T("Make your Wiimote discoverable"), Info = L.T("If there is a red button on the back battery cover, press it.\nIf not, hold down buttons ①+②."), Ok = L.T("Start Scanning"), Cancel = L.T("Cancel"), Other = L.T("Learn More") }.Ask(w);
        if (r == 2) { App.OpenUrl("https://github.com/OpenEmu/OpenEmu/wiki/User-guide:-Wiimote-and-Wii-U-Pro-pairing"); return; } if (r != 1) return; var n = 0;
        try { await Alert.Progress(L.T("Searching for Wiimotes…"), w, (_, ct) => Task.Run(() => n = Wiimote.Pair(ct)).WaitAsync(ct)); } catch (OperationCanceledException) { return; } catch (Exception e) { Log.Write($"wiimote: {e}"); }
        await Alert.Info_(L.T(n > 0 ? "Wiimote Added" : "No Wiimote Found"), L.T(n > 0 ? "Wiimote Added Info" : "No Wiimote Found Info"), w);
    }

    void UsePad(uint? id) { _pad = id; Settings.Set("OEKeyboardBindingsIsSelectedKey", id is null); Sync(); }
    /// <summary>Seçili tuşa yeniden tıklamak ya da boş yere tıklamak seçimi kaldırır.</summary>
    void Toggle(string? k) => Select(k == _key ? null : k);
    protected override void OnPointerPressed(PointerPressedEventArgs e) { base.OnPointerPressed(e); if (!e.Handled && _key is not null) Select(null); }
    Window? _host; void Unfocused(object? s, EventArgs e) { if (_key is not null) Select(null); }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); _host = TopLevel.GetTopLevel(this) as Window; if (_host is not null) _host.Deactivated += Unfocused; EmuThread.PadPressed += OnPad; EmuThread.PadsChanged += OnPads; Bindings.Changed += _list.InvalidateVisual; }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); if (_host is not null) _host.Deactivated -= Unfocused; EmuThread.PadPressed -= OnPad; EmuThread.PadsChanged -= OnPads; Bindings.Changed -= _list.InvalidateVisual; }
    void OnPads() => Dispatcher.UIThread.Post(() => { Follow(); Sync(); });
    /// <summary>Oyun kolu seçiliyken gösterilen, seçili oyuncunun koludur; kolu yoksa klavye.</summary>
    void Follow() { if (!Settings.Get("OEKeyboardBindingsIsSelectedKey", true)) _pad = EmuThread.Connected.FirstOrDefault(x => x.Player == _player)?.Id; }
    // Oyun sırasında kontroller sayfası arkada açık kalırsa atama yapılmasın.
    bool Active => (TopLevel.GetTopLevel(this) as Window)?.IsActive == true;
    void OnPad(int player, Pad input) => Dispatcher.UIThread.Post(() =>
    {
        if (!Active || _key is null || EmuThread.Connected.FirstOrDefault(p => p.Player == player) is not { } dev) return; if (_player != player && player >= 1 && player <= _sys.Players) { _player = player; Settings.Set("lastControlsPlayer", player); } if (_pad != dev.Id) UsePad(dev.Id); else Sync(); Bindings.SetPad(_sys, _player, _key, input); _list.Next();
    });

    public bool HandleKey(KeyEventArgs e)
    {
        if (_key is null) return false; if (e.Key == Key.Escape) { Clear(_key); return true; } // Esc atamayı siler
        if (_pad is not null || e.Cmd() && e.Key is not (Key.LeftCtrl or Key.RightCtrl)) return false; // klavye yalnızca "Keyboard" seçiliyken atanır
        var u = Hid.Usage(e.PhysicalKey); if (u == 0) return false; Bindings.SetKey(_sys, _player, _key, u); _list.Next(); return true;
    }
    void SetSystem(GameSystem s) { _sys = s; Settings.Set("controlsSystem", s.Id); if (_player > s.Players) _player = 1; _image.Set(s); _list.Set(s); Sync(); Select(null); }
    void Sync() { _sysPop.Set(_sys.Name, Img.Load(_sys.IconPath)); _playerPop.Set(L.F("Player %ld", _player)); _playerPop.IsEnabled = _sys.Players > 1; _inputPop.Set(_pad is { } p ? EmuThread.Connected.FirstOrDefault(x => x.Id == p)?.Name ?? L.T("Keyboard") : L.T("Keyboard")); _list.InvalidateVisual(); }
    internal void Select(string? k) { _key = k; _image.Select(k); _list.Reveal(k); }
    string Value(string k) => _pad is null ? Bindings.Keyboard(_sys, _player).TryGetValue(k, out var u) ? Hid.Name(u) : "" : Bindings.Gamepad(_sys, _player).TryGetValue(k, out var p) ? PadNames.Label(p) : "";
    void Clear(string k) { if (_pad is null) Bindings.SetKey(_sys, _player, k, null); else Bindings.SetPad(_sys, _player, k, null); }

    sealed class Backdrop : Control
    {
        readonly ControlsPane _p; public Backdrop(ControlsPane p) => _p = p;
        public override void Render(DrawingContext c) { if (_p._look == Look.Vibrant) c.FillRectangle(C.B(0x323232, OperatingSystem.IsWindows() ? 0.62 : 0.93), new Rect(Bounds.Size)); else Img.Get("controls_background").Draw(c, new Rect(0, 0, 755, 451)); }
    }
    sealed class Shadow : Control { public override void Render(DrawingContext c) => Img.Get("controls_shadow").Nine(c, new Rect(Bounds.Size), 0, 59, 59, 0); }
    sealed class Inset : Control
    {
        readonly ControlsPane _p; public Inset(ControlsPane p) => _p = p;
        public override void Render(DrawingContext c)
        {
            if (_p.Wood) Img.Get("wood_inset_box").Nine(c, new Rect(Bounds.Size), 16, 16, 16, 16);
            else c.DrawRectangle(_p._look == Look.WoodVibrant ? C.B(0x2A2A2A, 0.82) : C.B(0x262626, 0.55), new Pen(C.B(0x5A5A5A, 0.95)), new Rect(Bounds.Size).Deflate(0.5), 6, 6);
            Line(c, 2, 315, Bounds.Width - 4, _p.Wood);
        }
        public static void Line(DrawingContext c, double x, double y, double w, bool wood = true) { if (!wood) { c.FillRectangle(C.B(0x5A5A5A, 0.95), new Rect(x, y, w, 1)); return; } c.FillRectangle(Dk.B(0, 0.55), new Rect(x, y, w, 1)); c.FillRectangle(Dk.B(0xFFFFFF, 0.2), new Rect(x, y + 1, w, 1)); }
    }

    /// <summary>Oyun kolu resmi; seçili tuşun çevresi dışında karartılır.</summary>
    sealed class PadImage : Control
    {
        readonly Action<string?> _pick; Art? _art, _old; GameSystem? _s; Point? _at, _target; double _dim, _slide = 1; DateTime _slideAt; readonly DispatcherTimer _t;
        public PadImage(Action<string?> pick) { _pick = pick; _t = new(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Step()); _t.Stop(); }
        // Sistem değişince eski kol aşağı kayar, yenisi aşağıdan gelir (0,35 + 0,35 sn).
        public void Set(GameSystem s) { _old = _art; _s = s; _art = s.ControllerImage is { } i ? Img.Load(i) : null; _at = _target = null; _dim = 0; if (_old is not null && _old != _art && TopLevel.GetTopLevel(this) is not null) { _slide = 0; _slideAt = DateTime.Now; _t.Start(); } AutomationProperties.SetName(this, s.Name); InvalidateVisual(); }
        Rect R => _art is null ? default : new Rect(Math.Round((Bounds.Width - _art.W) / 2), Bounds.Height - _art.H, _art.W, _art.H);
        // plist konumları sol alttan ölçülür
        Point P(string k) { var (x, y) = _s!.KeyPositions[k]; return new Point(R.X + x, R.Bottom - y); }
        public void Select(string? k) { _target = k is not null && _s?.KeyPositions.ContainsKey(k) == true ? P(k) : null; if (_target is not null) _at ??= _target; _t.Start(); }
        void Step()
        {
            if (_slide < 1) { _slide = Math.Min(1, (DateTime.Now - _slideAt).TotalSeconds / 0.7); InvalidateVisual(); if (_slide < 1) return; }
            var g = _target is null ? 0.0 : 1; _dim += Math.Sign(g - _dim) * Math.Min(0.09, Math.Abs(g - _dim)); var done = Math.Abs(g - _dim) < 0.001; if (_target is { } t && _at is { } a) { var d = t - a; if (Math.Abs(d.X) + Math.Abs(d.Y) < 0.6) _at = t; else { _at = a + new Vector(d.X * 0.28, d.Y * 0.28); done = false; } }
            if (_target is null && done) _at = null; if (done) _t.Stop(); InvalidateVisual();
        }
        public override void Render(DrawingContext c)
        {
            c.FillRectangle(C.Clear, new Rect(Bounds.Size)); if (_slide < 1)
            {
                var leave = _slide < 0.5; var a = leave ? _old : _art; if (a is null) return; var k = leave ? _slide * 2 : 2 - _slide * 2; k = k * k * (3 - 2 * k); a.Draw(c, Math.Round((Bounds.Width - a.W) / 2), Bounds.Height - a.H + k * 450); return;
            }
            if (_art is null) return; _art.Draw(c, R); if (_at is not { } p || _dim <= 0) return;
            var hole = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(R), new EllipseGeometry(new Rect(p.X - 33, p.Y - 33, 66, 66)));
            using (c.PushGeometryClip(hole)) using (c.PushOpacity(_dim * 0.5)) _art.Tint(c, R, Brushes.Black); using (c.PushOpacity(_dim)) { var h = Img.Get("controls_highlight"); h.Draw(c, p.X - 38, p.Y + 45 - h.H); }
        }
        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            if (_art is null || _s is null) return; var p = e.GetPosition(this); string? k = null; if (R.Contains(p) && Hit(p)) k = _s.KeyPositions.Keys.OrderBy(x => { var d = P(x) - p; return d.X * d.X + d.Y * d.Y; }).FirstOrDefault(); if (k is null && _at is { } a && Math.Sqrt(Math.Pow(a.X - p.X, 2) + Math.Pow(a.Y - p.Y, 2)) <= 37) k = null; if (k is null && _at is null) return; e.Handled = true; _pick(k);
        }
        unsafe bool Hit(Point p)
        {
            if (_s!.ControllerMask is null || Img.Load(_s.ControllerMask) is not { } m) return true; double k = m.Bmp.PixelSize.Width / R.Width; int x = (int)((p.X - R.X) * k), y = (int)((p.Y - R.Y) * k); if (x < 0 || y < 0 || x >= m.Bmp.PixelSize.Width || y >= m.Bmp.PixelSize.Height) return false; uint px = 0; m.Bmp.CopyPixels(new PixelRect(x, y, 1, 1), (nint)(&px), 4, 4); return px >> 24 > 40;
        }
    }

    sealed class KeyList : Control
    {
        const double Pitch = 33, Title = 25; readonly ControlsPane _p; readonly Ease _o; double _off => Math.Round(_o.V); double _height; readonly List<(ControlRow? Row, string? Head, double Y)> _rows = new(); readonly List<(double Y, double End, string T)> _heads = new(); double? _grab; bool _over;
        public KeyList(ControlsPane p) { _o = new(this, 220); _p = p; ClipToBounds = true; }
        public void Set(GameSystem s)
        {
            _rows.Clear(); _heads.Clear(); _o.Set(0); double y = 0;
            foreach (var sec in s.Controls) { var y0 = y; y += Title + 16; foreach (var r in sec.Groups.SelectMany(g => g)) { _rows.Add((r, null, y)); y += Pitch; } y += 7; _heads.Add((y0, y, L.T(sec.Title, "ControlLabels"))); }
            _height = y; InvalidateVisual();
        }
        double MaxOff => Math.Max(0, _height - Bounds.Height);
        void Scroll(double o, bool glide = false) { o = Math.Clamp(o, 0, MaxOff); if (glide) _o.To(o); else _o.Set(o); }
        public void Reveal(string? k) { if (k is not null && _rows.FirstOrDefault(r => r.Row!.Key == k) is { Row: not null } hit) { var h = Bounds.Height > 0 ? Bounds.Height : 271; if (hit.Y - 30 < _off || hit.Y + 30 > _off + h) _o.To(Math.Clamp(hit.Y - h / 2, 0, Math.Max(0, _height - h))); } InvalidateVisual(); }
        public void Next() { var keys = _rows.Where(r => r.Row!.Key is not null).Select(r => r.Row!.Key!).ToList(); var i = keys.IndexOf(_p._key!); _p.Select(i + 1 < keys.Count ? keys[i + 1] : Settings.RollOver ? keys[0] : _p._key); }
        Rect Field(double y) => new(Bounds.Width - 132, y - _off, 116, 24);
        public override void Render(DrawingContext c)
        {
            c.FillRectangle(C.Clear, new Rect(Bounds.Size));
            foreach (var (r, _, y) in _rows)
            {
                var sy = y - _off; if (sy < -Pitch || sy > Bounds.Height) continue;
                if (r!.IsSeparator) { Inset.Line(c, 16, sy + 12, Bounds.Width - 30, _p.Wood); continue; } if (r.IsHeadline) { T.Draw(c, L.T(r.Label, "ControlLabels"), 11, _p.Bold, _p.Ink, new Rect(16, sy, Bounds.Width - 30, 24)); continue; }
                var f = Field(y); var sel = r.Key == _p._key; if (_p.Wood) Img.Get(sel ? "wood_textfield_focus" : "wood_textfield").Nine(c, f, 2, 2, 5, 5); else c.DrawRectangle(C.B(0x1E1E1E, 0.95), sel ? new Pen(C.Accent, 2) : new Pen(C.B(0x5A5A5A)), f.Deflate(new Thickness(0.5, 1.5)), 3, 3); T.Draw(c, _p.Value(r.Key!), 11, _p.Bold, _p.Ink, new Rect(f.X + 4, f.Y, f.Width - 8, 24));
                var t = T.Make(L.T(r.Label, "ControlLabels") + ":", 11, _p.Bold, _p.Ink, Bounds.Width - 148, TextAlignment.Right, 2); if (_p.Wood) using (c.PushTransform(Matrix.CreateTranslation(0, 1))) c.DrawText(T.Make(L.T(r.Label, "ControlLabels") + ":", 11, FontWeight.Bold, Dk.B(0xFFFFFF, 0.25), Bounds.Width - 148, TextAlignment.Right, 2), new Point(8, sy + 12 - t.Height / 2)); c.DrawText(t, new Point(8, sy + 12 - t.Height / 2));
            }
            foreach (var (y, end, t) in _heads)
            {
                if (end < _off || y > _off + Bounds.Height) continue; var sy = Math.Min(Math.Max(y, _off), end - Title) - _off;
                if (y < _off && !_p.Wood) c.FillRectangle(C.B(0x2A2A2A), new Rect(1, sy, Bounds.Width - 2, Title)); else if (y < _off) { var a = Img.Get("controls_background"); a.Part(c, new Rect(500, 108 + sy, Bounds.Width, Title), new Rect(0, sy, Bounds.Width, Title)); c.FillRectangle(Dk.B(0, 0.24), new Rect(0, sy, Bounds.Width, Title)); }
                if (sy > 0 || y == 0) Inset.Line(c, 0, sy, Bounds.Width, _p.Wood); Inset.Line(c, 0, sy + Title - 1, Bounds.Width, _p.Wood); T.Draw(c, t, 11, FontWeight.Bold, _p.Ink, new Rect(16, sy + 1, Bounds.Width - 20, Title));
            }
            if (MaxOff > 0 && (_over || _grab is not null)) if (_p.Wood) Img.Get("wood_knob_vertical").Nine(c, Knob, 0, 0, 7, 7); else c.DrawRectangle(C.B(0x9A9A9A, 0.95), null, Knob.Deflate(new Thickness(4, 1, 2, 1)), 3.5, 3.5);
        }
        Rect Knob { get { var h = Math.Max(35, Bounds.Height * Bounds.Height / _height); return new Rect(Bounds.Width - 13, 2 + (Bounds.Height - 4 - h) * (MaxOff == 0 ? 0 : _off / MaxOff), 13, h); } }
        protected override void OnPointerEntered(PointerEventArgs e) { _over = true; InvalidateVisual(); }
        protected override void OnPointerExited(PointerEventArgs e) { _over = false; InvalidateVisual(); }
        protected override void OnPointerWheelChanged(PointerWheelEventArgs e) { Scroll(_o.Target - e.Delta.Y * 50, Math.Abs(e.Delta.Y) >= 1); e.Handled = true; }
        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            var p = e.GetPosition(this); if (MaxOff > 0 && Knob.Contains(p)) { _grab = p.Y - Knob.Y; e.Handled = true; return; }
            foreach (var (r, _, y) in _rows) if (r!.Key is not null && new Rect(0, y - _off, Bounds.Width, 24).Contains(p)) { e.Handled = true; if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed) { _p.Select(r.Key); M.Show(this, new[] { M.Item(L.T("Delete"), () => _p.Clear(r.Key)) }, p); } else _p.Toggle(r.Key); return; }
        }
        protected override void OnPointerMoved(PointerEventArgs e) { if (_grab is { } g) Scroll((e.GetPosition(this).Y - g - 2) / Math.Max(1, Bounds.Height - 4 - Knob.Height) * MaxOff); }
        protected override void OnPointerReleased(PointerReleasedEventArgs e) { _grab = null; InvalidateVisual(); }
    }
}
