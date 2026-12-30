/* Desk panel for the 1600x600 screen (the framebuffer is 600x1600 portrait).
 *
 * The PC program sends every element as a picture. This program shows them, animates page swipes, the mascot and
 * the song progress, keeps the clock and reports touches.
 *
 *   deskstrip                               run on the screen
 *   deskstrip --link                        connect stdin/stdout to the running panel (used by the PC over SSH)
 *   deskstrip --snapshot out.ppm [script]   run a script of protocol lines and save the picture
 *
 * PC to screen, a picture's bytes follow its line:
 *   time MS TZMIN                 Unix time in ms, minutes east of UTC
 *   cfg h24|date|walk|clock 0/1
 *   cfg bright 0-255
 *   cfg offdark 0/1               go dark instead of showing the standby view without a PC
 *   cfg night 0/1                 red and dim standby at night
 *   cfg base 20-255               daytime brightness of the standby view
 *   place LAT LON TOWN            for the weather in the standby view
 *   img ID Z X Y W H N            picture (QOI), Z orders them
 *   del ID
 *   page S I N W H                page I of slider S (A keys, B list)
 *   pages S N CUR                 number of pages
 *   show S 0|1
 *   area ID L X Y W H STYLE       touch area; layer L: 0 main, 10+I page I of A, 100+I page I of B
 *   noarea L
 *   prog X Y W H POS DUR PLAYING  song progress
 *   mascot MOOD X Y MSPERLOOP     -1 hides it
 *   ping
 *   ready | bye                   show the panel | the standby view
 *
 * Screen to PC: hello VERSION, sum ID HASH.., dn/up/tap/hold ID [fraction], page S I, wake, pong
 */
#define _GNU_SOURCE
#include "assets.h"
#include <errno.h>
#include <fcntl.h>
#include <poll.h>
#include <signal.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/ioctl.h>
#include <sys/mman.h>
#include <sys/socket.h>
#include <sys/stat.h>
#include <sys/time.h>
#include <sys/un.h>
#include <time.h>
#include <unistd.h>
#include <linux/fb.h>
#include <linux/input.h>
#include <dirent.h>

#define VERSION 1
#define W 1600
#define H 600
#define SOCK "/var/run/panel.sock"
#define PIDF "/var/run/panel.pid"
typedef uint32_t px;
extern const uint8_t assets_bin[];
#define BG ((const px *)(assets_bin + BG_OFF))
#define BG0 ((const px *)(assets_bin + BG0_OFF))

typedef struct {
    int x, y, w, h;
} rect;

static px *buf; /* landscape picture */
/* stride in pixels */
static void *fb;
static int fb_stride, fb16, fbfd = -1, snapshot;

static uint32_t now_ms(void)
{
    struct timespec t;
    clock_gettime(CLOCK_MONOTONIC, &t);
    return (uint32_t)(t.tv_sec * 1000ull + t.tv_nsec / 1000000);
}

static rect clip; /* everything below draws inside this */

static rect isect(rect a, rect b)
{
    int x = a.x > b.x ? a.x : b.x, y = a.y > b.y ? a.y : b.y;
    int r = a.x + a.w < b.x + b.w ? a.x + a.w : b.x + b.w, t = a.y + a.h < b.y + b.h ? a.y + a.h : b.y + b.h;
    return (rect){x, y, r > x ? r - x : 0, t > y ? t - y : 0};
}

static inline px mix(px d, px s, unsigned a) /* a 0..255 */
{
    a += a >> 7;
    uint32_t rb = d & 0xFF00FF, g = d & 0xFF00;
    rb += (((s & 0xFF00FF) - rb) * a) >> 8;
    g += (((s & 0xFF00) - g) * a) >> 8;
    return (rb & 0xFF00FF) | (g & 0xFF00);
}

static void blit(const px *s, int x, int y, int w, int h, int alpha)
{
    rect r = isect(clip, (rect){x, y, w, h});
    for (int j = r.y; j < r.y + r.h; j++) {
        const px *a = s + (size_t)(j - y) * w + (r.x - x);
        px *d = buf + (size_t)j * W + r.x;
        if (!alpha)
            memcpy(d, a, (size_t)r.w * 4);
        else
            for (int i = 0; i < r.w; i++) {
                unsigned v = a[i] >> 24;
                if (v == 255)
                    d[i] = a[i];
                else if (v)
                    d[i] = mix(d[i], a[i], v);
            }
    }
}

static void fill(rect q, px c, unsigned a)
{
    rect r = isect(clip, q);
    for (int j = r.y; j < r.y + r.h; j++) {
        px *d = buf + (size_t)j * W + r.x;
        for (int i = 0; i < r.w; i++)
            d[i] = mix(d[i], c, a);
    }
}

static int strip(const strip_t *s, int x8, int y, px c, int draw) /* returns the new x in 1/8 px */
{
    int x = (x8 + 4) / 8 - s->pad;
    if (draw) {
        const uint8_t *m = assets_bin + s->off;
        rect r = isect(clip, (rect){x, y, s->w, s->h});
        for (int j = r.y; j < r.y + r.h; j++) {
            const uint8_t *a = m + (size_t)(j - y) * s->w + (r.x - x);
            px *d = buf + (size_t)j * W + r.x;
            for (int i = 0; i < r.w; i++)
                if (a[i])
                    d[i] = mix(d[i], c, a[i]);
        }
    }
    return x8 + s->adv;
}

static void round_dark(rect q, int rad, unsigned a) /* darkens a rounded rectangle */
{
    for (int j = 0; j < q.h; j++) {
        int e = j < rad ? rad - j : j >= q.h - rad ? rad - (q.h - 1 - j) : 0, in = 0;
        if (e) {
            while ((rad - in) * (rad - in) + (e - 1) * (e - 1) > rad * rad && in < rad)
                in++;
        }
        fill((rect){q.x + in, q.y + j, q.w - 2 * in, 1}, 0x060607, a);
    }
}

static px *qoi_decode(const uint8_t *p, size_t n, int w, int h, int *alpha)
{
    size_t cnt = (size_t)w * h, i = 0;
    px *o = malloc(cnt * 4);
    if (!o)
        return NULL;
    uint8_t ix[64][4];
    memset(ix, 0, sizeof ix);
    uint8_t r = 0, g = 0, b = 0, a = 255;
    const uint8_t *e = p + n;
    int al = 0;
    while (i < cnt) {
        int run = 1;
        if (p >= e) {
            free(o);
            return NULL;
        }
        int c = *p++;
        if (c == 0xFE) {
            if (e - p < 3)
                break;
            r = p[0];
            g = p[1];
            b = p[2];
            p += 3;
        } else if (c == 0xFF) {
            if (e - p < 4)
                break;
            r = p[0];
            g = p[1];
            b = p[2];
            a = p[3];
            p += 4;
        } else if (c >> 6 == 0) {
            r = ix[c][0];
            g = ix[c][1];
            b = ix[c][2];
            a = ix[c][3];
        } else if (c >> 6 == 1) {
            r += (c >> 4 & 3) - 2;
            g += (c >> 2 & 3) - 2;
            b += (c & 3) - 2;
        } else if (c >> 6 == 2) {
            if (p >= e)
                break;
            int d = *p++, vg = (c & 63) - 32;
            r += vg - 8 + (d >> 4);
            g += vg;
            b += vg - 8 + (d & 15);
        } else
            run = (c & 63) + 1;
        uint8_t *k = ix[(r * 3 + g * 5 + b * 7 + a * 11) % 64];
        k[0] = r;
        k[1] = g;
        k[2] = b;
        k[3] = a;
        if (a != 255)
            al = 1;
        px v = (px)a << 24 | (px)r << 16 | (px)g << 8 | b;
        while (run-- && i < cnt)
            o[i++] = v;
    }
    if (i < cnt) {
        free(o);
        return NULL;
    }
    if (alpha)
        *alpha = al;
    return o;
}

static uint32_t hash(const uint8_t *p, size_t n)
{
    uint32_t h = 2166136261u;
    while (n--)
        h = (h ^ *p++) * 16777619u;
    return h;
}

#define NSLOT 64

static struct slot {
    char id[12];
    int z, x, y, w, h, alpha;
    px *p;
    uint32_t sum;
} slot[NSLOT];

static int nslot;
#define NPAGE 24

static struct slider {
    rect r;
    int n, cur, shown, full;
    px *p[NPAGE];
    int w[NPAGE], h[NPAGE];
    uint32_t sum[NPAGE];
    float off, v;
    int drag, anim;
    uint8_t *q[NPAGE];
    size_t qn[NPAGE];
} S[2] = {{{1061, 25, 514, 414}, 0, 0, 1, 0}, {{496, 24, 1080, 416}, 0, 0, 0, 0}};

#define NAREA 256

static struct area {
    char id[16];
    int l, style;
    rect r;
} area[NAREA];

static int narea;

static int online, h24 = 1, show_date = 1, offdark, bye, bright = 215, light_on = 1, off_btn;
static uint32_t last_rx, off_since, wake_until;
static long tzmin = 60;

static struct {
    int x, y, w, h, on, play;
    long pos, dur;
    uint32_t at;
} prog;

static struct {
    int mood, x, y, ms, loaded;
    px *f[16];
    uint32_t t0;
    int frame;
} cl = {.mood = -1, .loaded = -1};

static int pressed = -1;
static uint32_t press_at;
static int held, moved, swiping = -1, px0, py0, lastx;
static uint32_t lastt;
static char out[8192];
static size_t outn;
static int cfd = -1;
static void say(const char *f, ...) __attribute__((format(printf, 1, 2)));
#include <stdarg.h>

static void say(const char *f, ...)
{
    va_list a;
    va_start(a, f);
    size_t l = sizeof out - outn;
    int n = vsnprintf(out + outn, l, f, a);
    va_end(a);
    if (n > 0 && (size_t)n < l)
        outn += n;
}

static rect dirty[16];
static int nd;

static void inval(rect r)
{
    r = isect(r, (rect){0, 0, W, H});
    if (!r.w || !r.h)
        return;
    /* merge overlapping ones */
    for (int i = 0; i < nd; i++) {
        rect q = isect(dirty[i], (rect){r.x - 4, r.y - 4, r.w + 8, r.h + 8});
        if (q.w && q.h) {
            rect d = dirty[i];
            int x = d.x < r.x ? d.x : r.x, y = d.y < r.y ? d.y : r.y;
            int x2 = d.x + d.w > r.x + r.w ? d.x + d.w : r.x + r.w, y2 = d.y + d.h > r.y + r.h ? d.y + d.h : r.y + r.h;
            dirty[i] = dirty[--nd];
            inval((rect){x, y, x2 - x, y2 - y});
            return;
        }
    }
    if (nd == 16) {
        nd = 0;
        dirty[nd++] = (rect){0, 0, W, H};
        return;
    }
    dirty[nd++] = r;
}

static void inval_all(void)
{
    nd = 0;
    inval((rect){0, 0, W, H});
}

static time_t wall(void);

static struct tm local(void) /* the PC says the time zone; alone, the screen's own rules apply (summer time) */
{
    time_t t = wall();
    struct tm m;
    if (online || snapshot) {
        t += tzmin * 60;
        gmtime_r(&t, &m);
    } else
        localtime_r(&t, &m);
    return m;
}

static void clock_text(const strip_t *dg, int x, int y, int centre, px c)
{
    struct tm t = local();
    int hh = h24 ? t.tm_hour : t.tm_hour % 12 ? t.tm_hour % 12 : 12, d[5], n = 0;
    if (hh > 9)
        d[n++] = hh / 10;
    d[n++] = hh % 10;
    d[n++] = 10;
    d[n++] = t.tm_min / 10;
    d[n++] = t.tm_min % 10;
    int w = 0;
    for (int i = 0; i < n; i++)
        w = strip(&dg[d[i]], w, 0, 0, 0);
    int p = (centre ? centre * 8 - w / 2 : x * 8);
    for (int i = 0; i < n; i++)
        p = strip(&dg[d[i]], p, y, c, 1);
}

static void date_text(const strip_t *ws, int x, int y, int centre, int sp, px c)
{
    struct tm t = local();
    const strip_t *k[3] = {&ws[t.tm_wday], &ws[7 + t.tm_mday - 1], &ws[38 + t.tm_mon]};
    int w = 2 * sp * 8;
    for (int i = 0; i < 3; i++)
        w += k[i]->adv;
    int p = centre ? centre * 8 - w / 2 : x * 8;
    for (int i = 0; i < 3; i++)
        p = strip(k[i], p, y, c, 1) + sp * 8;
}

static const rect CLK = {25, 25, 454, 257};

static rect prog_rect(void)
{
    return (rect){prog.x, prog.y, prog.w, prog.h};
}

static long prog_pos(void)
{
    long p = prog.pos + (prog.play ? (long)(now_ms() - prog.at) : 0);
    return p < 0 ? 0 : p > prog.dur ? prog.dur : p;
}

static int offline_view(void)
{
    return !online;
}

/* Pages stay packed (tens of KB); only the one or two on view are unpacked, the screen has too little memory for all. */
static void forget(struct slider *s, int i)
{
    free(s->p[i]);
    s->p[i] = NULL;
    free(s->q[i]);
    s->q[i] = NULL;
    s->qn[i] = 0;
    s->sum[i] = 0;
}

static px *page_px(struct slider *s, int i, int other)
{
    if (s->p[i] || !s->q[i])
        return s->p[i];
    for (int j = 0; j < NPAGE; j++)
        if (j != other) {
            free(s->p[j]);
            s->p[j] = NULL;
        }
    return s->p[i] = qoi_decode(s->q[i], s->qn[i], s->w[i], s->h[i], NULL);
}

static void pages_draw(struct slider *s)
{
    rect keep = clip;
    clip = isect(clip, s->r);
    if (!clip.w || !clip.h) {
        clip = keep;
        return;
    }
    int o = (int)(s->off < 0 ? s->off - .5f : s->off + .5f);
    for (int k = -1; k <= 1; k++) {
        int i = s->cur + k, x = s->r.x + o + k * s->r.w;
        rect v = {x, s->r.y, s->r.w, s->r.h}, q = isect(clip, v);
        if (!q.w)
            continue;
        if (i >= 0 && i < s->n && page_px(s, i, k ? s->cur : o < 0 ? i + 1 : i - 1))
            blit(s->p[i], x, s->r.y, s->w[i], s->h[i], 0);
        else
            for (int j = q.y; j < q.y + q.h; j++)
                memcpy(buf + (size_t)j * W + q.x, BG + (size_t)j * W + (s == S ? 1068 : 510),
                       4 * (size_t)(q.w < 500 ? q.w : 500));
    }
    if ((s->drag || s->anim) && s->n > 1)
        for (int i = 0; i < s->n; i++)
            fill((rect){s->r.x + s->r.w / 2 - s->n * 8 + i * 16 + 4, s->r.y + s->r.h - 13, 8, 4},
                 i == s->cur ? 0xE8E9EC : 0x484B51, 255);
    clip = keep;
}

#include "standby.c"

static void scene(rect r)
{
    clip = r;
    if (offline_view()) {
        standby();
        return;
    }
    blit(BG, 0, 0, W, H, 0);
    {
        rect k = clip;
        clip = isect(clip, CLK);
        if (clip.w && clip.h) {
            clock_text(DIG, 44, 45, 0, 0xE8E9EC);
            if (show_date)
                date_text(W30, 52, 209, 0, 8, 0xA2A5AC);
        }
        clip = k;
    }
    for (int i = 0; i < nslot; i++)
        if (slot[i].z < 100)
            blit(slot[i].p, slot[i].x, slot[i].y, slot[i].w, slot[i].h, slot[i].alpha);
    if (prog.on && prog.dur > 0) {
        fill(prog_rect(), 0x303237, 255);
        fill((rect){prog.x, prog.y, (int)((long long)prog_pos() * prog.w / prog.dur), prog.h}, 0xD9DBE0, 255);
    }
    if (S[0].shown && !S[1].shown)
        pages_draw(&S[0]);
    if (cl.mood >= 0 && cl.f[0])
        blit(cl.f[cl.frame], cl.x, cl.y, CLAWD_W, CLAWD_H, 1);
    if (S[1].shown) {
        pages_draw(&S[1]);
        for (int i = 0; i < nslot; i++)
            if (slot[i].z >= 100)
                blit(slot[i].p, slot[i].x, slot[i].y, slot[i].w, slot[i].h, slot[i].alpha);
    }
    if (pressed >= 0 && !moved) {
        struct area *a = &area[pressed];
        if (a->style == 1)
            fill(a->r, 0x101113, 110);
        else if (a->style == 2) { /* a key: goes down 3 px and gets darker */
            rect k = isect(a->r, (rect){0, 0, W, H - 3});
            for (int y = k.y + k.h - 1; y >= k.y + 6; y--)
                if (y >= r.y && y < r.y + r.h && y - 3 >= r.y)
                    memmove(buf + (size_t)y * W + k.x + 8, buf + (size_t)(y - 3) * W + k.x + 8, (size_t)(k.w - 16) * 4);
            round_dark(a->r, 13, 90);
        } else if (a->style == 3)
            round_dark(a->r, 16, 90);
    }
}

static void flush(rect r)
{
    if (!fb)
        return;
    /* landscape (x,y) -> portrait (599-y, x), in small blocks so the cache keeps up */
    for (int by = r.y; by < r.y + r.h; by += 32) {
        int y2 = by + 32 < r.y + r.h ? by + 32 : r.y + r.h;
        for (int x = r.x; x < r.x + r.w; x++) {
            const px *s = buf + (size_t)(y2 - 1) * W + x;
            if (!fb16) {
                px *d = (px *)fb + (size_t)x * fb_stride + (H - y2);
                for (int n = y2 - by; n--; s -= W)
                    *d++ = *s | 0xFF000000;
                continue;
            }
            /* only if the driver refuses 32-bit colour: 16 bits with ordered dithering, or dark shades turn into bands */
            static const uint8_t bayer[4][4] = {{0, 8, 2, 10}, {12, 4, 14, 6}, {3, 11, 1, 9}, {15, 7, 13, 5}};
            uint16_t *d = (uint16_t *)fb + (size_t)x * fb_stride + (H - y2);
            for (int y = y2 - 1; y >= by; y--, s -= W) {
                int t = bayer[x & 3][y & 3], R = (*s >> 16 & 255) + t / 2, G = (*s >> 8 & 255) + t / 4,
                    B = (*s & 255) + t / 2;
                *d++ = (uint16_t)((R > 255 ? 255 : R) >> 3 << 11 | (G > 255 ? 255 : G) >> 2 << 5 |
                                  (B > 255 ? 255 : B) >> 3);
            }
        }
    }
}

static void render(void)
{
    if (!nd)
        return;
    if (!light_on && !snapshot) {
        nd = 0;
        return;
    }
    rect l[16];
    int n = nd;
    memcpy(l, dirty, sizeof l);
    nd = 0;
    for (int i = 0; i < n; i++)
        scene(l[i]);
    for (int i = 0; i < n; i++)
        flush(l[i]);
}

/* The framebuffer driver only knows 16 bits; the display itself can show the same memory as 32-bit pixels. */
static volatile sig_atomic_t quit;

static void bye_sig(int s)
{
    (void)s;
    quit = 1;
}
#ifdef __riscv
#include <stdbool.h>
typedef uint32_t u32;
typedef int32_t s32;
#include "sunxi_display2.h"

static int true_colour(int on) /* 0 = done */
{
    static struct disp_layer_config was;
    static int have;
    struct disp_layer_config l;
    int fd = open("/dev/disp", O_RDWR | O_CLOEXEC);
    if (fd < 0)
        return -1;
    unsigned long a[4] = {0, (unsigned long)&l, 1, 0};
    int rc = -1;
    if (on)
        for (int i = 0; i < 16 && rc; i++) {
            memset(&l, 0, sizeof l);
            l.channel = i / 4;
            l.layer_id = i % 4;
            if (ioctl(fd, DISP_LAYER_GET_CONFIG, a) < 0 || !l.enable || l.info.mode != LAYER_MODE_BUFFER ||
                l.info.fb.size[0].width != H)
                continue;
            if (l.info.fb.format != DISP_FORMAT_RGB_565 && l.info.fb.format != DISP_FORMAT_XRGB_8888)
                continue;
            was = l;
            was.info.fb.format = DISP_FORMAT_RGB_565;
            have = 1;
            l.info.fb.format = DISP_FORMAT_XRGB_8888;
            rc = ioctl(fd, DISP_LAYER_SET_CONFIG, a) < 0 ? -1 : 0;
            if (!rc) {
                ioctl(fd, DISP_LAYER_GET_CONFIG, a);
                if (l.info.fb.format != DISP_FORMAT_XRGB_8888)
                    rc = -1;
            }
        }
    else if (have) {
        l = was;
        rc = ioctl(fd, DISP_LAYER_SET_CONFIG, a);
    }
    close(fd);
    return rc;
}
#else
static int true_colour(int on)
{
    return on;
}
#endif

/* The light needs PD22 (PWM7, brightness) and PG15 (enable) high. The driver's level counts the time PD22 is LOW: 0 is the
 * brightest, 255 is dark. Never use its "backlight disable" (0x105): that lets go of PD22, a pull-up takes it high, PG15
 * stays high too, and the light burns at full power behind a black picture. */
static void bl_enable(int on)
{
    /* 207 = PG15 */
    static int ready;
    const char *d = "/sys/class/gpio/gpio207/direction";
    int fd;
    if (!ready) {
        ready = 1;
        if (access(d, F_OK) && (fd = open("/sys/class/gpio/export", O_WRONLY | O_CLOEXEC)) >= 0) {
            if (write(fd, "207", 3) < 0)
                perror("gpio 207");
            close(fd);
        }
    }
    if ((fd = open(d, O_WRONLY | O_CLOEXEC)) >= 0) {
        if (write(fd, on ? "high" : "low", on ? 4 : 3) < 0)
            perror("PG15");
        close(fd);
    }
    /* The driver can't do better than 0.4 % on, so while dark PD22 is a plain output held low (port D: data, then pins 16-23; only 22 is in use). */
    if ((fd = open("/sys/class/sunxi_dump/write", O_WRONLY | O_CLOEXEC)) >= 0) {
        const char *w = on ? "0x02000098 0x05ffffff\n" : "0x020000a0 0x00000000,0x02000098 0x01ffffff\n";
        if (write(fd, w, strlen(w)) < 0)
            perror("PD22");
        close(fd);
    }
}

static void backlight(int v)
{
    static int last = -1, first = 1;
    if (v == last || snapshot)
        return;
    int fd = open("/dev/disp", O_RDWR | O_CLOEXEC);
    if (fd < 0)
        return;
    unsigned long a[4] = {0, (unsigned long)(v == 0 ? 255 : 255 - (v < 20 ? 20 : v > 250 ? 250 : v)), 0, 0}, b[4] = {0};
    /* something else may have disabled it */
    if (first) {
        first = 0;
        ioctl(fd, 0x104, b);
    }
    ioctl(fd, 0x102, a);
    close(fd);
    if (v == 0 || last <= 0)
        bl_enable(v > 0);
    last = v;
}

static void light(void)
{
    int v = bright, dark = !online && offdark && bye && (int32_t)(wake_until - now_ms()) <= 0;
    if (dark || off_btn)
        v = 0;
    else if (!online)
        v = standby_level();
    int was_on = light_on;
    light_on = v > 0;
    if (snapshot || !fb)
        return;
    if (light_on && !was_on) {
        if (!fb16)
            true_colour(1);
        inval_all();
        render();
    }
    backlight(v);
    /* some light always leaks, so leave nothing to see */
    if (!light_on && was_on) {
        nd = 0;
        memset(fb, 0, (size_t)fb_stride * W * (fb16 ? 2 : 4));
    }
}

/* The push button on the back (bqcc-button sends SIGUSR1): dark until the next press, or awake if it was dark for another reason. */
static volatile sig_atomic_t btn;

static void btn_sig(int s)
{
    (void)s;
    btn = 1;
}

static void button(void)
{
    btn = 0;
    if (light_on)
        off_btn = 1;
    else {
        off_btn = 0;
        if (!bright)
            bright = 100;
        wake_until = now_ms() + 30000;
        say("wake\n");
    }
    light();
    fprintf(stderr, "button: screen %s\n", light_on ? "on" : "off");
}

static void mascot_load(int m)
{
    if (cl.loaded == m || m < 0 || m > 7)
        return;
    for (int i = 0; i < 16; i++) {
        free(cl.f[i]);
        cl.f[i] = qoi_decode(assets_bin + CLAWD[m][i][0], CLAWD[m][i][1], CLAWD_W, CLAWD_H, NULL);
        if (!cl.f[i]) {
            cl.f[0] = NULL;
            return;
        }
    }
    cl.loaded = m;
    cl.t0 = now_ms();
    cl.frame = 0;
}

static rect mascot_rect(void)
{
    return (rect){cl.x, cl.y, CLAWD_W, CLAWD_H};
}

static int cmpz(const void *a, const void *b)
{
    return ((const struct slot *)a)->z - ((const struct slot *)b)->z;
}

static void set_online(int v)
{
    if (online == v)
        return;
    online = v;
    bye = v ? 0 : bye;
    off_since = now_ms();
    pressed = -1;
    swiping = -1;
    inval_all();
    light();
}

static size_t need; /* picture bytes still to come for `head` */
static char head[256];

static int sl(const char *s)
{
    return s[0] == 'B' ? 1 : 0;
}

static void line(const char *l, const uint8_t *d, size_t dn)
{
    char id[16];
    int a, b, c, e, f, g;
    long p, q;
    last_rx = now_ms();
    if (!strcmp(l, "ping"))
        say("pong\n");
    else if (!strcmp(l, "bye")) {
        bye = 1;
        set_online(0);
    } else if (!strcmp(l, "ready"))
        set_online(1);
    else if (sscanf(l, "time %ld %ld", &p, &q) == 2) {
        struct timeval t = {p / 1000, p % 1000 * 1000}, o;
        gettimeofday(&o, NULL);
        long df = labs((o.tv_sec - t.tv_sec) * 1000 + (o.tv_usec - t.tv_usec) / 1000);
        if (snapshot)
            fake_now = t.tv_sec;
        else if (df > 400)
            settimeofday(&t, NULL);
        tzmin = q;
        inval_all();
    } else if (sscanf(l, "cfg %15s %d", id, &a) == 2) {
        if (!strcmp(id, "bright")) {
            bright = a < 0 ? 0 : a > 255 ? 255 : a;
            light();
        } else if (!strcmp(id, "h24"))
            h24 = a;
        else if (!strcmp(id, "date"))
            show_date = a;
        else if (!strcmp(id, "offdark"))
            offdark = a;
        else if (!strcmp(id, "night"))
            night_on = a;
        else if (!strcmp(id, "base"))
            base = a < 20 ? 20 : a > 255 ? 255 : a;
        if (!strcmp(id, "h24") || !strcmp(id, "offdark") || !strcmp(id, "night") || !strcmp(id, "base"))
            conf_touch();
        inval(CLK);
    } else if (!strncmp(l, "place ", 6)) {
        double x, y;
        int n = 0;
        if (sscanf(l, "place %lf %lf %n", &x, &y, &n) == 2 && n && x >= -90 && x <= 90 && y >= -180 && y <= 180) {
            lat = x;
            lon = y;
            snprintf(town, sizeof town, "%s", l + n);
            conf_touch();
        }
    } else if (sscanf(l, "img %11s %d %d %d %d %d", id, &a, &b, &c, &e, &f) == 6 && d) {
        if (e < 1 || f < 1 || e > W || f > H)
            return;
        int al;
        px *o = qoi_decode(d, dn, e, f, &al);
        if (!o)
            return;
        int i = 0;
        while (i < nslot && strcmp(slot[i].id, id))
            i++;
        if (i == nslot) {
            if (nslot == NSLOT) {
                free(o);
                return;
            }
            nslot++;
            memset(&slot[i], 0, sizeof slot[i]);
            strcpy(slot[i].id, id);
        } else {
            inval((rect){slot[i].x, slot[i].y, slot[i].w, slot[i].h});
            free(slot[i].p);
        }
        slot[i].z = a;
        slot[i].x = b;
        slot[i].y = c;
        slot[i].w = e;
        slot[i].h = f;
        slot[i].alpha = al;
        slot[i].p = o;
        slot[i].sum = hash(d, dn);
        inval((rect){b, c, e, f});
        qsort(slot, nslot, sizeof *slot, cmpz);
    } else if (sscanf(l, "del %11s", id) == 1) {
        for (int i = 0; i < nslot; i++)
            if (!strcmp(slot[i].id, id)) {
                inval((rect){slot[i].x, slot[i].y, slot[i].w, slot[i].h});
                free(slot[i].p);
                memmove(slot + i, slot + i + 1, (--nslot - i) * sizeof *slot);
                break;
            }
    } else if (sscanf(l, "pages %1s %d %d", id, &a, &b) == 3) {
        struct slider *s = &S[sl(id)];
        s->n = a < 0 ? 0 : a > NPAGE ? NPAGE : a;
        s->cur = b < 0 ? 0 : b >= s->n ? (s->n ? s->n - 1 : 0) : b;
        s->off = 0;
        s->anim = s->drag = 0;
        for (int i = s->n; i < NPAGE; i++)
            forget(s, i);
        inval(s->r);
    } else if (sscanf(l, "page %1s %d %d %d", id, &a, &b, &c) == 4) { /* no bytes: forget the picture */
        struct slider *s = &S[sl(id)];
        if (a < 0 || a >= NPAGE)
            return;
        forget(s, a);
        if (d) {
            if (b != s->r.w || c != s->r.h || !(s->q[a] = malloc(dn)))
                return;
            memcpy(s->q[a], d, dn);
            s->qn[a] = dn;
            s->w[a] = b;
            s->h[a] = c;
            s->sum[a] = hash(d, dn);
        }
        if (abs(a - s->cur) < 2)
            inval(s->r);
    } else if (sscanf(l, "show %1s %d", id, &a) == 2) {
        struct slider *s = &S[sl(id)];
        s->shown = a;
        pressed = -1;
        if (s == &S[1] && !a)
            for (int i = 0; i < NPAGE; i++)
                forget(s, i);
        if (a)
            for (int i = 0; i < NPAGE; i++) {
                free(S[s == S].p[i]);
                S[s == S].p[i] = NULL;
            }
        inval_all();
    } else if (sscanf(l, "area %15s %d %d %d %d %d %d", id, &g, &a, &b, &c, &e, &f) == 7) {
        int i = 0;
        while (i < narea && (area[i].l != g || strcmp(area[i].id, id)))
            i++;
        if (i == narea) {
            if (narea == NAREA)
                return;
            narea++;
        }
        strcpy(area[i].id, id);
        area[i].l = g;
        area[i].r = (rect){a, b, c, e};
        area[i].style = f;
    } else if (sscanf(l, "noarea %d", &a) == 1) {
        pressed = -1;
        for (int i = 0; i < narea;)
            if (area[i].l == a || a < 0)
                area[i] = area[--narea];
            else
                i++;
    } else if (sscanf(l, "prog %d %d %d %d %ld %ld %d", &a, &b, &c, &e, &p, &q, &f) == 7) {
        prog.x = a;
        prog.y = b;
        prog.w = c;
        prog.h = e;
        prog.pos = p;
        prog.dur = q;
        prog.play = f;
        prog.at = now_ms();
        prog.on = q > 0;
        inval(prog_rect());
    } else if (sscanf(l, "mascot %d %d %d %d", &a, &b, &c, &e) == 4) {
        if (cl.mood >= 0)
            inval(mascot_rect());
        cl.mood = a > 7 ? 7 : a;
        cl.x = b;
        cl.y = c;
        cl.ms = e < 200 ? 200 : e;
        mascot_load(cl.mood);
        if (cl.mood >= 0)
            inval(mascot_rect());
    }
}

static uint8_t *in;
static size_t inn, incap;

static void feed(const uint8_t *p, size_t n)
{
    if (inn + n > incap) {
        incap = (inn + n) * 2 + 4096;
        in = realloc(in, incap);
        if (!in)
            exit(1);
    }
    memcpy(in + inn, p, n);
    inn += n;
    size_t o = 0;
    for (;;) {
        if (need) {
            if (inn - o < need)
                break;
            size_t k = need;
            need = 0;
            line(head, in + o, k);
            o += k;
            continue;
        }
        uint8_t *e = memchr(in + o, '\n', inn - o);
        if (!e)
            break;
        size_t k = (size_t)(e - (in + o));
        if (k >= sizeof head)
            k = sizeof head - 1;
        memcpy(head, in + o, k);
        head[k] = 0;
        o = (size_t)(e - in) + 1;
        char *t = strrchr(head, '#'); /* "...#1234": 1234 bytes follow */
        if (t) {
            long v = atol(t + 1);
            *t = 0;
            if (v < 1 || v > 8000000)
                continue;
            need = (size_t)v;
        } else
            line(head, NULL, 0);
    }
    memmove(in, in + o, inn - o);
    inn -= o;
    if (incap > 1000000 && inn < 1000) {
        incap = 65536;
        in = realloc(in, incap);
    }
}

static int tfd = -1, tmx, tmy, rx, ry, tdown, was;

static void touch_open(void)
{
    DIR *dir = opendir("/dev/input");
    struct dirent *de;
    if (!dir)
        return;
    while ((de = readdir(dir)) && tfd < 0) {
        if (strncmp(de->d_name, "event", 5))
            continue;
        char p[32];
        snprintf(p, sizeof p, "/dev/input/%.16s", de->d_name);
        int f = open(p, O_RDONLY | O_NONBLOCK | O_CLOEXEC);
        if (f < 0)
            continue;
        struct input_absinfo ax, ay;
        if (ioctl(f, EVIOCGABS(ABS_MT_POSITION_X), &ax) < 0 || ioctl(f, EVIOCGABS(ABS_MT_POSITION_Y), &ay) < 0 ||
            ax.maximum <= 0 || ay.maximum <= 0) {
            close(f);
            continue;
        }
        tfd = f;
        tmx = ax.maximum;
        tmy = ay.maximum;
    }
    closedir(dir);
}

static int find(int x, int y)
{
    int best = -1;
    for (int i = 0; i < narea; i++) {
        struct area *a = &area[i];
        int l = a->l;
        if (S[1].shown) {
            if (l < 100 || (l < 200 && l != 100 + S[1].cur)) {
                if (x >= S[1].r.x && x < S[1].r.x + S[1].r.w && y >= S[1].r.y && y < S[1].r.y + S[1].r.h)
                    continue;
                if (l >= 10)
                    continue;
            }
        } else if (l >= 100 || (l >= 10 && l != 10 + S[0].cur))
            continue;
        if (x >= a->r.x && x < a->r.x + a->r.w && y >= a->r.y && y < a->r.y + a->r.h &&
            (best < 0 || a->r.w * a->r.h < area[best].r.w * area[best].r.h))
            best = i;
    }
    return best;
}

static rect grow(rect r)
{
    return (rect){r.x - 4, r.y - 4, r.w + 8, r.h + 12};
}

static void touch(int d, int x, int y, uint32_t t)
{
    static int swallow;
    if (d && !was) {
        was = 1;
        px0 = lastx = x;
        py0 = y;
        lastt = t;
        moved = 0;
        held = 0;
        swiping = -1;
        if (off_btn) {
            swallow = 1;
            return;
        }
        if (!light_on) {
            swallow = 1;
            wake_until = t + 30000;
            light();
            say("wake\n");
            return;
        }
        if (!online) {
            swallow = 1;
            wake_until = t + 30000;
            return;
        }
        say("touch\n");
        int k = S[1].shown ? 1 : 0;
        rect r = S[k].r;
        if (x >= r.x && x < r.x + r.w && y >= r.y && y < r.y + r.h && S[k].n > 1) {
            swiping = k;
            S[k].anim = 0;
        }
        pressed = find(x, y);
        press_at = t;
        if (pressed >= 0) {
            inval(grow(area[pressed].r));
            say("dn %s\n", area[pressed].id);
        }
    } else if (d) {
        if (swallow)
            return;
        int dx = x - px0, dy = y - py0;
        if (!moved && (abs(dx) > 22 || abs(dy) > 34)) {
            moved = 1;
            if (pressed >= 0) {
                inval(grow(area[pressed].r));
                if (!held)
                    say("up %s\n", area[pressed].id);
            }
            if (swiping >= 0 && abs(dx) > abs(dy)) {
                S[swiping].drag = 1;
                px0 = x;
            } else
                swiping = -1;
        }
        if (swiping >= 0 && S[swiping].drag) {
            struct slider *s = &S[swiping];
            float o = x - px0;
            if ((o > 0 && s->cur == 0) || (o < 0 && s->cur == s->n - 1))
                o /= 3;
            if (t > lastt)
                s->v = s->v * .5f + .5f * (x - lastx) / (float)(t - lastt);
            if (o != s->off) {
                s->off = o;
                inval(s->r);
            }
        }
        lastx = x;
        lastt = t;
    } else if (was) {
        was = 0;
        if (swallow) {
            swallow = 0;
            return;
        }
        if (swiping >= 0 && S[swiping].drag) {
            struct slider *s = &S[swiping];
            int go = 0;
            if (t - lastt > 80)
                s->v = 0;
            if (s->off < -s->r.w / 3 || s->v < -.45f)
                go = 1;
            else if (s->off > s->r.w / 3 || s->v > .45f)
                go = -1;
            if (go && s->cur + go >= 0 && s->cur + go < s->n && (go > 0) == (s->off < 0)) {
                s->cur += go;
                s->off += go * s->r.w;
                say("page %c %d\n", swiping ? 'B' : 'A', s->cur);
            }
            s->drag = 0;
            s->anim = 1;
            inval(s->r);
        } else if (pressed >= 0 && !moved) {
            struct area *a = &area[pressed];
            int f = (px0 - a->r.x) * 1000 / a->r.w;
            inval(grow(a->r));
            say("up %s\n", a->id);
            if (!held)
                say("tap %s %d\n", a->id, f);
        }
        swiping = -1;
        pressed = -1;
    }
}

static void touch_read(void)
{
    struct input_event e;
    int any = 0;
    while (read(tfd, &e, sizeof e) == (ssize_t)sizeof e) {
        if (e.type == EV_ABS && e.code == ABS_MT_POSITION_X)
            rx = e.value;
        else if (e.type == EV_ABS && e.code == ABS_MT_POSITION_Y)
            ry = e.value;
        else if (e.type == EV_KEY && e.code == BTN_TOUCH)
            tdown = e.value != 0;
        else if (e.type == EV_SYN) {
            int y = (int)((long)rx * (H - 1) / tmx), x = (int)((long)ry * (W - 1) / tmy);
            touch(tdown, x < 0 ? 0 : x >= W ? W - 1 : x, y < 0 ? 0 : y >= H ? H - 1 : y, now_ms());
            any = 1;
        }
    }
    (void)any;
}

static int tick(void) /* returns ms until something moves */
{
    uint32_t t = now_ms();
    int wait = 500;
    static int lastmin = -1, lastfill = -1;
    struct tm m = local();
    if (m.tm_min != lastmin) {
        lastmin = m.tm_min;
        if (online)
            inval(CLK);
        else
            inval_all();
    }
    {
        struct timeval v;
        gettimeofday(&v, NULL);
        int k = 1000 - (int)(v.tv_usec / 1000);
        if (k < wait)
            wait = k;
    }
    if (btn)
        button();
    if (online && t - last_rx > 9000 && !snapshot) {
        if (cfd >= 0) {
            close(cfd);
            cfd = -1;
        }
        set_online(0);
    }
    weather_tick(!online && light_on);
    if (conf_changed && (!online || t - conf_at > 20000))
        conf_save();
    if (!online) {
        light();
        return wait;
    }
    if (!light_on)
        return wait;
    if (prog.on && prog.dur > 0) {
        int f = (int)((long long)prog_pos() * prog.w / prog.dur);
        if (f != lastfill) {
            lastfill = f;
            inval(prog_rect());
        }
        if (prog.play && wait > 250)
            wait = 250;
    }
    if (cl.mood >= 0 && cl.f[0]) {
        int per = cl.ms / 16, f = (int)((t - cl.t0) / per % 16);
        if (f != cl.frame) {
            cl.frame = f;
            inval(mascot_rect());
        }
        int k = per - (int)((t - cl.t0) % per);
        if (k < wait)
            wait = k;
    }
    for (int i = 0; i < 2; i++)
        if (S[i].anim) {
            static uint32_t la;
            float dt = la && t - la < 100 ? (t - la) : 16;
            la = t;
            float k = 1;
            for (float q = dt; q > 0; q -= 4)
                k *= .945f;
            S[i].off *= k;
            if (S[i].off < 1 && S[i].off > -1) {
                S[i].off = 0;
                S[i].anim = 0;
                la = 0;
            }
            inval(S[i].r);
            wait = 8;
        }
    if (pressed >= 0 && !moved && !held) {
        int k = 500 - (int)(t - press_at);
        if (k <= 0) {
            held = 1;
            say("hold %s\n", area[pressed].id);
        } else if (k < wait)
            wait = k;
    }
    return wait < 1 ? 1 : wait;
}

static int all(int fd, const char *p, ssize_t n)
{
    while (n > 0) {
        ssize_t k = write(fd, p, (size_t)n);
        if (k < 0) {
            if (errno == EINTR)
                continue;
            return -1;
        }
        p += k;
        n -= k;
    }
    return 0;
}

static int link_mode(void)
{
    struct sockaddr_un a = {.sun_family = AF_UNIX};
    strcpy(a.sun_path, SOCK);
    int s = socket(AF_UNIX, SOCK_STREAM, 0);
    if (s < 0 || connect(s, (struct sockaddr *)&a, sizeof a) < 0) {
        fprintf(stderr, "panel is not running\n");
        return 3;
    }
    static char b[32768];
    struct pollfd p[2] = {{0, POLLIN, 0}, {s, POLLIN, 0}};
    for (;;) {
        if (poll(p, 2, -1) < 0) {
            if (errno == EINTR)
                continue;
            return 1;
        }
        for (int i = 0; i < 2; i++)
            if (p[i].revents) {
                ssize_t n = read(p[i].fd, b, sizeof b);
                if (n <= 0 || all(i ? 1 : s, b, n))
                    return 0;
            }
    }
}

static void hello(void)
{
    say("hello %d\n", VERSION);
    for (int i = 0; i < nslot; i++)
        say("sum %s %u\n", slot[i].id, slot[i].sum);
    for (int i = 0; i < S[0].n; i++)
        if (S[0].q[i] && S[0].sum[i])
            say("sum page%d %u\n", i, S[0].sum[i]);
    say("have\n");
}

static int snap(const char *f)
{
    FILE *o = fopen(f, "wb");
    if (!o)
        return 1;
    fprintf(o, "P6\n%d %d\n255\n", W, H);
    for (int i = 0; i < W * H; i++) {
        uint8_t c[3] = {(uint8_t)(buf[i] >> 16), (uint8_t)(buf[i] >> 8), (uint8_t)buf[i]};
        fwrite(c, 1, 3, o);
    }
    return fclose(o);
}

/* Swipe without a finger, to measure how smooth it is: prints the time per frame. */
static void bench(void)
{
    uint32_t t0 = now_ms();
    int n = 60;
    for (int i = 0; i < n; i++) {
        S[0].off = -i * 8;
        inval(S[0].r);
        render();
    }
    uint32_t t1 = now_ms();
    S[0].off = 0;
    for (int i = 0; i < n; i++) {
        inval((rect){24, 440, 1280, 136});
        render();
    }
    uint32_t t2 = now_ms();
    for (int i = 0; i < 10; i++) {
        inval_all();
        render();
    }
    uint32_t t3 = now_ms();
    fprintf(stderr, "bench: swipe %.1f ms, strip %.1f ms, whole %.1f ms\n", (t1 - t0) / (double)n,
            (t2 - t1) / (double)n, (t3 - t2) / 10.0);
    inval_all();
}

int main(int c, char **v)
{
    const char *snapf = NULL, *script = NULL;
    int bm = 0;
    for (int i = 1; i < c; i++) {
        if (!strcmp(v[i], "--link"))
            return link_mode();
        if (!strcmp(v[i], "--version")) {
            printf("%d\n", VERSION);
            return 0;
        }
        if (!strcmp(v[i], "--bench"))
            bm = 1;
        if (!strcmp(v[i], "--snapshot") && i + 1 < c) {
            snapf = v[++i];
            if (i + 1 < c && v[i + 1][0] != '-')
                script = v[++i];
        }
    }
    {
        FILE *f = fopen("/proc/self/oom_score_adj", "w");
        if (f) {
            fputs("-500", f);
            fclose(f);
        }
    }
    signal(SIGPIPE, SIG_IGN);
    buf = malloc(sizeof(px) * W * H);
    if (!buf)
        return 1;
    if (snapf) {
        snapshot = 1;
        static uint8_t b[65536];
        size_t n;
        FILE *f = script ? fopen(script, "rb") : NULL;
        while (f && (n = fread(b, 1, sizeof b, f)) > 0)
            feed(b, n);
        if (getenv("WX")) {
            weather_read(getenv("WX"));
        }
        inval_all();
        render();
        if (outn)
            fwrite(out, 1, outn, stdout);
        return snap(snapf);
    }
    fbfd = open("/dev/fb0", O_RDWR | O_CLOEXEC);
    struct fb_var_screeninfo vi;
    struct fb_fix_screeninfo fi;
    if (fbfd < 0 || ioctl(fbfd, FBIOGET_VSCREENINFO, &vi) || ioctl(fbfd, FBIOGET_FSCREENINFO, &fi) || vi.xres != H ||
        vi.yres != W) {
        fprintf(stderr, "unexpected framebuffer\n");
        return 1;
    }
    if (vi.bits_per_pixel != 16) {
        vi.bits_per_pixel = 16;
        vi.yres_virtual = 2 * W;
        ioctl(fbfd, FBIOPUT_VSCREENINFO, &vi);
    }
    vi.xoffset = vi.yoffset = 0;
    ioctl(fbfd, FBIOPAN_DISPLAY, &vi);
    fb = mmap(NULL, fi.smem_len, PROT_READ | PROT_WRITE, MAP_SHARED, fbfd, 0);
    if (fb == MAP_FAILED) {
        perror("fb");
        return 1;
    }
    memset(fb, 0, fi.smem_len);
    fb16 = (size_t)W * H * 4 > fi.smem_len || true_colour(1);
    fb_stride = H;
    fprintf(stderr, "colour: %s\n", fb16 ? "16 bits, dithered" : "24 bits");
    signal(SIGUSR1, btn_sig);
    {
        FILE *f = fopen(PIDF, "w");
        if (f) {
            fprintf(f, "%d\n", (int)getpid());
            fclose(f);
        }
    }
    signal(SIGTERM, bye_sig);
    signal(SIGINT, bye_sig);
    if (bm) {
        online = 1;
        S[0].n = 2;
        for (int i = 0; i < 2; i++) {
            S[0].w[i] = 514;
            S[0].h[i] = 414;
            S[0].p[i] = calloc(514 * 414, 4);
        }
        bench();
        true_colour(0);
        return 0;
    }
    touch_open();
    {
        time_t t = time(NULL);
        struct tm m;
        localtime_r(&t, &m);
        tzmin = m.tm_gmtoff / 60;
    }
    unlink(SOCK);
    int ls = socket(AF_UNIX, SOCK_STREAM | SOCK_CLOEXEC, 0);
    struct sockaddr_un sa = {.sun_family = AF_UNIX};
    strcpy(sa.sun_path, SOCK);
    umask(077);
    if (ls < 0 || bind(ls, (struct sockaddr *)&sa, sizeof sa) || listen(ls, 2)) {
        perror(SOCK);
        return 1;
    }
    {
        FILE *f = fopen(CONF, "r");
        char q[160];
        while (f && fgets(q, sizeof q, f)) {
            q[strcspn(q, "\r\n")] = 0;
            if (*q)
                line(q, NULL, 0);
        }
        if (f)
            fclose(f);
        conf_changed = 0;
    }
    inval_all();
    light();
    static uint8_t b[65536];
    int touch_retry = 0;
    for (;;) {
        if (quit) {
            true_colour(0);
            return 0;
        }
        int w = tick();
        render();
        if (outn && cfd >= 0) {
            ssize_t k = write(cfd, out, outn);
            if (k > 0) {
                memmove(out, out + k, outn - (size_t)k);
                outn -= (size_t)k;
            } else if (k < 0 && errno != EAGAIN) {
                close(cfd);
                cfd = -1;
            }
        }
        if (cfd < 0) {
            outn = 0;
            if (online)
                set_online(0);
        }
        if (tfd < 0 && ++touch_retry % 8 == 0)
            touch_open();
        struct pollfd p[3] = {{ls, POLLIN, 0}, {tfd, POLLIN, 0}, {cfd, POLLIN, 0}};
        if (poll(p, 3, w) <= 0)
            continue;
        if (p[1].revents)
            touch_read();
        if (p[0].revents) {
            int n = accept4(ls, NULL, NULL, SOCK_NONBLOCK | SOCK_CLOEXEC);
            if (n >= 0) {
                if (cfd >= 0)
                    close(cfd);
                cfd = n;
                inn = 0;
                need = 0;
                outn = 0;
                last_rx = now_ms();
                hello();
                p[2].revents = 0;
            }
        }
        if (p[2].revents && cfd >= 0) {
            ssize_t n;
            int k = 0;
            while (k++ < 8 && (n = read(cfd, b, sizeof b)) > 0)
                feed(b, (size_t)n);
            if (k <= 8 && (n == 0 || (n < 0 && errno != EAGAIN))) {
                close(cfd);
                cfd = -1;
            }
        }
    }
}
