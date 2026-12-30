#!/bin/bash
# Windows/Docker Desktop: fetch the sources and the toolchains and build the image in parallel,
# then start the first SDK build detached and wait for it. Safe to re-run.
set -uo pipefail
export MSYS_NO_PATHCONV=1
cd "$(dirname "$0")"; W=$(pwd -W); mkdir -p out
V="-v tina-home:/home/build"
docker build --platform linux/amd64 -t tina-base base > out/docker-base.log 2>&1 || { tail -20 out/docker-base.log; exit 1; }
docker volume create tina-home >/dev/null
docker run --rm --user build $V tina-base bash -c '
  set -e; [ -d ~/hz ] || git clone -q --depth 1 https://github.com/Gamadril/hz-b500-linux.git ~/hz
  [ -d ~/lvgl ] || git clone -q --depth 1 -b release/v9.2 https://github.com/lvgl/lvgl.git ~/lvgl' || exit 1
docker build --platform linux/amd64 -t tina-build . > out/docker-build.log 2>&1 & P1=$!
docker run --rm --user build $V tina-base bash -c '
  set -e; cd ~/hz; TC=prebuilt/gcc/linux-x86/riscv/toolchain-thead-glibc; mkdir -p $TC
  [ -x $TC/riscv64-glibc-gcc-thead_20200702/bin/riscv64-unknown-linux-gnu-gcc ] && { echo "thead: already there"; exit 0; }
  curl -fsSL --retry 3 -o /tmp/t.tar.xz https://gitlab.com/weidongshan/Toolchain/-/raw/master/riscv64-glibc-gcc-thead_20200702.tar.xz
  sha256sum /tmp/t.tar.xz; tar -xJf /tmp/t.tar.xz -C $TC; echo "thead: OK"' > out/thead.log 2>&1 & P2=$!
docker run --rm --user build $V tina-base bash -c '
  set -e; cd ~/hz; mkdir -p prebuilt/bootloader; N=riscv64-linux-x86_64-20200528
  [ -d prebuilt/bootloader/$N ] && { echo "boot0: already there"; exit 0; }
  rm -rf ~/myir; git clone -q --depth 1 --filter=blob:none --sparse --branch develop-yt113x-toolchain https://github.com/MYIR-ALLWINNER/toolchain.git ~/myir
  git -C ~/myir sparse-checkout set $N; git -C ~/myir log -1 --format="myir %h"; mv ~/myir/$N prebuilt/bootloader/; rm -rf ~/myir; echo "boot0: OK"' > out/boot0.log 2>&1 & P3=$!
rc=0; wait $P1 || { echo "docker build FAILED"; tail -20 out/docker-build.log; rc=1; }
wait $P2 || { echo "thead FAILED"; tail -5 out/thead.log; rc=1; }
wait $P3 || { echo "boot0 FAILED"; tail -5 out/boot0.log; rc=1; }
cat out/thead.log out/boot0.log
[ $rc = 0 ] || exit 1
if docker inspect -f '{{.State.Running}}' tina-build 2>/dev/null | grep -q true; then echo "tina-build already running"; else
  docker rm tina-build >/dev/null 2>&1
  docker run -d --name tina-build -e JOBS="${JOBS:-8}" -e SDK_ONLY=1 $V -v "$W/out:/out" -v "$W/overlay:/bqcc:ro" tina-build || exit 1
fi
echo "BUILD STARTED $(date +%T)"
R=$(docker wait tina-build); docker logs tina-build > out/sdk-build.log 2>&1
echo "exit $R"; tail -25 out/sdk-build.log; exit "$R"
