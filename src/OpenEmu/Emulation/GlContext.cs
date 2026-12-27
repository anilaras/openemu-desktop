using OpenEmu.Core;
using SDL;
using static SDL.SDL3;

namespace OpenEmu.Emulation;

/// <summary>3B çekirdekler (N64, PSP, GameCube...) için gizli SDL penceresinde OpenGL bağlamı; kareler FBO'dan okunur.</summary>
public sealed unsafe class SdlGlContext : IHwContext
{
    SDL_Window* _win; SDL_GLContextState* _ctx;
    uint _fbo, _color, _depth;
    int _w, _h;
    uint[] _tmp = Array.Empty<uint>();

    delegate* unmanaged<int, uint*, void> _genFb, _genRb, _genTex, _delFb, _delRb, _delTex;
    delegate* unmanaged<uint, uint, void> _bindFb, _bindRb, _bindTex;
    delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void> _texImage;
    delegate* unmanaged<uint, uint, int, void> _texParam;
    delegate* unmanaged<uint, uint, uint, uint, int, void> _fbTex;
    delegate* unmanaged<uint, uint, uint, uint, void> _fbRb;
    delegate* unmanaged<uint, uint, int, int, void> _rbStorage;
    delegate* unmanaged<uint, uint> _check;
    delegate* unmanaged<int, int, int, int, uint, uint, void*, void> _readPixels;
    delegate* unmanaged<uint, int, void> _pixelStore;
    delegate* unmanaged<uint, int*, void> _getInt; delegate* unmanaged<uint, uint, void> _bindBuf;

    /// <summary>Bağlam, istenen değil ekran kartının verdiği en yeni sürümle açılsın.</summary>
    public static bool Newest;
    public static IHwContext? Create(bool core, int major, int minor)
    {
        try { return new SdlGlContext(core, major, minor); }
        catch (Exception e) { Log.Write($"OpenGL: {e.Message}"); return null; }
    }

    SdlGlContext(bool core, int major, int minor)
    {
        if (!SDL_InitSubSystem(SDL_InitFlags.SDL_INIT_VIDEO)) throw new InvalidOperationException(SDL_GetError());
        SDL_GL_ResetAttributes();
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_PROFILE_MASK, core ? 1 : 2);
        // Çekirdeğin istediği sürüm alt sınırdır; Newest işaretliyse önce en yenisi denenir.
        var tries = new List<(int, int)>(); if (core && Newest) tries.AddRange(new[] { (4, 6), (4, 5), (4, 3), (4, 1) }); tries.Add(core ? (Math.Max(3, major), major < 3 ? 3 : minor) : (0, 0)); var error = "";
        foreach (var (a, b) in tries)
        {
            if (a > 0) { SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_MAJOR_VERSION, a); SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_MINOR_VERSION, b); }
            _win = SDL_CreateWindow("OpenEmu GL", 64, 64, SDL_WindowFlags.SDL_WINDOW_OPENGL | SDL_WindowFlags.SDL_WINDOW_HIDDEN); if (_win == null) { error = SDL_GetError() ?? ""; continue; }
            _ctx = SDL_GL_CreateContext(_win); if (_ctx != null) break; error = SDL_GetError() ?? ""; SDL_DestroyWindow(_win); _win = null;
        }
        if (_ctx == null) throw new InvalidOperationException(error);
        var str = (delegate* unmanaged<uint, byte*>)GetProc("glGetString"); if (str != null) Log.Write($"OpenGL {System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)str(0x1F02))} — {System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)str(0x1F01))}");
        SDL_GL_SetSwapInterval(0);

        _genFb = (delegate* unmanaged<int, uint*, void>)Need("glGenFramebuffers"); _delFb = (delegate* unmanaged<int, uint*, void>)Need("glDeleteFramebuffers");
        _genRb = (delegate* unmanaged<int, uint*, void>)Need("glGenRenderbuffers"); _delRb = (delegate* unmanaged<int, uint*, void>)Need("glDeleteRenderbuffers");
        _genTex = (delegate* unmanaged<int, uint*, void>)Need("glGenTextures"); _delTex = (delegate* unmanaged<int, uint*, void>)Need("glDeleteTextures");
        _bindFb = (delegate* unmanaged<uint, uint, void>)Need("glBindFramebuffer"); _bindRb = (delegate* unmanaged<uint, uint, void>)Need("glBindRenderbuffer");
        _bindTex = (delegate* unmanaged<uint, uint, void>)Need("glBindTexture");
        _texImage = (delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void>)Need("glTexImage2D");
        _texParam = (delegate* unmanaged<uint, uint, int, void>)Need("glTexParameteri");
        _fbTex = (delegate* unmanaged<uint, uint, uint, uint, int, void>)Need("glFramebufferTexture2D");
        _fbRb = (delegate* unmanaged<uint, uint, uint, uint, void>)Need("glFramebufferRenderbuffer");
        _rbStorage = (delegate* unmanaged<uint, uint, int, int, void>)Need("glRenderbufferStorage");
        _check = (delegate* unmanaged<uint, uint>)Need("glCheckFramebufferStatus");
        _readPixels = (delegate* unmanaged<int, int, int, int, uint, uint, void*, void>)Need("glReadPixels");
        _pixelStore = (delegate* unmanaged<uint, int, void>)Need("glPixelStorei"); _getInt = (delegate* unmanaged<uint, int*, void>)Need("glGetIntegerv"); _bindBuf = (delegate* unmanaged<uint, uint, void>)Need("glBindBuffer");
    }

    nint Need(string n) => GetProc(n) is var p && p != 0 ? p : throw new InvalidOperationException($"{n} yok");
    public nint GetProc(string name) => SDL_GL_GetProcAddress(name);
    public nuint Framebuffer => _fbo;

    public void Prepare(int width, int height, bool depth, bool stencil)
    {
        SDL_GL_MakeCurrent(_win, _ctx);
        if (_fbo != 0 && width <= _w && height <= _h) return;
        Release();
        _w = Math.Max(64, width); _h = Math.Max(64, height);
        uint id;
        _genTex(1, &id); _color = id;
        _bindTex(0x0DE1, _color);
        _texImage(0x0DE1, 0, 0x8058, _w, _h, 0, 0x1908, 0x1401, null); // RGBA8
        _texParam(0x0DE1, 0x2801, 0x2600); _texParam(0x0DE1, 0x2800, 0x2600);
        _bindTex(0x0DE1, 0);
        _genFb(1, &id); _fbo = id;
        _bindFb(0x8D40, _fbo);
        _fbTex(0x8D40, 0x8CE0, 0x0DE1, _color, 0);
        if (depth || stencil)
        {
            _genRb(1, &id); _depth = id;
            _bindRb(0x8D41, _depth); _rbStorage(0x8D41, 0x88F0, _w, _h); // DEPTH24_STENCIL8
            _fbRb(0x8D40, 0x821A, 0x8D41, _depth); _bindRb(0x8D41, 0);
        }
        var st = _check(0x8D40);
        if (st != 0x8CD5) throw new InvalidOperationException($"FBO 0x{st:X}");
    }

    /// <summary>
    /// SET_HW_SHARED_CONTEXT: çekirdek (Dolphin) OpenGL durumunu kendi izler ve değişmediğine güvenir. Bizim bağladığımız çizim hedefi
    /// karenin ilk nesnelerini (gökyüzü, uzak binalar) yutuyordu; bu yüzden hiçbir şey bağlanmaz, okurken değişen her şey geri konur.
    /// </summary>
    public bool KeepState { get; set; }
    public void Bind() { SDL_GL_MakeCurrent(_win, _ctx); if (!KeepState) _bindFb(0x8D40, _fbo); }

    public void ReadFrame(uint* dst, int w, int h, bool bottomLeft)
    {
        if (!KeepState) { Read(dst, w, h, bottomLeft); return; }
        int read, pack, align, row, skipX, skipY; _getInt(0x8CAA, &read); _getInt(0x88ED, &pack); _getInt(0x0D05, &align); _getInt(0x0D02, &row); _getInt(0x0D04, &skipX); _getInt(0x0D03, &skipY); // READ_FRAMEBUFFER, PIXEL_PACK_BUFFER ve PACK_*
        if (pack != 0) _bindBuf(0x88EB, 0); _pixelStore(0x0D04, 0); _pixelStore(0x0D03, 0);
        Read(dst, w, h, bottomLeft);
        _bindFb(0x8CA8, (uint)read); if (pack != 0) _bindBuf(0x88EB, (uint)pack); _pixelStore(0x0D05, align); _pixelStore(0x0D02, row); _pixelStore(0x0D04, skipX); _pixelStore(0x0D03, skipY);
    }
    void Read(uint* dst, int w, int h, bool bottomLeft)
    {
        _bindFb(0x8CA8, _fbo); // READ_FRAMEBUFFER
        _pixelStore(0x0D05, 4); _pixelStore(0x0D02, 0);
        var n = w * h;
        if (!bottomLeft) { _readPixels(0, 0, w, h, 0x80E1, 0x1401, dst); LibretroCore.Opaque(dst, dst, n); return; }
        if (_tmp.Length < n) _tmp = new uint[n];
        fixed (uint* t = _tmp)
        {
            _readPixels(0, 0, w, h, 0x80E1, 0x1401, t); // BGRA
            for (var y = 0; y < h; y++) LibretroCore.Opaque(t + (h - 1 - y) * w, dst + y * w, w);
        }
    }

    void Release()
    {
        uint id;
        if (_fbo != 0) { id = _fbo; _delFb(1, &id); _fbo = 0; }
        if (_color != 0) { id = _color; _delTex(1, &id); _color = 0; }
        if (_depth != 0) { id = _depth; _delRb(1, &id); _depth = 0; }
    }

    public void Dispose()
    {
        if (_ctx == null) return;
        SDL_GL_MakeCurrent(_win, _ctx); Release();
        SDL_GL_MakeCurrent(_win, null);
        SDL_GL_DestroyContext(_ctx); SDL_DestroyWindow(_win); _ctx = null; _win = null;
    }
}
