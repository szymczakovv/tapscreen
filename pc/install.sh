#!/bin/bash
# Builds the program and copies it to %USERPROFILE%\TapScreen. Settings and keys in "dane" stay.
set -e
cd "$(dirname "$0")"
T="$USERPROFILE/TapScreen"
O=bin/Release/net10.0-windows10.0.19041.0

dotnet build -c Release -nologo -v q
if [ -f "$T/TapScreen.exe" ]; then
    "$T/TapScreen.exe" --zamknij
    for i in $(seq 60); do
        tasklist | grep -q "^TapScreen.exe" || break
        sleep .5
    done
fi

mkdir -p "$T/dane" "$T/ekran"
cp $O/TapScreen.{exe,deps.json,runtimeconfig.json} $O/*.dll "$T/"
cp ../screen/panel/build/ekran.tgz "$T/ekran/"
echo "Installed in $T"
