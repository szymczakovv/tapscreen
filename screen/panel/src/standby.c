/* Standby view, shown while no PC is connected: clock and weather on the left, this month on the right, on
 * plain black. At night (22-7, if dimming at night is on) everything is a dim red. Included by panel.c.
 * The weather comes straight from Open-Meteo over the screen's own Wi-Fi, once every 20 minutes and only while this view is
 * on. Only the coordinates of the town chosen in the PC program are sent. */
#include "standby.h"
#include <spawn.h>
#include <math.h>
#include <sys/wait.h>
extern const uint8_t standby_bin[];
extern char **environ;
#define CONF "/etc/panel.conf"
#define WFILE "/tmp/pogoda.json"

static int night_on = 1, base = 160;
static double lat = 52.23, lon = 21.01;
static char town[48] = "Warszawa";
static int conf_changed;
static uint32_t conf_at;

static struct {
    time_t got;
    int temp, code, day, lo, hi, n;

    struct {
        time_t t;
        int temp, code, day;
    } h[16];
} wx;

static time_t fake_now; /* snapshot tests */

static time_t wall(void)
{
    return fake_now ? fake_now : time(NULL);
}

static int is_night(void)
{
    struct tm t = local();
    return night_on && (t.tm_hour >= 22 || t.tm_hour < 7);
}

static int time_known(void)
{
    return wall() > 1767225600;
} /* 2026; there is no clock chip, it is 1970 until the network answers */

static int standby_level(void)
{
    int v = is_night() ? base * 14 / 100 : base * 65 / 100;
    return v < 24 ? 24 : v;
}

static const char *utf(const char *s, unsigned *c)
{
    const uint8_t *p = (const uint8_t *)s;
    int n = *p < 0x80 ? 0 : *p < 0xE0 ? 1 : *p < 0xF0 ? 2 : 3;
    *c = n == 0 ? *p : n == 1 ? *p & 31 : n == 2 ? *p & 15 : *p & 7;
    for (p++; n-- && (*p & 0xC0) == 0x80; p++)
        *c = *c << 6 | (*p & 63);
    return (const char *)p;
}

static const glyph_t *glyph(const font_t *f, unsigned c)
{
    for (int i = 0; i < f->n; i++)
        if (f->g[i].c == c)
            return &f->g[i];
    return NULL;
}

static int text_w(const font_t *f, const char *s)
{
    int w = 0;
    unsigned c;
    while (*s) {
        s = utf(s, &c);
        const glyph_t *g = glyph(f, c);
        if (g)
            w += g->adv;
    }
    return (w + 4) / 8;
}

static void text(const font_t *f, const char *s, int x, int y, px col) /* y: base line */
{
    int x8 = x * 8;
    unsigned c;
    while (*s) {
        s = utf(s, &c);
        const glyph_t *g = glyph(f, c);
        if (!g)
            continue;
        if (g->w) {
            int gx = (x8 + 4) / 8 + g->x, gy = y + g->y;
            const uint8_t *m = standby_bin + g->off;
            rect r = isect(clip, (rect){gx, gy, g->w, g->h});
            for (int j = r.y; j < r.y + r.h; j++) {
                const uint8_t *a = m + (size_t)(j - gy) * g->w + (r.x - gx);
                px *d = buf + (size_t)j * W + r.x;
                for (int i = 0; i < r.w; i++)
                    if (a[i])
                        d[i] = mix(d[i], col, a[i]);
            }
        }
        x8 += g->adv;
    }
}

static void text_c(const font_t *f, const char *s, int cx, int y, px col)
{
    text(f, s, cx - text_w(f, s) / 2, y, col);
}

static void icon(const uint32_t *set, int size, int k, int x, int y, int red)
{
    const px *s = (const px *)(standby_bin + set[k]);
    rect r = isect(clip, (rect){x, y, size, size});
    for (int j = r.y; j < r.y + r.h; j++) {
        const px *a = s + (size_t)(j - y) * size + (r.x - x);
        px *d = buf + (size_t)j * W + r.x;
        for (int i = 0; i < r.w; i++)
            if (a[i] >> 24) {
                px c = a[i];
                if (red) {
                    unsigned l = ((c >> 16 & 255) * 3 + (c >> 8 & 255) * 5 + (c & 255) * 2) / 10;
                    c = l * 225 / 255 << 16 | l * 52 / 255 << 8 | l * 40 / 255;
                }
                d[i] = mix(d[i], c, a[i] >> 24);
            }
    }
}

static void disc(int cx, int cy, int r, px c)
{
    rect q = isect(clip, (rect){cx - r - 1, cy - r - 1, 2 * r + 2, 2 * r + 2});
    for (int y = q.y; y < q.y + q.h; y++)
        for (int x = q.x; x < q.x + q.w; x++) {
            float a = r + .5f - sqrtf((float)((x - cx) * (x - cx) + (y - cy) * (y - cy)));
            if (a > 0)
                buf[(size_t)y * W + x] = mix(buf[(size_t)y * W + x], c, a >= 1 ? 255 : (unsigned)(a * 255));
        }
}

static const struct {
    uint8_t code, day, night;
    const char *t;
} WMO[] = {{0, I_SUN, I_MOON, "Bezchmurnie"},
           {1, I_SUN, I_MOON, "Prawie bezchmurnie"},
           {2, I_PDAY, I_PNIGHT, "Częściowe zachmurzenie"},
           {3, I_CLOUD, I_CLOUD, "Pochmurno"},
           {45, I_FOG, I_FOG, "Mgła"},
           {48, I_FOG, I_FOG, "Mgła i szron"},
           {51, I_DRIZZLE, I_DRIZZLE, "Lekka mżawka"},
           {53, I_DRIZZLE, I_DRIZZLE, "Mżawka"},
           {55, I_DRIZZLE, I_DRIZZLE, "Gęsta mżawka"},
           {56, I_SLEET, I_SLEET, "Marznąca mżawka"},
           {57, I_SLEET, I_SLEET, "Marznąca mżawka"},
           {61, I_DRIZZLE, I_DRIZZLE, "Lekki deszcz"},
           {63, I_RAIN, I_RAIN, "Deszcz"},
           {65, I_RAIN, I_RAIN, "Ulewa"},
           {66, I_SLEET, I_SLEET, "Marznący deszcz"},
           {67, I_SLEET, I_SLEET, "Marznący deszcz"},
           {71, I_SNOW, I_SNOW, "Lekki śnieg"},
           {73, I_SNOW, I_SNOW, "Śnieg"},
           {75, I_SNOW, I_SNOW, "Śnieżyca"},
           {77, I_SNOW, I_SNOW, "Krupa śnieżna"},
           {80, I_RAIN, I_RAIN, "Przelotny deszcz"},
           {81, I_RAIN, I_RAIN, "Przelotny deszcz"},
           {82, I_RAIN, I_RAIN, "Ulewa"},
           {85, I_SNOW, I_SNOW, "Przelotny śnieg"},
           {86, I_SNOW, I_SNOW, "Przelotny śnieg"},
           {95, I_STORM, I_STORM, "Burza"},
           {96, I_STORM, I_STORM, "Burza z gradem"},
           {99, I_STORM, I_STORM, "Burza z gradem"}};

static int wmo(int code)
{
    for (size_t i = 0; i < sizeof WMO / sizeof *WMO; i++)
        if (WMO[i].code == code)
            return (int)i;
    return 3;
}

static int numbers(const char *obj, const char *key, double *o, int max) /* "key":[1,2] or "key":1 */
{
    char k[40];
    snprintf(k, sizeof k, "\"%s\":", key);
    const char *p = obj ? strstr(obj, k) : NULL;
    if (!p)
        return 0;
    p += strlen(k);
    int n = 0;
    if (*p == '[')
        p++;
    else
        max = 1;
    while (n < max) {
        char *e;
        o[n] = strtod(p, &e);
        if (e == p || !isfinite(o[n]))
            break;
        n++;
        p = e;
        if (*p != ',')
            break;
        p++;
    }
    return n;
}

static int deg(double v)
{
    return (int)lround(v);
}

static int weather_read(const char *file)
{
    static char b[8192];
    FILE *f = fopen(file, "rb");
    if (!f)
        return 0;
    size_t n = fread(b, 1, sizeof b - 1, f);
    fclose(f);
    b[n] = 0;
    const char *c = strstr(b, "\"current\":{"), *h = strstr(b, "\"hourly\":{"), *d = strstr(b, "\"daily\":{");
    double t, k, y, a[16], q[16], z[16], w[16], lo, hi;
    if (!numbers(c, "temperature_2m", &t, 1) || !numbers(c, "weather_code", &k, 1) || !numbers(c, "is_day", &y, 1) ||
        !numbers(d, "temperature_2m_max", &hi, 1) || !numbers(d, "temperature_2m_min", &lo, 1))
        return 0;
    int m = numbers(h, "time", a, 16), i = numbers(h, "temperature_2m", q, 16);
    if (i < m)
        m = i;
    if ((i = numbers(h, "weather_code", z, 16)) < m)
        m = i;
    if ((i = numbers(h, "is_day", w, 16)) < m)
        m = i;
    wx.temp = deg(t);
    wx.code = (int)k;
    wx.day = y > 0;
    wx.lo = deg(lo);
    wx.hi = deg(hi);
    wx.n = m;
    wx.got = wall();
    for (i = 0; i < m; i++) {
        wx.h[i].t = (time_t)a[i];
        wx.h[i].temp = deg(q[i]);
        wx.h[i].code = (int)z[i];
        wx.h[i].day = w[i] > 0;
    }
    return 1;
}

static void weather_tick(int want)
{
    static pid_t pid;
    static uint32_t since, next;
    uint32_t t = now_ms();
    int st;
    if (pid > 0) {
        pid_t r = waitpid(pid, &st, WNOHANG);
        if (r == 0) {
            if (t - since > 25000)
                kill(pid, SIGKILL);
            return;
        }
        pid = 0;
        int ok = r > 0 && WIFEXITED(st) && !WEXITSTATUS(st) && weather_read(WFILE);
        unlink(WFILE);
        next = t + (ok ? 20 * 60000 : 60000);
        static int was_ok = -1;
        if (ok != was_ok) {
            was_ok = ok;
            fprintf(stderr, "weather: %s\n", ok ? "ok" : "no answer");
        }
        if (!online)
            inval_all();
        return;
    }
    static double la = -999, lo;
    if (la != lat || lo != lon) {
        la = lat;
        lo = lon;
        wx.got = 0;
        next = t;
    }
    if (!want || (int32_t)(t - next) < 0 || !time_known())
        return;
    char u[420];
    snprintf(
        u, sizeof u,
        "http://api.open-meteo.com/v1/forecast?latitude=%.2f&longitude=%.2f&current=temperature_2m,weather_code,is_day&hourly=temperature_2m,weather_code,is_day&forecast_hours=12&daily=temperature_2m_max,temperature_2m_min&forecast_days=1&timezone=auto&timeformat=unixtime",
        lat, lon);
    char *a[] = {"wget", "-q", "-O", WFILE, u, NULL};
    since = t;
    if (posix_spawn(&pid, "/usr/bin/wget", NULL, NULL, a, environ)) {
        pid = 0;
        next = t + 60000;
    }
}

static void standby(void)
{
    static const char *MONTH[] = {"STYCZEŃ", "LUTY",     "MARZEC",   "KWIECIEŃ",    "MAJ",      "CZERWIEC",
                                  "LIPIEC",  "SIERPIEŃ", "WRZESIEŃ", "PAŹDZIERNIK", "LISTOPAD", "GRUDZIEŃ"};
    static const char *DAY[] = {"niedziela", "poniedziałek", "wtorek", "środa", "czwartek", "piątek", "sobota"},
                      *D1[] = {"P", "W", "Ś", "C", "P", "S", "N"};
    fill(clip, 0, 255);
    if (!time_known()) {
        strip(&MSG[1], (W / 2) * 8 - MSG[1].adv / 2, 282, 0x8A8D94, 1);
        return;
    }
    int red = is_night();
    px c1 = red ? 0xE0382C : 0xF4F5F7, c2 = red ? 0x8E241C : 0x8E9199, cr = red ? 0xC42E24 : 0xFF453A,
       ct = red ? 0x140202 : 0xFFFFFF;
    char s[64];
    struct tm t = local();
    int hh = h24 ? t.tm_hour : t.tm_hour % 12 ? t.tm_hour % 12 : 12;
    snprintf(s, sizeof s, "%d:%02d", hh, t.tm_min);
    const int L = 60, R = 1540, CW = 54, CX = R - 7 * CW, TOP = 64, BOT = 536;
    int have = wx.got && wall() - wx.got < 3 * 3600;
    text(&F_TIME, s, L - 12, TOP + F_TIME.cap, c1);
    if (have) {
        int k = wmo(wx.code), y = BOT - ICON_BIG_PX + 4;
        icon(ICON_BIG, ICON_BIG_PX, wx.day ? WMO[k].day : WMO[k].night, L - 4, y, red);
        snprintf(s, sizeof s, "%s%d°", wx.temp < 0 ? "−" : "", abs(wx.temp));
        int x = L + ICON_BIG_PX + 20;
        text(&F_TEMP, s, x, y + 58 + F_TEMP.cap / 2, c1);
        x += text_w(&F_TEMP, s) + 30;
        text(&F_28, WMO[k].t, x, y + 32, c1);
        text(&F_24, town, x, y + 68, c2);
        snprintf(s, sizeof s, "od %s%d° do %s%d°", wx.lo < 0 ? "−" : "", abs(wx.lo), wx.hi < 0 ? "−" : "", abs(wx.hi));
        text(&F_24, s, x, y + 102, c2);
        int tw = text_w(&F_28, WMO[k].t), t2 = text_w(&F_24, town);
        if (t2 > tw)
            tw = t2;
        int room = (1040 - (x + tw + 40)) / 82, n = room > 4 ? 4 : room, q = 0;
        /* every second hour from now */
        for (int i = 0; i < wx.n && q < n; i++) {
            if (wx.h[i].t < wall() + 1800 + q * 7200)
                continue;
            time_t v = wx.h[i].t + (snapshot ? tzmin * 60 : 0);
            struct tm m;
            if (snapshot)
                gmtime_r(&v, &m);
            else
                localtime_r(&v, &m);
            int cx = 1040 - 41 - (n - 1 - q) * 82, o = wmo(wx.h[i].code);
            snprintf(s, sizeof s, "%d", m.tm_hour);
            text_c(&F_24, s, cx, y + 18, c2);
            icon(ICON_SMALL, ICON_SMALL_PX, wx.h[i].day ? WMO[o].day : WMO[o].night, cx - ICON_SMALL_PX / 2, y + 28,
                 red);
            snprintf(s, sizeof s, "%s%d°", wx.h[i].temp < 0 ? "−" : "", abs(wx.h[i].temp));
            text_c(&F_24, s, cx + 3, y + 110, c1);
            q++;
        }
    } else
        date_text(W46, L, BOT - 58, 0, 12, c2);
    text(&F_28, MONTH[t.tm_mon], CX + 14, TOP + F_28.cap, cr);
    text(&F_24, DAY[t.tm_wday], R - 16 - text_w(&F_24, DAY[t.tm_wday]), TOP + F_28.cap, c2);
    static const int ML[] = {31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31};
    int yr = t.tm_year + 1900, dim = ML[t.tm_mon] + (t.tm_mon == 1 && ((yr % 4 == 0 && yr % 100) || yr % 400 == 0)),
        first = ((t.tm_wday + 6) % 7 - (t.tm_mday - 1) % 7 + 7) % 7, rows = (first + dim + 6) / 7;
    int y0 = TOP + F_28.cap + 58;
    for (int i = 0; i < 7; i++)
        text_c(&F_24, D1[i], CX + i * CW + CW / 2, y0, c2);
    int step = (BOT - 22 - (y0 + 46)) / (rows > 5 ? 5 : 4);
    for (int d = 1; d <= dim; d++) {
        int i = first + d - 1, cx = CX + i % 7 * CW + CW / 2, cy = y0 + 46 + i / 7 * step;
        snprintf(s, sizeof s, "%d", d);
        if (d == t.tm_mday)
            disc(cx, cy, 25, cr);
        text_c(&F_28, s, cx, cy + F_28.cap / 2, d == t.tm_mday ? ct : i % 7 > 4 ? c2 : c1);
    }
}

static void conf_save(void)
{
    conf_changed = 0;
    if (snapshot)
        return;
    FILE *f = fopen(CONF ".new", "w");
    if (!f)
        return;
    fprintf(f, "cfg h24 %d\ncfg offdark %d\ncfg night %d\ncfg base %d\nplace %.4f %.4f %s\n", h24, offdark, night_on,
            base, lat, lon, town);
    int bad = ferror(f);
    if (fclose(f) || bad)
        unlink(CONF ".new");
    else
        rename(CONF ".new", CONF);
}

static void conf_touch(void)
{
    if (!conf_changed) {
        conf_changed = 1;
        conf_at = now_ms();
    }
}
