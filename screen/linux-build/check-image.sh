#!/bin/bash
# Checks the finished image (volume bqcc-out) before it goes on a card. Prints no secrets.
set -eu
export MSYS_NO_PATHCONV=1
cd "$(dirname "$0")"; P=$(cd .. && pwd -W)
docker run --rm -i --user root -v bqcc-out:/out:ro -v tina-home:/home/build:ro -v "$P:/repo:ro" tina-build bash -s <<'IN'
bad=0; t(){ if eval "$2"; then echo "OK   $1"; else echo "FAIL $1"; bad=1; fi; }
IMG=/out/tina_d1s-hz-b500_sd_uart3.img; I=/home/build/hz/out/d1s-hz-b500_sd/image
dd if=$IMG of=/tmp/r.img bs=512 skip=73728 count=1048576 status=none
r(){ debugfs -R "$1" /tmp/r.img 2>/dev/null; }
has(){ r "stat $1" | grep -q Inode; }
t "card copy equals the built image" 'cmp -s $IMG /repo/linux-build/out/bqcc-sd.img'
t "filesystem clean" 'e2fsck -fn /tmp/r.img >/dev/null 2>&1'
for f in /usr/bin/deskstrip /usr/bin/mcud /usr/sbin/dropbear /usr/sbin/wpa_supplicant /etc/rc.d/S11mcud /etc/rc.d/S50dropbear /etc/rc.d/S94bqcc-wifi /etc/rc.d/S99strip /usr/share/strip/fonts/inter-600.ttf; do t "has $f" "has $f"; done
t "no adb" '! has /bin/adbd && ! has /etc/init.d/adbd && ! has /etc/rc.d/S80adbd'
t "no telnet" '! has /etc/init.d/telnet'
t "SSH key" 'r "cat /etc/dropbear/authorized_keys" | cmp -s - /repo/secrets/screen_key.pub'
t "Wi-Fi file" 'r "cat /etc/wpa_bqcc.conf" | cmp -s - /repo/secrets/wpa_supplicant.conf'
t "first-boot script (password logins off)" 'r "cat /etc/uci-defaults/99-bqcc" | cmp -s - /repo/linux-build/overlay/99-bqcc'
t "Wi-Fi driver matches kernel" 'r "dump /usr/lib/bqcc/aic8800_fdrv.ko /tmp/f.ko"; [ "$(strings /tmp/f.ko | sed -n s/^vermagic=//p | xargs)" = "$(strings /home/build/hz/lichee/linux-5.4/vmlinux | grep -m1 "^5.4.61 .*riscv" | xargs)" ]'
t "panel program is the released one" 'mkdir -p /tmp/k; tar xzf /repo/panel/build/ekran.tgz -C /tmp/k; r "cat /usr/bin/deskstrip" | cmp -s - /tmp/k/deskstrip && r "cat /etc/init.d/strip" | cmp -s - /tmp/k/strip.init && r "cat /etc/panel.sums" | cmp -s - /tmp/k/sums'
t "newer SSH server" 'r "cat /usr/sbin/panel-ssh" | cmp -s - /repo/ssh-build/dropbear'
t "kernel, panel driver and touch wiring in both boot packages" 'python3 -c "
import lzma
f=open(\"$IMG\",\"rb\").read(); L=open(\"$I/epos.img.lzma\",\"rb\").read(); d=lzma.decompress(L); t=open(\"$I/sunxi.dtb\",\"rb\").read()
assert f.count(L)==2 and t in d and b\"gt9xxnew_ts\" in t and b\"he0801a068\" in d and b\"Linux version 5.4.61\" in d and f[8196:8204]==b\"eGON.BT0\" and f[510:512]==b\"\\x55\\xaa\""'
exit $bad
IN
