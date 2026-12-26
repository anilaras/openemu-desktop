/* OpenGL kullanan (donanım hızlandırmalı) çekirdek yolunu sınayan test çekirdeği.
 * Windows: clang -shared -O2 -o mupen64plus_next_libretro.dll testcore_gl.c
 * Beklenen görüntü: sol üst kırmızı, sağ üst yeşil, sol alt mavi, sağ alt beyaz; ortada kayan sarı şerit. */
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#include <string.h>
#ifdef _WIN32
#define API __declspec(dllexport)
#define GLAPI __stdcall
#else
#define API __attribute__((visibility("default")))
#define GLAPI
#endif
#define W 320
#define H 240
struct system_info { const char *name, *version, *ext; bool need_fullpath, block_extract; };
struct geometry { unsigned bw, bh, mw, mh; float aspect; };
struct av_info { struct geometry geo; double fps, rate; };
struct game_info { const char *path; const void *data; size_t size; const char *meta; };
struct hw_render {
    int type; void (*reset)(void); uintptr_t (*get_fb)(void); void *(*get_proc)(const char *);
    bool depth, stencil, bottom_left; unsigned major, minor; bool cache; void (*destroy)(void); bool debug;
};
typedef bool (*env_t)(unsigned, void *);
typedef void (*video_t)(const void *, unsigned, unsigned, size_t);
typedef size_t (*batch_t)(const int16_t *, size_t);
static env_t env; static video_t video; static batch_t batch; static void (*poll)(void);
static struct hw_render hw; static unsigned frame; static bool ready;
static void (GLAPI *BindFramebuffer)(unsigned, unsigned); static void (GLAPI *ClearColor)(float, float, float, float);
static void (GLAPI *Clear)(unsigned); static void (GLAPI *Scissor)(int, int, int, int); static void (GLAPI *Enable)(unsigned); static void (GLAPI *Disable)(unsigned);

static void on_reset(void)
{
    BindFramebuffer = hw.get_proc("glBindFramebuffer"); ClearColor = hw.get_proc("glClearColor"); Clear = hw.get_proc("glClear");
    Scissor = hw.get_proc("glScissor"); Enable = hw.get_proc("glEnable"); Disable = hw.get_proc("glDisable");
    ready = BindFramebuffer && ClearColor && Clear && Scissor && Enable && Disable;
}
static void on_destroy(void) { ready = false; }

API unsigned retro_api_version(void) { return 1; }
API void retro_set_environment(env_t e) { env = e; }
API void retro_set_video_refresh(video_t v) { video = v; }
API void retro_set_audio_sample(void (*a)(int16_t, int16_t)) { (void)a; }
API void retro_set_audio_sample_batch(batch_t b) { batch = b; }
API void retro_set_input_poll(void (*p)(void)) { poll = p; }
API void retro_set_input_state(int16_t (*s)(unsigned, unsigned, unsigned, unsigned)) { (void)s; }
API void retro_init(void) { int fmt = 1; env(10, &fmt); }
API void retro_deinit(void) { }
API void retro_get_system_info(struct system_info *i) { memset(i, 0, sizeof *i); i->name = "GL Test Core"; i->version = "1.0"; i->ext = "z64"; }
API void retro_get_system_av_info(struct av_info *i) { i->geo.bw = i->geo.mw = W; i->geo.bh = i->geo.mh = H; i->geo.aspect = 4.0f / 3; i->fps = 60; i->rate = 48000; }
API void retro_set_controller_port_device(unsigned p, unsigned d) { (void)p; (void)d; }
API void retro_reset(void) { frame = 0; }
API bool retro_load_game(const struct game_info *g)
{
    (void)g; hw.type = 3; hw.major = 3; hw.minor = 3; hw.reset = on_reset; hw.destroy = on_destroy; hw.depth = true; hw.bottom_left = true; frame = 0;
    return env(14, &hw);
}
API bool retro_load_game_special(unsigned t, const struct game_info *g, size_t n) { (void)t; (void)g; (void)n; return false; }
API void retro_unload_game(void) { }
API unsigned retro_get_region(void) { return 0; }
API size_t retro_serialize_size(void) { return sizeof frame; }
API bool retro_serialize(void *d, size_t n) { if (n < sizeof frame) return false; memcpy(d, &frame, sizeof frame); return true; }
API bool retro_unserialize(const void *d, size_t n) { if (n < sizeof frame) return false; memcpy(&frame, d, sizeof frame); return true; }
API void retro_cheat_reset(void) { }
API void retro_cheat_set(unsigned i, bool e, const char *c) { (void)i; (void)e; (void)c; }
API void *retro_get_memory_data(unsigned id) { (void)id; return 0; }
API size_t retro_get_memory_size(unsigned id) { (void)id; return 0; }

static void box(int x, int y, int w, int h, float r, float g, float b) { Scissor(x, y, w, h); ClearColor(r, g, b, 1); Clear(0x4000); }
API void retro_run(void)
{
    static int16_t silence[1600]; poll(); frame++;
    if (ready) {
        BindFramebuffer(0x8D40, (unsigned)hw.get_fb()); Enable(0x0C11);
        box(0, H / 2, W / 2, H / 2, 1, 0, 0); box(W / 2, H / 2, W / 2, H / 2, 0, 1, 0);
        box(0, 0, W / 2, H / 2, 0, 0, 1); box(W / 2, 0, W / 2, H / 2, 1, 1, 1);
        box(frame % W, H / 2 - 8, 40, 16, 1, 1, 0); Disable(0x0C11);
        video((void *)-1, W, H, 0);
    }
    batch(silence, 800);
}