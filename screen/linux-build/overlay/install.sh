#!/bin/sh
# Runs on the screen, in the unpacked update folder. Puts the previous version back if the new one does not keep running.
cd /usr/panel-new || exit 1
md5sum -c sums >/dev/null 2>&1 || { echo "ERR transfer damaged, nothing changed"; exit 1; }
start() { /etc/init.d/strip stop; sleep 1; /etc/init.d/strip start; sleep 2; a=$(pidof deskstrip); sleep 4; b=$(pidof deskstrip); [ -n "$a" ] && [ "$a" = "$b" ]; }
cp -p /usr/bin/deskstrip /usr/bin/deskstrip.old && cp -p /etc/init.d/strip /etc/strip.init.old || exit 1
chmod 755 deskstrip strip.init bqcc-button; mv bqcc-button /usr/libexec/bqcc-button; mv deskstrip /usr/bin/deskstrip; mv strip.init /etc/init.d/strip; sync
if start; then echo "OK installed"; cd /; rm -rf /usr/panel-new; exit 0; fi
cp -p /usr/bin/deskstrip.old /usr/bin/deskstrip.t && mv /usr/bin/deskstrip.t /usr/bin/deskstrip; cp -p /etc/strip.init.old /etc/init.d/strip; sync
start && echo "ERR new version crashed, previous one is back" || echo "ERR both versions crash"; exit 1
