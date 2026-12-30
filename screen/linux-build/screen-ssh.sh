#!/bin/bash
# SSH to the screen over Wi-Fi: ./screen-ssh.sh <address shown on the screen> [command]
# Dropbear 2015 only knows RSA/SHA-1 signatures, which new OpenSSH clients turn off by default.
set -eu
cd "$(dirname "$0")/.."
H=$1; shift
exec ssh -i secrets/screen_key -o IdentitiesOnly=yes -o PasswordAuthentication=no -o ConnectTimeout=10 \
  -o StrictHostKeyChecking=accept-new -o UserKnownHostsFile=secrets/screen_known_hosts \
  -o HostKeyAlgorithms=+ssh-rsa -o PubkeyAcceptedAlgorithms=+ssh-rsa "root@$H" "$@"
