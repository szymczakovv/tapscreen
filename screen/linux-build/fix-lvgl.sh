#!/bin/bash
# LVGL 9.2 tiny_ttf: the GPOS lookup list offset is relative to the GPOS table, but info->gpos was dropped when
# stb_truetype was converted to offsets, so kerning reads random memory (crash with Inter). Idempotent.
#   fix-lvgl.sh <lvgl dir>
F=$1/src/libs/tiny_ttf/stb_truetype_htcw.h
sed -i 's/^\( *\)lookupList = lookupListOffset;/\1lookupList = info->gpos + lookupListOffset;/' "$F"
[ "$(grep -c 'lookupList = info->gpos + lookupListOffset;' "$F")" = 2 ] || { echo "fix-lvgl: unexpected source" >&2; exit 1; }
