#ifndef STRIP_TOUCH_H
#define STRIP_TOUCH_H
#include "lvgl.h"

typedef struct {
    int  found, pressed, raw_x, raw_y, max_x, max_y;
    char name[64], path[32];
} touch_info_t;

/* Registers an LVGL pointer for the first multitouch input device. Safe to call repeatedly until it returns 0. */
int touch_init(void);
const touch_info_t *touch_info(void);
#endif
