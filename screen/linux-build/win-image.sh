#!/bin/bash
# Windows/Docker Desktop: build the apps, stage the rootfs and build the final SD image (needs a finished ./win-sdk.sh).
#   ./win-image.sh          test screen (--diag)
#   APP=strip ./win-image.sh   clock/weather strip
#   APP=panel ./win-image.sh   desk panel driven by the PC program (the one in use)
# Staging happens on the Docker volume bqcc-out (Windows bind mounts lose file modes). SECRETS: that volume and
# out/bqcc-sd.img contain the Wi-Fi password.
set -euo pipefail
export MSYS_NO_PATHCONV=1
cd "$(dirname "$0")"; W=$(cd .. && pwd -W); mkdir -p out
APP=${APP:-diag}
if [ "$(docker inspect -f '{{.State.Running}}' tina-build 2>/dev/null)" = true ]; then echo "tina-build is still running"; exit 1; fi
docker volume create bqcc-out >/dev/null
echo "== apps + staging"
docker run --rm --user root -e JOBS="${JOBS:-8}" -e APP="$APP" -v tina-home:/home/build -v bqcc-out:/out -v "$W:/repo:ro" tina-build bash -c '
set -e
rm -rf /w && mkdir /w && tar c -C /repo --exclude ./.git --exclude ./linux-build/out --exclude ./strip/build --exclude ./downloads --exclude ./strip/third_party/lvgl . | tar x -C /w
find /w -type d -exec chmod 755 {} + ; find /w -type f -exec chmod 644 {} +
bash /w/linux-build/fix-lvgl.sh /home/build/lvgl
mkdir -p /w/strip/third_party/lvgl && cp -r /home/build/lvgl/src /home/build/lvgl/*.h /w/strip/third_party/lvgl/
[ -f /w/strip/strip.conf ] || sed -e "s/^lat = .*/lat = 52.2297/" -e "s/^lon = .*/lon = 21.0122/" -e "s/^place = .*/place = Warszawa/" /w/strip/strip.conf.example > /w/strip/strip.conf
[ "$APP" = diag ] && sed -i "s#deskstrip --config /etc/strip.conf#deskstrip --diag --assets /usr/share/strip/fonts#" /w/linux-build/overlay/strip.init
grep -n "command /usr/bin/deskstrip" /w/linux-build/overlay/strip.init
ln -sfn /w/strip /strip; ln -sfn /out /w/linux-build/out; ln -sf /etc/ssl/certs/ca-certificates.crt /etc/ssl/cert.pem
mkdir -p /out/aic8800
chown -R build:build /w /out
sed -n "/<<.EOF./,/^EOF/p" /w/linux-build/build-apps.sh | sed "1d;\$d" > /tmp/apps.sh; grep -q "== AIC8800 driver" /tmp/apps.sh
runuser -u build -- bash /tmp/apps.sh
runuser -u build -- bash /w/linux-build/stage-rootfs.sh
if [ "$APP" = panel ]; then       # the desk panel and its newer SSH server (./build-panel.sh screen, ./build-ssh.sh)
  E=/out/rootfs-extra; mkdir -p $E/usr/sbin; rm -rf /tmp/k; mkdir /tmp/k; tar xzf /w/panel/build/ekran.tgz -C /tmp/k; (cd /tmp/k && md5sum -c sums)
  install -m 755 /tmp/k/deskstrip $E/usr/bin/deskstrip; install -m 755 /tmp/k/strip.init $E/etc/init.d/strip; install -m 644 /tmp/k/sums $E/etc/panel.sums; install -m 755 /w/ssh-build/dropbear $E/usr/sbin/panel-ssh
fi
if [ -f /w/secrets/screen_key.pub ]; then
  mkdir -p /out/rootfs-extra/etc/dropbear; install -m 600 /w/secrets/screen_key.pub /out/rootfs-extra/etc/dropbear/authorized_keys
  chown -R build:build /out/rootfs-extra; echo "remote access: SSH with key"
fi
rm -f /out/*.img'
echo "== image"
docker rm tina-build >/dev/null 2>&1 || true
docker run -d --name tina-build -e JOBS="${JOBS:-8}" -e SDK_ONLY=0 -v tina-home:/home/build -v bqcc-out:/out -v "$W/linux-build/overlay:/bqcc:ro" \
  -v "$W/linux-build/build-in-container.sh:/usr/local/bin/build-in-container.sh:ro" tina-build >/dev/null
R=$(docker wait tina-build); docker logs tina-build > out/image-build.log 2>&1
[ "$R" = 0 ] || { echo "IMAGE BUILD FAILED ($R)"; tail -30 out/image-build.log; exit 1; }
docker run --rm -v bqcc-out:/out:ro -v "$W/linux-build/out:/win" tina-build bash -c 'ls -la /out/*.img; cp /out/tina_d1s-hz-b500_sd_uart3.img /win/bqcc-sd.img; sha256sum /win/bqcc-sd.img'
echo "DONE: out/bqcc-sd.img"
