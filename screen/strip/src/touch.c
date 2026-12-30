/* Touch input for the rotated panel. LVGL 9.2's own evdev driver scales to the *rotated* resolution and then
 * lets the core rotate again, which puts points off screen at 90/270 degrees. Here the point is scaled to the
 * panel's native (portrait) resolution, so the core's rotation gives the right place. */
#include "touch.h"
#include <string.h>
#ifdef __linux__
#include <dirent.h>
#include <fcntl.h>
#include <linux/input.h>
#include <stdio.h>
#include <sys/ioctl.h>
#include <unistd.h>
#endif

static touch_info_t T;
const touch_info_t *touch_info(void) { return &T; }

#ifndef __linux__
int touch_init(void) { return -1; }
#else
static int fd = -1;

static int scale(int v, int max, int res)
{
    int p = max > 0 ? (int)((long)v * (res - 1) / max) : v;
    return p < 0 ? 0 : p >= res ? res - 1 : p;
}

static void read_cb(lv_indev_t *indev, lv_indev_data_t *data)
{
    struct input_event e;
    while (read(fd, &e, sizeof e) == (ssize_t)sizeof e) {
        if (e.type == EV_ABS && e.code == ABS_MT_POSITION_X) T.raw_x = e.value;
        else if (e.type == EV_ABS && e.code == ABS_MT_POSITION_Y) T.raw_y = e.value;
        else if (e.type == EV_KEY && e.code == BTN_TOUCH) T.pressed = e.value != 0;
    }
    lv_display_t *d = lv_indev_get_display(indev);
    int w = lv_display_get_horizontal_resolution(d), h = lv_display_get_vertical_resolution(d);
    lv_display_rotation_t r = lv_display_get_rotation(d);
    if (r == LV_DISPLAY_ROTATION_90 || r == LV_DISPLAY_ROTATION_270) { int t = w; w = h; h = t; }
    data->point.x = w - 1 - scale(T.raw_x, T.max_x, w);   /* the sensor's X runs opposite to the panel's (seen on the B5303) */
    data->point.y = scale(T.raw_y, T.max_y, h);
    data->state = T.pressed ? LV_INDEV_STATE_PRESSED : LV_INDEV_STATE_RELEASED;
}

int touch_init(void)
{
    if (T.found) return 0;
    DIR *dir = opendir("/dev/input");
    if (!dir) return -1;
    struct dirent *de;
    while ((de = readdir(dir)) && !T.found) {
        if (strncmp(de->d_name, "event", 5)) continue;
        char path[32];
        snprintf(path, sizeof path, "/dev/input/%.16s", de->d_name);
        int f = open(path, O_RDONLY | O_NONBLOCK | O_CLOEXEC);
        if (f < 0) continue;
        struct input_absinfo ax, ay;
        if (ioctl(f, EVIOCGABS(ABS_MT_POSITION_X), &ax) < 0 || ioctl(f, EVIOCGABS(ABS_MT_POSITION_Y), &ay) < 0 ||
            ax.maximum <= 0 || ay.maximum <= 0) { close(f); continue; }
        fd = f;
        T.max_x = ax.maximum; T.max_y = ay.maximum;
        snprintf(T.path, sizeof T.path, "%s", path);
        if (ioctl(f, EVIOCGNAME(sizeof T.name), T.name) < 0) snprintf(T.name, sizeof T.name, "?");
        T.found = 1;
    }
    closedir(dir);
    if (!T.found) return -1;
    lv_indev_t *in = lv_indev_create();
    lv_indev_set_type(in, LV_INDEV_TYPE_POINTER);
    lv_indev_set_read_cb(in, read_cb);
    return 0;
}
#endif
