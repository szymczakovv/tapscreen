# Screen

Linux for the BQCC 10.26" screen, based on [bqcc-desk-display](https://github.com/rvd-online-repo/bqcc-desk-display).
See the [main README](../README.md) for the build steps.

| Path | What |
|---|---|
| `panel/` | The desk panel program that the PC talks to |
| `strip/` | The original clock, weather and calendar app, and `mcud`, which answers the board's power controller |
| `linux-build/` | Docker build of the SD card image. `win-sdk.sh` first, then `win-image.sh`; `write-sd.ps1` writes the card |

Notes from the bring-up: [HARDWARE.md](HARDWARE.md) (the board), [FINDINGS.md](FINDINGS.md) (stock firmware),
[PANEL.md](PANEL.md) (display and touch), [BRINGUP.md](BRINGUP.md) (log). They mention some tools that are not in this
repo: the serial console and flash backup scripts, the macOS scripts and the calendar server are in
[bqcc-desk-display](https://github.com/rvd-online-repo/bqcc-desk-display).
