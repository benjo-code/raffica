#!/usr/bin/env bash
# Builds, packages and smoke-tests the Linux release files inside ubuntu:22.04, so that the binaries link against
# glibc 2.35 (Docs/DECISIONS.md, entry "Raffica PDF: packaging and release (M2.6)"). Called by release.yml:
#
#   docker run --rm -v "$PWD:/work" -v "$DOTNET_INSTALL_DIR:/dotnet:ro" -w /work \
#     -e VERSION -e DEBVERSION -e HOST_UID -e HOST_GID "$UBUNTU_IMAGE" bash packaging/linux/container-build.sh
#
# UBUNTU_IMAGE is ubuntu:22.04 pinned by digest (the value in release.yml, Docs/DECISIONS.md says how to update it).
# The container has no GH_TOKEN and uploads nothing; the workflow uploads from the host. Files end up in out/release.
set -euo pipefail

: "${VERSION:?VERSION is not set}"
: "${DEBVERSION:?DEBVERSION is not set}"
: "${HOST_UID:?HOST_UID is not set}"
: "${HOST_GID:?HOST_GID is not set}"

# Files written as root would block the next checkout on the runner.
trap 'chown -R "$HOST_UID:$HOST_GID" /work' EXIT

export DEBIAN_FRONTEND=noninteractive
apt-get update
apt-get install -y --no-install-recommends \
  ca-certificates curl clang zlib1g-dev binutils dpkg squashfs-tools xvfb \
  libfontconfig1 libx11-6 libice6 libsm6 libicu70 libssl3 lintian desktop-file-utils

export PATH="/dotnet:$PATH" DOTNET_ROOT=/dotnet DOTNET_CLI_HOME=/tmp/dotnet-home DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1
export AVALONIA_TELEMETRY_OPTOUT=1
export HOME=/tmp/home XDG_CACHE_HOME=/tmp/home/.cache
# NuGet follows DOTNET_CLI_HOME, tools/licenses.cs follows HOME: one explicit folder for both.
export NUGET_PACKAGES=/tmp/nuget-packages
mkdir -p "$HOME"

ldd --version | sed -n 1p
dotnet --version

# The self-test of tools/package.cs runs on the host (release.yml): jammy's squashfs-tools 4.5 are older than the 4.6
# that its reproducibility checks assume.
dotnet run tools/licenses.cs -- selftest

dotnet publish src/Raffica.Cli -c Release -r linux-x64 -p:Version="$VERSION" -o out/cli
dotnet publish src/Raffica.Pdf -c Release -r linux-x64 -p:Version="$VERSION" -o out/app

dotnet run tools/smoke-cli.cs -- out/cli/raffica
dotnet run tools/licenses.cs -- check --publish-dir out/app --publish-dir out/cli

# Raffica Write is published, checked and smoke-tested here like the PDF app (against the glibc floor); further down it is packaged
# as its own .deb and AppImage. The publish folders are out/write, out/write-layout and out/write-corpus; every publish log is
# searched for trim and AOT warnings (IL2xxx, IL3xxx), as in ci.yml.
mkdir -p out/logs
dotnet publish src/Raffica.Write -c Release -r linux-x64 -p:Version="$VERSION" -o out/write 2>&1 | tee out/logs/write-publish.log
if grep -E 'IL[23][0-9]{3}' out/logs/write-publish.log; then echo "the Write app publish has trim or AOT warnings" >&2; exit 1; fi
dotnet publish bench/write-layout -c Release -r linux-x64 -o out/write-layout 2>&1 | tee out/logs/write-layout-publish.log
if grep -E 'IL[23][0-9]{3}' out/logs/write-layout-publish.log; then echo "the Write layout benchmark publish has trim or AOT warnings" >&2; exit 1; fi
dotnet publish bench/write-corpus -c Release -r linux-x64 -o out/write-corpus 2>&1 | tee out/logs/write-corpus-publish.log
if grep -E 'IL[23][0-9]{3}' out/logs/write-corpus-publish.log; then echo "the Write corpus tool publish has trim or AOT warnings" >&2; exit 1; fi

dotnet run tools/licenses.cs -- check --publish-dir out/write

# The same glibc floor as the PDF app (libSkiaSharp.so needs libfontconfig.so.1 here too), and the one rule of the Write publish: no
# PDFium library (Raffica.Write.csproj excludes the native PDFium assets).
if find out/write -type f -name '*pdfium*' | grep -q .; then echo "the Write publish holds a PDFium library" >&2; exit 1; fi
write_files=$(find out/write -maxdepth 1 -type f \( -name RafficaWrite -o -name '*.so' -o -name '*.so.*' \) | sort)
echo "$write_files"
# shellcheck disable=SC2086
dotnet run tools/check-binary.cs -- $write_files --max-glibc 2.35 --allow-needed libfontconfig.so.1

# --print-string runs before any window exists, so no display is needed.
de=$(out/write/RafficaWrite --print-string TabView --lang de)
[ "$de" = "Ansicht" ] || { echo "expected 'Ansicht' with --lang de, got: $de" >&2; exit 1; }
en=$(out/write/RafficaWrite --print-string TabView --lang en)
[ "$en" = "View" ] || { echo "expected 'View' with --lang en, got: $en" >&2; exit 1; }
echo "the published Write app prints German and English strings"
out/write-layout/write-layout-bench check --root .

# The same 1000 cases of seed 1 as the pull request gate (ci.yml), at most 60 seconds; a finding exits 1.
out/write-corpus/write-corpus fuzz --root testdata/write-corpus --seed 1 --iterations 1000 --seconds 60

# The OCR library and the language data were fetched on the host (release.yml, SHA-256 pinned in tools/native-fetch.cs); the
# library is checked against the glibc floor like the rest.
test -f out/native/libtesseract.so && test -f out/native/tessdata/eng.traineddata || { echo 'out/native is missing: run tools/native-fetch.cs on the host first' >&2; exit 1; }

# Blocking: a binary that needs a newer glibc or libstdc++ than Ubuntu 22.04 offers must not be shipped.
files=$(find out/app out/cli out/native -maxdepth 1 -type f \( -name RafficaPdf -o -name raffica -o -name '*.so' -o -name '*.so.*' \) | sort)
echo "$files"
# libSkiaSharp.so needs libfontconfig.so.1: the .deb depends on libfontconfig1 and the AppImage takes it from the host (same exception as ElfRules in tools/package.cs).
# shellcheck disable=SC2086
dotnet run tools/check-binary.cs -- $files --max-glibc 2.35 --allow-needed libfontconfig.so.1

dotnet run tools/package.cs -- layout --rid linux-x64 --app out/app --cli out/cli --out out/layout --native out/native

# The first smoke test above has no OCR library next to the binary and only runs `ocr --dry-run`; the layout has the library and
# tessdata/ as shipped, so this run does the real `ocr` on ocr-scan.pdf (a package whose library does not load fails here, not at the user).
dotnet run tools/smoke-cli.cs -- out/layout/cli/raffica

dotnet run tools/package.cs -- deb --layout out/layout --version "$VERSION" --out "out/release/raffica-pdf_${DEBVERSION}_amd64.deb"
dotnet run tools/package.cs -- deb-smoke "out/release/raffica-pdf_${DEBVERSION}_amd64.deb"

dotnet run tools/package.cs -- runtime-fetch
dotnet run tools/package.cs -- appimage --layout out/layout --version "$VERSION" --out "out/release/RafficaPdf-$VERSION-x86_64.AppImage"
xvfb-run -a dotnet run tools/package.cs -- appimage-smoke "out/release/RafficaPdf-$VERSION-x86_64.AppImage"

# Raffica Write: its own layout (no CLI, no OCR, no PDFium), .deb and AppImage, each smoke-tested.
dotnet run tools/package.cs -- layout --rid linux-x64 --write out/write --out out/layout-write

dotnet run tools/package.cs -- deb --app write --layout out/layout-write --version "$VERSION" --out "out/release/raffica-write_${DEBVERSION}_amd64.deb"
dotnet run tools/package.cs -- deb-smoke --app write "out/release/raffica-write_${DEBVERSION}_amd64.deb"

dotnet run tools/package.cs -- appimage --app write --layout out/layout-write --version "$VERSION" --out "out/release/RafficaWrite-$VERSION-x86_64.AppImage"
xvfb-run -a dotnet run tools/package.cs -- appimage-smoke --app write "out/release/RafficaWrite-$VERSION-x86_64.AppImage"

# libfuse inside the AppImage runtime is LGPL-2.1: its source and the runtime's build scripts go to the release too.
dotnet run tools/package.cs -- runtime-sources --out out/release

dotnet run tools/package.cs -- sums \
  "out/release/raffica-pdf_${DEBVERSION}_amd64.deb" \
  "out/release/RafficaPdf-$VERSION-x86_64.AppImage" \
  "out/release/raffica-write_${DEBVERSION}_amd64.deb" \
  "out/release/RafficaWrite-$VERSION-x86_64.AppImage" \
  out/release/fuse-3.15.0.tar.xz \
  out/release/type2-runtime-20251108.tar.gz \
  --out out/release/SHA256SUMS-linux.txt
