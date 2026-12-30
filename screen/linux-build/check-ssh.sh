#!/bin/bash
# Boots the finished image's own userland in QEMU (T-Head C906) and logs in over SSH with the screen's key.
# Checks: key login, a command, a file transfer, and that a password login is not offered.
set -eu
export MSYS_NO_PATHCONV=1
cd "$(dirname "$0")/.."; W=$(pwd -W); N=bqcc-sshtest; PORT=2306
trap 'docker rm -f $N >/dev/null 2>&1; docker rmi $N >/dev/null 2>&1' EXIT
docker rm -f $N >/dev/null 2>&1 || true
docker run --rm --user root -v bqcc-out:/out:ro -v tina-home:/home/build:ro -v "$W/linux-build/test-tools:/t:ro" tina-build bash -c '
mkdir /m && debugfs -R "rdump / /m" /out/rootfs.img >/dev/null 2>&1; rm -f /m/etc/wpa_bqcc.conf
/home/build/hz/prebuilt/gcc/linux-x86/riscv/toolchain-thead-glibc/riscv64-glibc-gcc-thead_20200702/bin/riscv64-unknown-linux-gnu-gcc -O1 -march=rv64gc -nostdlib -static -o /m/bin/emush /t/emush.c
sed -i "s#^\(root:.*:\)/bin/ash#\1/bin/emush#" /m/etc/passwd; echo /bin/emush >> /m/etc/shells
chown -R root:root /m/etc/dropbear; chmod 700 /m/etc/dropbear; chmod 600 /m/etc/dropbear/authorized_keys; tar c -C /m .' | docker import --platform linux/riscv64 - $N >/dev/null
docker run -d --name $N --platform linux/riscv64 -e QEMU_CPU=thead-c906 -p 127.0.0.1:$PORT:22 $N /bin/sh -c \
  'dropbearkey -t rsa -s 2048 -f /tmp/hk >/dev/null; exec /usr/sbin/dropbear -F -E -s -g -r /tmp/hk' >/dev/null
O="-o BatchMode=yes -o ConnectTimeout=5 -o StrictHostKeyChecking=no -o UserKnownHostsFile=/dev/null -o HostKeyAlgorithms=+ssh-rsa -o PubkeyAcceptedAlgorithms=+ssh-rsa -p $PORT root@127.0.0.1"
S="ssh -i secrets/screen_key -o IdentitiesOnly=yes $O"; r=
for i in $(seq 1 45); do r=$($S 'echo LOGIN-OK' 2>&1 | grep -v -i warning | tail -1) || true; case "$r" in *LOGIN-OK*|*signature*) break;; esac; sleep 1; done
echo "login: $r"; [ "$r" = LOGIN-OK ]
A=$(cat strip/third_party/fonts/inter-600.ttf | $S 'cat > /tmp/x; md5sum < /tmp/x' 2>/dev/null | cut -c1-32); B=$(md5sum < strip/third_party/fonts/inter-600.ttf | cut -c1-32)
[ "$A" = "$B" ] && echo "transfer: OK"
M=$(ssh -v -o PubkeyAuthentication=no $O true 2>&1 | grep -o 'can continue: .*' | tail -1); echo "without key, server offers: ${M#can continue: }"
case "$M" in *password*) echo "FAIL: password login possible"; exit 1;; *publickey*) echo "password login: off";; *) echo "FAIL: unclear"; exit 1;; esac
