#!/bin/sh
# Build mit Mono (Linux) – erzeugt eine .NET-Framework-4.x-EXE für Windows.
# Unter Windows alternativ: build.cmd (csc.exe aus .NET Framework 4.8)
set -e
cd "$(dirname "$0")"
mkdir -p bin
mcs -langversion:5 -nowarn:0162,0168,0219,0414,0649,1591 -target:winexe -sdk:4.5 -optimize+ -platform:anycpu -out:bin/ML-Control.exe \
  -win32icon:res/app.ico \
  -r:System.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll -r:System.Management.dll \
  -resource:res/DSEG7Classic-Bold.ttf,DSEG7.ttf \
  -resource:res/DSEG14Classic-Bold.ttf,DSEG14.ttf \
  -resource:res/app.ico,app.ico \
  -resource:res/web.html,web.html \
  -resource:res/opus-decoder.min.js,opus-decoder.js \
  -recurse:'lib/Concentus/*.cs' \
  src/*.cs
echo "OK: bin/ML-Control.exe"
