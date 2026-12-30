# tapscreen

A cheap 10.26" CarPlay screen (BQCC, 1600×600 touch) turned into a desk panel for Windows: Spotify, app and shortcut
keys, mic mute, headphone and mouse battery, Claude Code status. Without the PC, or while it is locked or asleep, it shows
a clock, calendar and weather.

![The screen on a desk](docs/photo.png)

Main screen:

![Main screen](docs/main.png)

Without the PC:

![Standby view](docs/standby.png)

A personal project, shared as is. The interface is in Polish.

## How it works

- `pc/` is a Windows program (C#, WPF). It draws everything and sends it to the screen as pictures over SSH.
- `screen/panel/` is a small C program on the screen. It shows the pictures, handles touch and draws the standby view.
  The protocol is described at the top of [panel.c](screen/panel/src/panel.c).
- `screen/linux-build/` builds a Linux SD card image for the screen. The original firmware is not touched: take the card
  out and it is a CarPlay screen again.

## Hardware

Board marked **HZ-B500-MB VER2.0** (Allwinner F133, AIC8800 Wi-Fi). Similar looking screens can have different boards, so
compare yours with [HARDWARE.md](screen/HARDWARE.md) first. You also need a microSD card and a 12–24 V power supply.

## Build

On Windows with Docker Desktop, Git Bash, the .NET 10 SDK, Python with Pillow, and Chrome. The first SDK build takes
hours and about 40 GB of disk.

```bash
# Wi-Fi and an SSH key for the screen
cp screen/secrets/wpa_supplicant.conf.example screen/secrets/wpa_supplicant.conf   # then fill it in
ssh-keygen -t rsa -b 2048 -N "" -f screen/secrets/screen_key

# SD card image: screen/linux-build/out/bqcc-sd.img
python screen/panel/tools/assets.py
python screen/panel/tools/standby.py
cd screen/linux-build
./win-sdk.sh
./build-ssh.sh
./build-panel.sh screen
APP=panel ./win-image.sh
cd ../..

# Windows program, installed in %USERPROFILE%\TapScreen
./pc/install.sh
cp screen/secrets/screen_key "$USERPROFILE/TapScreen/dane/klucz"
```

Write the image to the card with [write-sd.ps1](screen/linux-build/write-sd.ps1) (it erases the whole card), start the
screen, then run `TapScreen.exe`. Later versions of the screen program are installed over Wi-Fi by the Windows program.

The image contains your Wi-Fi password, so don't share it. The time zone (Warsaw) is set in
`screen/linux-build/overlay/99-bqcc` and `strip.init`.

Spotify playback works without an account. Playlists and the queue need your own Spotify app id, the program explains how.

## Known issues

- After a `reboot` the screen's Wi-Fi does not come back until you unplug the power.

## Credits

- [bqcc-desk-display](https://github.com/rvd-online-repo/bqcc-desk-display): the Linux bring-up for this board. Most of
  `screen/` outside `panel/` comes from there.
- [hz-b500-linux](https://github.com/Gamadril/hz-b500-linux) by Gamadril, which that is based on.
- [Open-Meteo](https://open-meteo.com) for the weather, [Albert Sans](https://github.com/usted/Albert-Sans) for the font.

Not affiliated with BQCC, Apple, Spotify or Anthropic.

## License

MIT, except for a few files listed in [LICENSE](LICENSE).
