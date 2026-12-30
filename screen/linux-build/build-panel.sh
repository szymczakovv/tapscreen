#!/bin/bash
# Compiles the screen program.
#   ./build-panel.sh screen   -> panel/build/ekran.tgz, the update package (program + start script + installer)
#   ./build-panel.sh pc       -> panel/build/panel-pc for snapshot tests
set -euo pipefail; export MSYS_NO_PATHCONV=1
cd "$(dirname "$0")/.."; W="$(pwd -W)"; mkdir -p panel/build
docker run --rm --user root -v tina-home:/home/build:ro -v "$W/panel:/p" -v "$W/linux-build/overlay:/ov:ro" tina-build bash -c '
set -e; cd /p; F="-O2 -std=gnu11 -Wall -Wextra -Wno-sign-compare -Wno-format-truncation -Wno-missing-field-initializers -Iassets/gen src/panel.c -Wa,-Iassets/gen src/assets.S -lm"
if [ '"$1"' = pc ]; then gcc $F -g -fsanitize=address,undefined -o build/panel-pc
else mkdir -p /tmp/i; cp /home/build/hz/lichee/linux-5.4/include/video/sunxi_display2.h /tmp/i/; /home/build/hz/prebuilt/gcc/linux-x86/riscv/toolchain-thead-glibc/riscv64-glibc-gcc-thead_20200702/bin/riscv64-unknown-linux-gnu-gcc $F -I/tmp/i -s -o build/deskstrip
  rm -rf /tmp/k; mkdir /tmp/k; cd /tmp/k; cp /p/build/deskstrip /ov/strip.init /ov/bqcc-button /ov/install.sh .; chmod 755 *; md5sum deskstrip strip.init bqcc-button > sums; tar czf /p/build/ekran.tgz --owner=0 --group=0 *; fi'
