#!/bin/bash
# Builds the SSH server for the screen. Downloads the source once into downloads/dropbear.
set -euo pipefail; export MSYS_NO_PATHCONV=1; cd "$(dirname "$0")/.."; W="$(pwd -W)"
F=dropbear-2026.95.tar.bz2; mkdir -p downloads/dropbear
[ -f downloads/dropbear/$F ] || curl -fsSL -o downloads/dropbear/$F https://matt.ucc.asn.au/dropbear/releases/$F
echo "931b8ed5e8f5493951af656bf0e52164e7cc49a073f8942fabb580472680ad36  downloads/dropbear/$F" | sha256sum -c --quiet
docker run --rm --user root --network none -v tina-home:/home/build:ro -v "$W/downloads/dropbear:/d:ro" -v "$W/ssh-build:/o" tina-build bash -c '
set -e; cd /tmp; tar xjf /d/dropbear-2026.95.tar.bz2; cd dropbear-2026.95; cp /o/localoptions.h .
T=/home/build/hz/prebuilt/gcc/linux-x86/riscv/toolchain-thead-glibc/riscv64-glibc-gcc-thead_20200702/bin/riscv64-unknown-linux-gnu
export CC=$T-gcc AR=$T-ar RANLIB=$T-ranlib STRIP=$T-strip; $CC --version | head -1
./configure --host=riscv64-unknown-linux-gnu --disable-zlib --disable-pam --disable-lastlog --disable-utmp --disable-utmpx --disable-wtmp --disable-wtmpx --enable-bundled-libtom --disable-harden CFLAGS="'"${OPT:--O0}"' -fstack-protector-strong -D_FORTIFY_SOURCE=0" > /tmp/c.log 2>&1 || { tail -20 /tmp/c.log; exit 1; }
make -j6 PROGRAMS="dropbear dropbearkey" > /tmp/m.log 2>&1 || { grep -i error /tmp/m.log | head; exit 1; }
$STRIP dropbear dropbearkey; cp dropbear dropbearkey /o/; ls -la /o'
