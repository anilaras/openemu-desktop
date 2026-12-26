/* libICE / libSM kurulu olmayan sade Linux sistemleri için boş yedek (bkz. Program.cs).
 * Derleme: cc -shared -fPIC -Os -s -nostdlib -o ../../src/OpenEmu/Native/linux-x64/libxsession-stub.so xsession-stub.c
 * Oturum yöneticisine bağlanma isteğini reddeder; uygulama oturum yönetimi olmadan çalışır. */
#define API __attribute__((visibility("default")))
API int IceAddConnectionWatch(void *proc, void *data) { (void)proc; (void)data; return 0; }
API void IceRemoveConnectionWatch(void *proc, void *data) { (void)proc; (void)data; }
API int IceProcessMessages(void *c, void *w, void *r) { (void)c; (void)w; (void)r; return 2; }
API void *IceSetErrorHandler(void *h) { (void)h; return 0; }
API void *IceSetIOErrorHandler(void *h) { (void)h; return 0; }
API int IceCloseConnection(void *c) { (void)c; return 0; }
API void *SmcOpenConnection(void *a, void *b, int c, int d, unsigned long e, void *f, void *g, void *h, int len, char *err) { (void)a; (void)b; (void)c; (void)d; (void)e; (void)f; (void)g; (void)h; if (err && len > 0) err[0] = 0; return 0; }
API int SmcCloseConnection(void *c, int n, void *r) { (void)c; (void)n; (void)r; return 0; }
API void *SmcSetErrorHandler(void *h) { (void)h; return 0; }
API void *SmcGetIceConnection(void *c) { (void)c; return 0; }