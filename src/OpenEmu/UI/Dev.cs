using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using OpenEmu.Core;

namespace OpenEmu.UI;

/// <summary>
/// Otomatik arayüz testi: OPENEMU_SCRIPT ile verilen dosyadaki komutlar sırayla çalışır (bkz. README, "Test").
/// Değişken tanımlı değilse hiçbir şey yapmaz.
/// </summary>
static class Dev
{
    /// <summary>Otomatik test sırasında kendiliğinden açılan pencereler (kurulum asistanı, kılavuz sorusu) çıkmaz.</summary>
    public static bool Active { get; } = Environment.GetEnvironmentVariable("OPENEMU_SCRIPT") is { Length: > 0 };
    public static async void Run()
    {
        if (Environment.GetEnvironmentVariable("OPENEMU_SCRIPT") is not { Length: > 0 } file) return;
        try { foreach (var line in await File.ReadAllLinesAsync(file)) if (line.Trim() is { Length: > 0 } l && l[0] != '#') await Step(l); }
        catch (Exception e) { Log.Write($"TEST HATA: {e}"); Environment.Exit(3); }
    }

    static int? _pid; static Action? _fpsEnd;
    static object? Setup => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(App.MainWin!).OfType<SetupAssistant>().FirstOrDefault();
    static async Task Step(string line)
    {
        var a = line.Split(' ', 3); var w = App.MainWin!; string A(int i) => i < a.Length ? a[i] : ""; string Rest(int i) => string.Join(' ', a.Skip(i));
        switch (a[0])
        {
            case "wait": await Task.Delay(int.Parse(A(1))); break;
            case "size": w.Width = double.Parse(A(1), CultureInfo.InvariantCulture); w.Height = double.Parse(A(2), CultureInfo.InvariantCulture); break;
            case "shot": Shot(A(1), Rest(2)); break;
            case "tab": w.ShowTab(int.Parse(A(1))); break;
            case "list": w.Library_.ListMode = A(1) == "1"; break;
            case "system": w.Library_.Side.Select(Systems.Get("openemu.system." + A(1))!); break;
            case "collection": w.Library_.Side.Select(A(1) switch { "all" => Library.AllGames, "recent" => Library.Recent, _ => Library.UserCollections.First(c => c.Name == Rest(1)) }); break;
            case "import": Importer.Import(new[] { Rest(1) }); while (Importer.Active) await Task.Delay(50); break;
            case "meta": // puan|tarih|kapak|ad
                var m = Rest(1).Split('|'); var mg = Library.Games.First(g => g.Name == m[3]); mg.Rating = int.Parse(m[0]); if (m[1].Length > 0) mg.LastPlayed = DateTime.Parse(m[1], CultureInfo.InvariantCulture);
                if (m[2].Length > 0) GameInfo.SetBox(mg, File.ReadAllBytes(m[2]), ".png"); Library.Save(mg); Library.NotifyChanged(); break;
            case "reveal": w.Library_.Reveal(Library.Games.First(g => g.Name == Rest(1))); break;
            case "play": await Games.Play(Library.Games.First(g => g.Name == Rest(1))); break;
            case "prefs": if (A(1) == "close") App.Prefs?.Close(); else App.ShowPreferences(Enum.Parse<PrefTab>(A(1)), A(2).Length > 0 ? Systems.Get("openemu.system." + A(2)) : null); break;
            case "key": Emulation.EmuThread.SetKey(int.Parse(A(1)), A(2) == "1"); break;
            case "install": { var ci = CoreStore.Get(A(1))!; Log.Write($"TEST indiriliyor: {ci.DownloadUrl}"); await CoreStore.Install(ci); Log.Write($"TEST kurulu={ci.Installed} sürüm={ci.Version}"); break; }
            case "homebrew": { var hb = (await Homebrew.Fetch()).SelectMany(x => x.Games).First(g => g.Name == Rest(1)); Log.Write($"TEST homebrew: {hb.FileUrl}"); await Games.Play(Homebrew.AddToLibrary(hb)); Log.Write($"TEST oyun açık={Games.Current is not null}"); break; }
            case "press": // press <PhysicalKey> <ms>: gerçek klavye olayı yolundan geçer
                var gv = Games.CurrentView!; var pk = Enum.Parse<Avalonia.Input.PhysicalKey>(A(1));
                gv.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, PhysicalKey = pk, Source = gv }); await Task.Delay(int.Parse(A(2)));
                gv.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyUpEvent, PhysicalKey = pk, Source = gv }); break;
            case "session":
                var s = Games.Current ?? throw new InvalidOperationException("oyun yok");
                switch (A(1))
                {
                    case "save": Log.Write($"TEST kayıt: {(await s.Save(A(2)))?.Name ?? "null"}"); break;
                    case "load": Log.Write($"TEST yükleme: {await s.Load(Library.StatesFor(s.Game).First(x => x.Name == A(2)))}"); break;
                    case "color": Log.Write($"TEST renk {A(2)}: üst={s.ColorAt(0.5, 0.25)} alt={s.ColorAt(0.5, 0.75)}"); break; case "binds": Log.Write("TEST atamalar: " + s.BindInfo); break; case "wii": s.SetWiiRemote(uint.Parse(A(2))); break;
                    case "pointer": { var pp = A(2).Split(' ').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray(); s.Pointer(pp[0], pp[1], pp[2] > 0, pp[3] > 0); break; }
                    case "disks": Log.Write($"TEST diskler: takılı={s.DiskIndex + 1} liste={string.Join(" | ", s.Disks)} takılabilir={s.TakesDisks}"); break; case "disk": s.SetDisk(int.Parse(A(2)) - 1); break; case "insert": s.InsertDisk(A(2)); break;
                    case "fit": Log.Write($"TEST aksesuar: [{s.Fit.Tags}] kapılar={string.Join(",", s.Fit.Ports.Select(p => p == Accessories.Leave ? "çekirdek" : p.ToString()))} disk={s.Fit.Discs} sbi={s.Fit.NeedsSbi} {string.Join(" ", s.Fit.Options.Select(o => o.Key + "=" + o.Value))}"); break;
                    case "port": { var pn = A(2).Split(' '); s.SetPort(int.Parse(pn[0]), uint.Parse(pn[1])); break; }
                    case "mode": Games.CurrentView!.CycleMode(int.Parse(A(2))); break;
                    case "options": Log.Write("TEST seçenekler: " + string.Join("  ", s.Options.Where(o => o.Key.Contains(A(2))).Select(o => $"{o.Key}={o.Value}"))); break;
                    case "shot": s.TakeScreenshot(); break; case "pause": s.SetPaused(true); break; case "resume": s.SetPaused(false); break; case "fast": s.SetFastForward(A(2) == "1"); break; case "reset": s.Reset(); break;
                    case "png": File.WriteAllBytes(A(2), s.Png()!); break; case "close": await s.Close(true); break;
                    case "option": var kv = A(2).Split('='); s.SetOption(kv[0], kv[1]); break; case "cheat": s.Cheats.Add(new() { Name = "t", Code = A(2), Enabled = true }); s.ApplyCheats(); break;
                    case "info": Log.Write($"TEST durum: kare={s.FrameCounter} {s.Width}x{s.Height} oran={s.Aspect:0.###} duraklı={s.Paused} seçenek={s.Options.Count} disk={s.DiskCount} süreç={(s.HostPid == Environment.ProcessId ? "AYNI" : "ayrı")} fps={s.CoreFps:0.##} ses={s.AudioInfo}"); break;
                }
                break;
            case "vpad": Emulation.EmuThread.DevPad(A(1), A(2) == "" ? 0 : int.Parse(A(2).Split(' ')[0]), A(2).Split(' ') is [_, var vb] ? int.Parse(vb) : 0); await Task.Delay(150); break; // add <ürün no> | remove <sıra> | down/up <sıra> <düğme> | battery <yüzde>
            case "assign": Emulation.EmuThread.Assign(Emulation.EmuThread.Connected[int.Parse(A(1))].Id, int.Parse(A(2))); await Task.Delay(100); break;
            case "pads": Log.Write("TEST kollar: " + string.Join(" | ", Emulation.EmuThread.Connected.Select(p => $"{p.Name}={p.Player}"))); break;
            case "padval": Log.Write("TEST A düğmesi: " + string.Join(" ", Enumerable.Range(1, 3).Select(p => $"{p}:{Emulation.EmuThread.PadValue(p, OpenEmu.Input.Pad.ButtonA)}"))); break;
            case "alert": { var al = ((Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!).Windows.OfType<Alert>().LastOrDefault(); Log.Write($"TEST uyarı: {(al is null ? "yok" : $"{al.Message} / {al.Info.Replace("\n", "⏎")} [{al.Ok}|{al.Cancel}|{al.Other}]")}"); if (al is not null && A(1) != "") al.DevAnswer(int.Parse(A(1))); await Task.Delay(300); break; }
            case "launch": _ = Games.Play(Library.Games.First(g => g.Name == Rest(1))); break; // iletişim kutusu çıkarsa beklemez
            case "set": if (int.TryParse(A(2), out var iv)) Settings.Set(A(1), iv); else if (bool.TryParse(A(2), out var bv)) Settings.Set(A(1), bv); else Settings.Set(A(1), A(2)); break;
            case "menu": M.Show(A(1) is "options" or "save" ? Games.CurrentView! : w, A(1) == "game" ? Games.Menu(new[] { Library.Games[0] }, null, w.Library_) : A(1) == "options" ? Games.CurrentView!.OptionsMenu(new()) : A(1) == "save" ? Games.CurrentView!.SaveMenu() : App.MainMenu(), new Point(250, 120)); break;
            case "menushot": { var top = TopLevel.GetTopLevel(M.Last!)!; using var mb = new RenderTargetBitmap(new PixelSize((int)top.Bounds.Width, (int)top.Bounds.Height)); mb.Render(top); mb.Save(A(1)); if (A(2) != "keep") M.Last!.Close(); break; }
            case "full": Games.CurrentView!.ToggleFullScreen(); break;
            case "focus": w.Library_.Side.FocusList(); break;
            case "padkey": App.Prefs!.DevSelect(A(1)); break;
            case "bind": App.Prefs!.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, PhysicalKey = Enum.Parse<Avalonia.Input.PhysicalKey>(A(1)), Source = App.Prefs }); break;
            case "about": new AboutWindow().Show(); break; case "toolbar": if (A(1) == "") App.CustomizeToolbar(); else ToolbarItems.Current = A(1) == "default" ? null : A(1).Split(',').ToArray(); break; case "coversearch": Covers.Search(Library.Games.First(g => g.Name == Rest(1))); break; case "paste": w.PasteCover(); break; case "restart": _ = App.OfferRestart(w); break; case "share": Log.Write($"TEST paylaş={await WinShare.Show(w.TryGetPlatformHandle()?.Handle ?? 0, Rest(1), "Deneme")}"); break; case "winpos": { var wc = w.PointToScreen(new Point(w.Bounds.Width * 0.6, w.Bounds.Height * 0.8)); Log.Write($"TEST pencere {wc.X} {wc.Y}"); break; } case "tileat": { var tp = w.Library_.DevTile(Library.Games.First(g => g.Name == Rest(1))); Log.Write($"TEST kapak yeri {tp.X} {tp.Y}"); break; } case "covers": Log.Write("TEST kapaklar: " + string.Join(", ", Library.Games.Select(g => $"{g.Name}={(g.BoxPath is { } bp ? $"{Path.GetExtension(bp)}:{new FileInfo(bp).Length}" : "yok")}"))); break; case "wiimote": Log.Write($"TEST bluetooth={OpenEmu.Input.Wiimote.BluetoothOn()}"); break;
            case "filter": Settings.Shader = Rest(1); break;
            case "strings": Log.Write($"TEST dil {L.Lang}: " + string.Join(" | ", new[] { "Show in Finder", "Reinstall", "Download", "Insert Cart/Disk/Tape…", "Done", "Name", "Search on Google", "Unreadable", "About Thanks", "Adaptive Sync", "Library Not Found", "Later", "Up To Date Info" }.Select(k => L.F(k, "X").Replace("\n", "⏎")))); break;
            case "hover": w.Library_.DevGrid.DevHover(Library.Games.First(g => g.Name == Rest(1))); break;
            case "motion": // motion <kare sayısı> <önek>: art arda ekran görüntüsü
                for (var mi = 0; mi < int.Parse(A(1)); mi++) { Shot($"{A(2)}{mi:00}.png", ""); await Task.Delay(12); } break;
            case "fps": { var n = 0; var on = true; var gaps = new List<double>(); var fw = System.Diagnostics.Stopwatch.StartNew(); var lastT = 0.0; void F(TimeSpan _) { if (!on) return; var tn = fw.Elapsed.TotalMilliseconds; if (n++ > 0) gaps.Add(tn - lastT); lastT = tn; w.RequestAnimationFrame(F); } w.RequestAnimationFrame(F); _fpsEnd = () => { on = false; gaps.Sort(); Log.Write($"TEST akıcılık: {gaps.Count} kare, ortalama {gaps.Average():0.0} ms, %95 {gaps[(int)(gaps.Count * 0.95)]:0.0} ms, en uzun {gaps[^1]:0.0} ms"); }; break; }
            case "fpsend": _fpsEnd?.Invoke(); _fpsEnd = null; break;
            case "wheel": { var wv = w.Library_.DevGrid; for (var wi = 0; wi < int.Parse(A(2)); wi++) { wv.RaiseEvent(new Avalonia.Input.PointerWheelEventArgs(wv, new Avalonia.Input.Pointer(9, Avalonia.Input.PointerType.Mouse, true), w, new Point(500, 300), 0, new Avalonia.Input.PointerPointProperties(), Avalonia.Input.KeyModifiers.None, new Vector(0, double.Parse(A(1), CultureInfo.InvariantCulture))) { RoutedEvent = Avalonia.Input.InputElement.PointerWheelChangedEvent }); await Task.Delay(60); } break; }
            case "offset": Log.Write($"TEST kaydırma={w.Library_.DevGrid.DevOffset:0.0}"); break;
            case "imp": Importer.Import(Rest(1).Split('|')); break; // beklemez
            case "impinfo": Log.Write($"TEST aktarım: etkin={Importer.Active} {Importer.Done}/{Importer.Total} {Importer.CurrentName} {Transfer.Now} {Transfer.Bytes >> 20}/{Transfer.Size >> 20} MB toplam=%{Importer.Overall * 100:0} kalan={Importer.Left?.TotalSeconds:0}"); break;
            case "imppause": Importer.Paused = A(1) == "1"; break; case "impcancel": Importer.Cancel(); break; case "impwait": while (Importer.Active) await Task.Delay(50); break;
            case "fill": await GameInfo.FillMissing(); break;
            case "covertest": // covertest <sistem> <ad>|<ad>…: hangi kapakla eşleşiyor
                foreach (var cn in Rest(2).Split('|')) try { var ch = await BoxArt.Find(A(1), new[] { cn }); Log.Write($"TEST kapak {A(1)} | {cn} → {(ch is { } cc ? $"{cc.Name} ({cc.Image.Length >> 10} KB)" : "yok")}"); } catch (Exception ce) { Log.Write($"TEST kapak {cn}: {ce.Message}"); } break;
            case "hitch": // hitch <ms>: bu süre boyunca oyunun donduğu anlar
                {
                    var hs = Games.Current!; var hw = System.Diagnostics.Stopwatch.StartNew(); var (hf, ht) = (hs.FrameCounter, 0.0); var gaps = new List<double>(); var f0 = hf; var len = int.Parse(A(1));
                    await Task.Run(() => { while (hw.ElapsedMilliseconds < len) { Thread.Sleep(1); var n = hs.FrameCounter; if (n == hf) continue; var tn = hw.Elapsed.TotalMilliseconds; gaps.Add(tn - ht); (hf, ht) = (n, tn); } });
                    Log.Write($"TEST takılma: {(hf - f0) * 1000.0 / len:0.0} kare/sn, 40 ms üstü {gaps.Count(g => g > 40)}, 100 ms üstü {gaps.Count(g => g > 100)}, en uzun {gaps.DefaultIfEmpty().Max():0} ms, toplam kayıp {gaps.Where(g => g > 40).Sum(g => g - 17):0} ms {hs.AudioInfo}"); break;
                }
            case "filters": { var ft = System.Diagnostics.Stopwatch.StartNew(); Log.Write($"TEST filtreler ({Filters.Names.Length}): " + string.Join(", ", Filters.Names.Select(n => n + (Filters.Available(n) ? "" : "=HATA"))) + $" {ft.ElapsedMilliseconds} ms"); break; }
            case "filterset": // filterset <klasör>: her filtreyle birer görüntü
                foreach (var fn in Filters.Names) { Settings.Shader = fn; await Task.Delay(250); if (await Games.CurrentView!.Screen.Capture() is { } fp) File.WriteAllBytes(Path.Combine(Rest(1), fn + ".png"), fp); else Log.Write($"TEST {fn}: yakalanamadı"); }
                break;
            case "gpu": { var png = await Games.CurrentView!.Screen.Capture(); if (png is null) Log.Write("TEST yakalanamadı"); else { File.WriteAllBytes(Rest(1), png); Log.Write($"TEST filtreli görüntü {png.Length} bayt"); } break; }
            case "setup": if (A(1) == "") w.ShowSetup(); else ((SetupAssistant)Setup!).Go(int.Parse(A(1))); break;
            case "shader": Games.CurrentView!.ConfigureShader(); break;
            case "param": { var gs = Games.CurrentView!.Session.System; var pv = new Dictionary<string, double>(Shaders.For(gs).Values) { [A(1)] = double.Parse(A(2), CultureInfo.InvariantCulture) }; Shaders.Save(gs, pv); break; }
            case "alive": Log.Write($"TEST ayakta: oyun={Games.Current is not null} pencere={((Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!).Windows.Count} çekirdek süreci={System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Environment.ProcessPath)).Count(p => p.Id != Environment.ProcessId && p.Id == (_pid ?? 0))}"); break;
            case "playwith": await Games.Play(Library.Games.First(g => g.Name == Rest(2)), null, CoreStore.Get(A(1))!, fresh: true); break;
            case "fetch": { var fg = Homebrew.AddToLibrary((await Homebrew.Fetch()).SelectMany(x => x.Games).First(g => g.Name == Rest(1))); if (fg.SourceUrl is not null) await Homebrew.Materialize(fg, null); break; }
            case "bench": // bench <çekirdek> <oyun>: ısınmadan sonra 2 sn'deki kare sayısı
                {
                    var bt = Games.Play(Library.Games.First(g => g.Name == Rest(2)), null, CoreStore.Get(A(1))!, fresh: true); await Task.WhenAny(bt, Task.Delay(5000));
                    if (Games.Current is not { } bs) { foreach (var al in ((Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!).Windows.OfType<Alert>().ToList()) { Log.Write($"TEST hız {A(1)}: açılmadı: {al.Message} {al.Info.Replace('\n', ' ')}"); al.Close(); } await bt; break; }
                    await Task.Delay(1200); var f0 = bs.FrameCounter; var bw = System.Diagnostics.Stopwatch.StartNew(); await Task.Delay(2000); if (bs.Closed) { Log.Write($"TEST hız {A(1)}: çöktü"); break; }
                    var bf = (bs.FrameCounter - f0) / bw.Elapsed.TotalSeconds; Log.Write($"TEST hız {A(1)}: {bf:0} kare/sn = {bf / bs.CoreFps:0.0} kat"); if (A(1).Length > 0) File.WriteAllBytes(Path.Combine(Paths.Home, $"bench-{A(1)}.png"), bs.Png() ?? Array.Empty<byte>()); await bs.Close(false); break;
                }
            case "hostpid": _pid = Games.Current?.HostPid; break;
            case "hostkill": System.Diagnostics.Process.GetProcessById(Games.Current!.HostPid).Kill(); break;
            case "answer": { var al = ((Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!).Windows.OfType<Alert>().Last(); Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(al).OfType<MacButton>().ElementAt(int.Parse(A(1))).Press(); break; }
            case "hud":
                {
                    var hud = Games.CurrentView!._hud; var root = TopLevel.GetTopLevel(hud); Log.Write($"TEST çubuk: {hud.Parent?.GetType().Name} pencere={root?.GetType().Name} konum={(root is null ? "yok" : hud.PointToScreen(default).ToString())} oyun={Games.CurrentView!.PointToScreen(default)} boyut={hud.Bounds.Size} saydamlık={hud.Opacity}");
                    if (root is not null && A(1).Length > 0) { using var hb = new RenderTargetBitmap(new PixelSize((int)root.Bounds.Width, (int)root.Bounds.Height)); hb.Render(root); hb.Save(Rest(1)); } break;
                }
            case "resolve": new ResolveWindow().Show(w); break;
            case "undock": Games.CurrentView!.Undock(); break;
            case "scale": { var it = ((GameWindow)TopLevel.GetTopLevel(Games.CurrentView!)!).ScaleMenu().OfType<MenuItem>().ToList(); Log.Write($"TEST ölçekler: {it.Count}"); it[int.Parse(A(1)) - 1].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent, it[int.Parse(A(1)) - 1])); break; }
            case "winkey": { var tw = A(1) == "prefs" ? (Window)App.Prefs! : w; tw.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Enum.Parse<Avalonia.Input.Key>(A(2).Split('+')[^1]), KeyModifiers = A(2).Contains('+') ? Avalonia.Input.KeyModifiers.Control : 0, Source = tw }); break; }
            case "shoot": await Games.CurrentView!.Shoot(A(1) == "native"); break;
            case "db": Log.Write($"TEST kitaplık: oyun={Library.Games.Count} kayıt={Library.States.Count} görüntü={Library.Shots.Count} hata={Importer.Failures.Count} | {string.Join(", ", Library.Games.Take(4).Select(g => $"{g.Name}[{g.RawName}] {g.PlayCount}x"))}"); break;
            case "title": { var tg = Library.Games.First(g => g.RawName == Rest(1).Split('|')[0]); tg.Title = Rest(1).Split('|')[1]; Library.Save(tg); Library.NotifyChanged(); break; }
            case "games": Log.Write("TEST oyunlar: " + string.Join(", ", Library.Games.OrderBy(g => g.RawName).Select(g => $"{g.RawName}={g.System?.ShortId}{(Path.IsPathRooted(g.RomPath) ? "(yerinde)" : "")}[{Path.GetExtension(g.RomPath)}]")) + " | hatalar: " + string.Join(", ", Importer.Failures.Select(f => $"{f.File}:{f.Kind}"))); break;
            case "mouse": // mouse lock|key|move dx dy adım|state
                {
                    var mv = Games.CurrentView!;
                    if (A(1) == "lock") mv.CaptureMouse();
                    else if (A(1) == "key") mv.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.F10, KeyModifiers = Avalonia.Input.KeyModifiers.Control, Source = mv });
                    else if (A(1) == "move") { var p = A(2).Split(' ').Select(int.Parse).ToArray(); for (var i = 0; i < p[2]; i++) { OpenEmu.Input.MouseLock.Nudge(p[0], p[1]); await Task.Delay(8); } }
                    else Log.Write($"TEST fare: kilitli={OpenEmu.Input.MouseLock.Active} pencere etkin={(TopLevel.GetTopLevel(mv) as Window)?.IsActive} çubuk={mv._hud.Opacity}");
                    break;
                }
            case "updates": if (A(1) == "check") _ = Updates.Check(); else _ = Updates.Watch(); break;
            case "selected": Log.Write($"TEST seçili: {w.Library_.Side.Selected switch { GameSystem gs2 => gs2.ShortId, Collection c2 => c2.Name, _ => "yok" }}"); break;
            case "rowat": { var (rs, rp) = (w.Library_.Side.DevRow(A(1)), w.RenderScaling); Log.Write($"TEST satir {A(1)}: {rs.X},{rs.Y} genislik={rs.Width}"); break; }
            case "unmapped": foreach (var us in Systems.All) { var no = us.Controls.SelectMany(c => c.Groups).SelectMany(g => g).Where(r => r.Key is not null && !SpecialKeys.IsSpecial(r.Key) && (us.ShortId == "wii" ? null : OpenEmu.Input.RetroMap.For(us, r.Key)) is null).Select(r => $"{r.Key}[{r.Label}]").ToList(); if (no.Count > 0 && us.ShortId != "wii") Log.Write($"TEST tabloda yok {us.ShortId}: {string.Join(" ", no)}"); } break;
            case "log": Log.Write("TEST " + Rest(1)); break;
            case "fit": { var ag = Library.Games.First(g => g.Name == Rest(2)); var af = Accessories.For(ag, CoreStore.Get(A(1))!); Log.Write($"TEST aksesuar {ag.Name}/{A(1)}: [{af.Tags}] kapılar={string.Join(",", af.Ports.Select(p => p == Accessories.Leave ? "çekirdek" : p.ToString()))} disk={af.Discs} sbi={af.NeedsSbi} eksik={string.Join(";", af.MissingSbi(ag))} takım={string.Join(";", DiskSets.Of(ag).Select(x => x.Name))} {string.Join(" ", af.Options.Select(o => o.Key + "=" + o.Value))}"); break; }
            case "md5": { var hg = Library.Games.First(g => g.Name == Rest(2)); hg.Md5 = A(1); break; } // tabloda olan bir oyunun yerine geçirir
            case "quit": w.Close(); break;
            default: throw new InvalidDataException(line);
        }
        await Task.Delay(30);
    }

    /// <summary>shot dosya.png [pencere başlığı]</summary>
    static void Shot(string path, string title)
    {
        var life = (Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
        var w = title.Length == 0 ? App.MainWin! : life.Windows.FirstOrDefault(x => x.Title == title) ?? life.Windows.Last(); const double k = 1;
        using var b = new RenderTargetBitmap(new PixelSize((int)(w.ClientSize.Width * k), (int)(w.ClientSize.Height * k)), new Vector(96 * k, 96 * k)); b.Render(w); b.Save(path); Log.Write($"TEST görüntü {path} {w.ClientSize}");
    }
}
