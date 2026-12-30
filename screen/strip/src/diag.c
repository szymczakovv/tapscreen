/* Bring-up test screen: there is no serial console on this unit, so everything needed to tell what works
 * (Wi-Fi chip, address, touch controller, uptime past the MCU's 150 s cut-off) is shown on the panel. */
#include "diag.h"
#include "touch.h"
#include "ui.h"
#include <arpa/inet.h>
#include <dirent.h>
#include <ifaddrs.h>
#include <net/if.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static lv_font_t *f_big, *f_txt;
static lv_obj_t *l_wifi, *l_touch, *l_sys, *l_hint, *dot;
static int hits;

static int slurp(const char *path, char *out, size_t n)
{
    out[0] = 0;
    FILE *f = fopen(path, "r");
    if (!f) return -1;
    size_t r = fread(out, 1, n - 1, f);
    fclose(f);
    out[r] = 0;
    out[strcspn(out, "\r\n")] = 0;
    return 0;
}

/* "a, b, c" from a sysfs directory; with sdio set, each entry becomes vendor:device. */
static void list_dir(const char *path, int sdio, char *out, size_t n)
{
    size_t o = 0;
    out[0] = 0;
    DIR *d = opendir(path);
    struct dirent *e;
    while (d && (e = readdir(d)) && o + 1 < n) {
        if (e->d_name[0] == '.') continue;
        char item[64], p[160], v[16], m[16];
        snprintf(item, sizeof item, "%.60s", e->d_name);
        if (sdio) {
            snprintf(p, sizeof p, "%s/%.60s/vendor", path, e->d_name); slurp(p, v, sizeof v);
            snprintf(p, sizeof p, "%s/%.60s/device", path, e->d_name); slurp(p, m, sizeof m);
            snprintf(item, sizeof item, "%s:%s", v, m);
        }
        int w = snprintf(out + o, n - o, "%s%s", o ? ", " : "", item);
        if (w < 0) break;
        o += (size_t)w;
    }
    if (d) closedir(d);
    if (!out[0]) snprintf(out, n, "brak");
}

static void tick(lv_timer_t *t)
{
    (void)t;
    char a[256], b[256];

    char ip[INET_ADDRSTRLEN] = "", state[32];
    struct ifaddrs *ifs = NULL;
    if (!getifaddrs(&ifs))
        for (struct ifaddrs *i = ifs; i; i = i->ifa_next)
            if (i->ifa_addr && i->ifa_addr->sa_family == AF_INET && !strcmp(i->ifa_name, "wlan0"))
                inet_ntop(AF_INET, &((struct sockaddr_in *)i->ifa_addr)->sin_addr, ip, sizeof ip);
    if (ifs) freeifaddrs(ifs);
    if (ip[0]) lv_label_set_text_fmt(l_wifi, "Wi-Fi: OK   adres %s", ip);
    else if (!slurp("/sys/class/net/wlan0/operstate", state, sizeof state))
        lv_label_set_text_fmt(l_wifi, "Wi-Fi: modul dziala, brak polaczenia (%s)", state);
    else {
        list_dir("/sys/bus/sdio/devices", 1, a, sizeof a);
        lv_label_set_text_fmt(l_wifi, "Wi-Fi: brak wlan0   SDIO: %s", a);
    }

    touch_init();                                      /* retries until the driver shows up */
    const touch_info_t *ti = touch_info();
    if (ti->found) lv_label_set_text_fmt(l_touch, "Dotyk: %s %s   %d, %d / %d x %d   trafienia: %d", ti->name,
                                         ti->pressed ? "WCISNIETY" : "gotowy", ti->raw_x, ti->raw_y, ti->max_x, ti->max_y, hits);
    else {
        list_dir("/sys/bus/i2c/devices", 0, a, sizeof a);
        list_dir("/dev/input", 0, b, sizeof b);
        lv_label_set_text_fmt(l_touch, "Dotyk: NIE WYKRYTO   I2C: %s   wejscia: %s", a, b);
    }

    char up[64];
    long mem = 0;
    slurp("/proc/uptime", up, sizeof up);
    FILE *f = fopen("/proc/meminfo", "r");
    while (f && fgets(a, sizeof a, f)) if (sscanf(a, "MemAvailable: %ld", &mem) == 1) break;
    if (f) fclose(f);
    int s = atoi(up);
    lv_label_set_text_fmt(l_sys, "Czas pracy: %d:%02d %s   wolna pamiec: %ld MB", s / 60, s % 60,
                          s > 180 ? "(zasilanie OK)" : "(czekaj do 3:00)", mem / 1024);
}

static void on_btn(lv_event_t *e)
{
    lv_event_code_t c = lv_event_get_code(e);
    lv_obj_t *o = lv_event_get_target(e);
    if (c == LV_EVENT_CLICKED) {
        hits++;
        int on = !(intptr_t)lv_obj_get_user_data(o);
        lv_obj_set_user_data(o, (void *)(intptr_t)on);
        lv_obj_set_style_bg_color(o, lv_color_hex(on ? 0x1DB954 : 0x2C2C2E), 0);
    }
}

static void follow(lv_timer_t *t)
{
    (void)t;
    lv_indev_t *in = lv_indev_get_next(NULL);
    if (!in || lv_indev_get_state(in) != LV_INDEV_STATE_PRESSED) return;
    lv_point_t p;
    lv_indev_get_point(in, &p);
    lv_obj_set_pos(dot, p.x - 20, p.y - 20);
    lv_obj_remove_flag(dot, LV_OBJ_FLAG_HIDDEN);
}

static lv_obj_t *label(int y, const lv_font_t *f, uint32_t color)
{
    lv_obj_t *l = lv_label_create(lv_screen_active());
    lv_obj_set_style_text_font(l, f, 0);
    lv_obj_set_style_text_color(l, lv_color_hex(color), 0);
    lv_obj_set_width(l, 1140);
    lv_label_set_long_mode(l, LV_LABEL_LONG_WRAP);
    lv_obj_set_pos(l, 230, y);
    return l;
}

int diag_init(const char *assets)
{
    char p[512];
    snprintf(p, sizeof p, "%s/inter-600.ttf", assets);
    FILE *f = fopen(p, "rb");
    if (!f) { perror(p); return -1; }
    fseek(f, 0, SEEK_END);
    long n = ftell(f);
    rewind(f);
    void *ttf = n > 0 ? malloc((size_t)n) : NULL;       /* stays allocated: the fonts use it */
    int ok = ttf && fread(ttf, 1, (size_t)n, f) == (size_t)n;
    fclose(f);
    if (!ok) return -1;
    f_big = lv_tiny_ttf_create_data_ex(ttf, (size_t)n, 52, LV_FONT_KERNING_NORMAL, 128);
    f_txt = lv_tiny_ttf_create_data_ex(ttf, (size_t)n, 30, LV_FONT_KERNING_NORMAL, 128);
    if (!f_big || !f_txt) return -1;

    lv_obj_t *scr = lv_screen_active();
    lv_obj_remove_flag(scr, LV_OBJ_FLAG_SCROLLABLE);
    lv_obj_set_style_bg_opa(scr, LV_OPA_COVER, 0);
    lv_obj_set_style_bg_color(scr, lv_color_hex(0x000000), 0);

    /* 1 top left, 2 top right, 3 bottom left, 4 bottom right: shows rotation or mirroring at a glance. */
    for (int i = 0; i < 4; i++) {
        lv_obj_t *b = lv_obj_create(scr);
        lv_obj_remove_flag(b, LV_OBJ_FLAG_SCROLLABLE);
        lv_obj_set_size(b, 180, 180);
        lv_obj_set_pos(b, i % 2 ? SCREEN_W - 200 : 20, i / 2 ? SCREEN_H - 200 : 20);
        lv_obj_set_style_radius(b, 32, 0);
        lv_obj_set_style_bg_opa(b, LV_OPA_COVER, 0);
        lv_obj_set_style_bg_color(b, lv_color_hex(0x2C2C2E), 0);
        lv_obj_add_event_cb(b, on_btn, LV_EVENT_CLICKED, NULL);
        lv_obj_t *l = lv_label_create(b);
        lv_label_set_text_fmt(l, "%d", i + 1);
        lv_obj_set_style_text_font(l, f_big, 0);
        lv_obj_set_style_text_color(l, lv_color_hex(0xFFFFFF), 0);
        lv_obj_center(l);
    }
    lv_label_set_text(label(40, f_big, 0xFFFFFF), "Aktualizacja przez Wi-Fi dziala!");
    l_wifi  = label(140, f_txt, 0xFFFFFF);
    l_touch = label(230, f_txt, 0xFFFFFF);
    l_sys   = label(350, f_txt, 0xFFFFFF);
    l_hint  = label(470, f_txt, 0x98989D);
    lv_label_set_text(l_hint, "Dotknij rogow 1, 2, 3, 4. Powinny zmienic kolor na zielony.");

    dot = lv_obj_create(scr);
    lv_obj_set_size(dot, 40, 40);
    lv_obj_set_style_radius(dot, LV_RADIUS_CIRCLE, 0);
    lv_obj_set_style_bg_opa(dot, LV_OPA_70, 0);
    lv_obj_set_style_bg_color(dot, lv_color_hex(0xFF453A), 0);
    lv_obj_set_style_border_width(dot, 0, 0);
    lv_obj_remove_flag(dot, LV_OBJ_FLAG_CLICKABLE);
    lv_obj_add_flag(dot, LV_OBJ_FLAG_HIDDEN);

    tick(NULL);
    lv_timer_create(tick, 1000, NULL);
    lv_timer_create(follow, 30, NULL);
    return 0;
}
