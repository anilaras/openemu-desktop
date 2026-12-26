/* Uygulamanın libretro katmanını gerçek bir ROM/çekirdek olmadan sınamak için küçük bir çekirdek.
 * Windows: clang -shared -O2 -o nestopia_libretro.dll testcore.c
 * Linux:   cc -shared -fPIC -O2 -o nestopia_libretro.so testcore.c -lm
 * Çökme sınaması: test_crash seçeneği (segfault / hang) ya da "CRASH" (yüklerken) / "SCRASH" (durum yüklerken) ile başlayan ROM.
 * Kayan renk çizgileri çizer, basılı tuşları alttaki kutularla gösterir, sinüs sesi üretir. */
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#include <string.h>
#include <math.h>
#ifdef _WIN32
#define API __declspec(dllexport)
#else
#define API __attribute__((visibility("default")))
#endif
#define W 256
#define H 240

struct system_info { const char *name, *version, *ext; bool need_fullpath, block_extract; };
struct geometry { unsigned bw, bh, mw, mh; float aspect; };
struct av_info { struct geometry geo; double fps, rate; };
struct game_info { const char *path; const void *data; size_t size; const char *meta; };
struct variable { const char *key, *value; };
struct descriptor { unsigned port, device, index, id; const char *desc; };

typedef bool (*env_t)(unsigned, void *);
typedef void (*video_t)(const void *, unsigned, unsigned, size_t);
typedef size_t (*batch_t)(const int16_t *, size_t);
typedef void (*poll_t)(void);
typedef int16_t (*state_t)(unsigned, unsigned, unsigned, unsigned);

static env_t env; static video_t video; static batch_t batch; static poll_t poll; static state_t input;
static struct { uint32_t frame; double phase; uint32_t x, y; uint32_t resets; } st;
static uint8_t sram[8192];
static uint32_t fb[W * H];
static uint32_t rom_sum;
static bool invert, crash_state; static int crash; static volatile int *null_ptr;

static void read_options(void)
{
    struct variable v = { "test_palette", 0 };
    invert = env(15, &v) && v.value && !strcmp(v.value, "inverted");
    v.key = "test_crash"; v.value = 0; crash = env(15, &v) && v.value ? !strcmp(v.value, "segfault") ? 1 : !strcmp(v.value, "hang") ? 2 : 0 : 0;
}

API unsigned retro_api_version(void) { return 1; }
API void retro_set_environment(env_t e)
{
    static const struct variable vars[] = { { "test_palette", "Palette; normal|inverted" }, { "test_region", "Region; auto|ntsc|pal" }, { "test_crash", "Crash; none|segfault|hang" }, { 0, 0 } };
    env = e; env(16, (void *)vars);
}
API void retro_set_video_refresh(video_t v) { video = v; }
API void retro_set_audio_sample(void (*a)(int16_t, int16_t)) { (void)a; }
API void retro_set_audio_sample_batch(batch_t b) { batch = b; }
API void retro_set_input_poll(poll_t p) { poll = p; }
API void retro_set_input_state(state_t s) { input = s; }
API void retro_init(void) { int fmt = 1; env(10, &fmt); }
API void retro_deinit(void) { }
API void retro_get_system_info(struct system_info *i) { memset(i, 0, sizeof *i); i->name = "Test Core"; i->version = "1.0"; i->ext = "nes"; }
API void retro_get_system_av_info(struct av_info *i)
{
    i->geo.bw = i->geo.mw = W; i->geo.bh = i->geo.mh = H; i->geo.aspect = 4.0f / 3; i->fps = 60.0988; i->rate = 48000;
}
API void retro_set_controller_port_device(unsigned p, unsigned d) { (void)p; (void)d; }
API void retro_reset(void) { uint32_t r = st.resets + 1; memset(&st, 0, sizeof st); st.resets = r; }
API bool retro_load_game(const struct game_info *g)
{
    static const struct descriptor d[] = { { 0, 1, 0, 8, "A" }, { 0, 1, 0, 0, "B" }, { 0, 0, 0, 0, 0 } };
    env(11, (void *)d);
    if (!g || !g->data || !g->size) return false;
    if (g->size > 5 && !memcmp(g->data, "CRASH", 5)) *null_ptr = 1;
    crash_state = g->size > 6 && !memcmp(g->data, "SCRASH", 6);
    for (size_t i = 0; i < g->size; i++) rom_sum = rom_sum * 31 + ((const uint8_t *)g->data)[i];
    memset(&st, 0, sizeof st); st.x = 120; st.y = 100;
    read_options();
    return true;
}
API bool retro_load_game_special(unsigned t, const struct game_info *g, size_t n) { (void)t; (void)g; (void)n; return false; }
API void retro_unload_game(void) { }
API unsigned retro_get_region(void) { return 0; }
API size_t retro_serialize_size(void) { return sizeof st; }
API bool retro_serialize(void *d, size_t n) { if (n < sizeof st) return false; memcpy(d, &st, sizeof st); return true; }
API bool retro_unserialize(const void *d, size_t n) { if (crash_state) *null_ptr = 1; if (n < sizeof st) return false; memcpy(&st, d, sizeof st); return true; }
API void retro_cheat_reset(void) { }
API void retro_cheat_set(unsigned i, bool e, const char *c) { (void)i; if (e && c[0] == 'X') st.x = 10; }
API void *retro_get_memory_data(unsigned id) { return id == 0 ? sram : 0; }
API size_t retro_get_memory_size(unsigned id) { return id == 0 ? sizeof sram : 0; }

API void retro_run(void)
{
    bool upd = false; uint16_t keys = 0; int16_t snd[2048];
    if (env(17, &upd) && upd) read_options();
    poll(); if (crash == 1) *null_ptr = 1; while (crash == 2) { }
    for (unsigned i = 0; i < 16; i++) if (input(0, 1, 0, i)) keys |= 1u << i;
    if (keys & 1 << 4) st.y -= 2; if (keys & 1 << 5) st.y += 2; if (keys & 1 << 6) st.x -= 2; if (keys & 1 << 7) st.x += 2;
    st.x &= 255; st.y %= H; st.frame++;
    if (keys & 1 << 8) sram[0]++;

    for (unsigned y = 0; y < H; y++) for (unsigned x = 0; x < W; x++) {
        unsigned v = ((x + st.frame) / 16 + y / 16) & 7;
        uint32_t c = ((v & 4) ? 0x90 : 0x20) << 16 | ((v & 2) ? 0x80 : 0x28) << 8 | ((v & 1) ? 0xB0 : 0x40);
        if (x < 2 || y < 2 || x >= W - 2 || y >= H - 2) c = 0xFFFFFF;
        if (y >= 220 && y < 232 && x >= 32 && x < 224) c = (keys >> ((x - 32) / 12) & 1) && (x - 32) % 12 > 1 ? 0x40FF40 : 0x101010;
        if (x - st.x < 12 && y - st.y < 12) c = 0xFFE040;
        fb[y * W + x] = invert ? c ^ 0xFFFFFF : c;
    }
    video(fb, W, H, W * 4);

    unsigned n = 48000 / 60 - (st.frame % 3 == 0); double f = keys & 1 << 8 ? 660 : 330;
    for (unsigned i = 0; i < n; i++) { st.phase += f * 6.283185307 / 48000; snd[i * 2] = snd[i * 2 + 1] = (int16_t)(sin(st.phase) * 2500); }
    st.phase = fmod(st.phase, 6.283185307);
    batch(snd, n);
}
