#!/usr/bin/env bash
#
# Builds an LGPL libvlc runtime for the launcher.
#
# Why this exists
# ---------------
# VideoLAN's prebuilt packages cannot be used as-is. Their contribs configure FFmpeg
# with "--enable-gpl --enable-postproc" (libpostproc is GPL-only, and enabling it
# forces the whole libav* stack to GPL), so the libavcodec_plugin they ship reports:
#
#     libavcodec license: GPL version 2 or later
#
# Pruning the plugin set removes the separately-GPL plugins (x264, crystalhd) but
# cannot fix this one, because the GPL code is linked into the decoder we actually
# need. LANCommander is MIT and ships this binary alongside itself, so the decoder has
# to be rebuilt from source against an LGPL FFmpeg.
#
# libavcodec_plugin is a VLC module, not a standalone FFmpeg binary - it can only be
# compiled inside VLC's build tree. So this builds VLC's contribs and then VLC itself,
# rather than building FFmpeg separately and swapping a file.
#
# Expected to run inside one of VideoLAN's own toolchain images, which is how VLC
# builds upstream; see .github/workflows/LANCommander.VLC.yml.
#
# Usage:
#   build-vlc-lgpl.sh <host-triplet> <output-dir>
#
#   e.g. build-vlc-lgpl.sh x86_64-w64-mingw32 out/win-x64
#        build-vlc-lgpl.sh aarch64-w64-mingw32 out/win-arm64
#        build-vlc-lgpl.sh x86_64-linux-gnu out/linux-x64
#
# Environment:
#   VLC_VERSION   VLC tag to build (default: pinned below - keep in step with the
#                 VideoLAN.LibVLC.* versions in Directory.Packages.props)

set -euo pipefail

# Keep in step with Directory.Packages.props. Building a different version than the
# NuGet packages pin would produce a runtime whose plugins do not match the allowlist.
VLC_VERSION="${VLC_VERSION:-3.0.21}"

HOST="${1:?usage: $0 <host-triplet> <output-dir>}"
OUTDIR="${2:?usage: $0 <host-triplet> <output-dir>}"
# Absolute, since the build changes directory before collecting into it.
mkdir -p "$OUTDIR"
OUTDIR="$(cd "$OUTDIR" && pwd)"

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
WORKDIR="${WORKDIR:-$(pwd)/.vlc-build}"

# Decoders/demuxers/parsers to keep. This mirrors build/VlcPlugins.props: the plugin
# allowlist decides which VLC modules ship, this decides what FFmpeg can do inside the
# one module that matters. H.264/AAC is what the server produces; VP8/VP9/Opus/Vorbis
# cover WebM sources.
FFMPEG_MINIMAL_CONF="
--disable-everything
--disable-programs
--disable-doc
--disable-postproc
--enable-decoder=h264,aac,mp3,vp8,vp9,opus,vorbis,flac,pcm_s16le
--enable-parser=h264,aac,vp8,vp9,opus,vorbis
--enable-demuxer=mov,matroska,ogg,h264
--enable-protocol=file
"

echo "=== Building LGPL libvlc $VLC_VERSION for $HOST ==="

mkdir -p "$WORKDIR"
cd "$WORKDIR"

if [[ ! -d "vlc-$VLC_VERSION" ]]; then
  echo "--- Fetching VLC $VLC_VERSION ---"
  curl -fsSL "https://download.videolan.org/vlc/$VLC_VERSION/vlc-$VLC_VERSION.tar.xz" -o "vlc.tar.xz"
  tar -xf vlc.tar.xz
fi

cd "vlc-$VLC_VERSION"

# ---------------------------------------------------------------------------
# Contribs
#
# "--disable-gpl" is the flag that does the real work: it drops the GPL contrib
# packages (x264, x265, ...) and, critically, builds FFmpeg without --enable-gpl.
# "--disable-gnuv3" keeps us on LGPLv2.1 rather than pulling in v3-only contribs,
# which keeps the obligations identical to libvlc's own.
# ---------------------------------------------------------------------------
echo "--- Building contribs (LGPL) ---"
# Build in contrib/build-<host>: the contribs install into contrib/<host>, and building
# in the install directory makes CMake contribs pick up the wrong files.
mkdir -p "contrib/build-$HOST"
pushd "contrib/build-$HOST" > /dev/null

# Narrow FFmpeg to the codecs we actually decode. Appending to FFMPEGCONF rather than
# replacing it preserves the cross-compilation flags the contrib system computes.
mkdir -p ../src
cat >> ../src/ffmpeg/rules.mak <<EOF

# Appended by LANCommander (build/build-vlc-lgpl.sh): restrict FFmpeg to the codecs
# the launcher actually decodes. Cuts libavcodec_plugin from ~16.5 MB to a few MB.
FFMPEGCONF += $(echo $FFMPEG_MINIMAL_CONF | tr '\n' ' ')
EOF

CONTRIB_CONF=()
if [[ "$HOST" == *linux* ]]; then
  # VLC's contribs aren't maintained for native Linux builds: several fail (gmp
  # needs GPLv3, glslang's CMake setup breaks). Build only what playback needs
  # (FFmpeg, dav1d for AV1, Matroska/Ogg demuxing) and let the rest of VLC use
  # the system libraries, which the dependency report below checks.
  # speexdsp (the audio resampler) is built too: Bazzite doesn't ship it.
  CONTRIB_CONF+=(--disable-all --enable-ffmpeg --enable-dav1d
    --enable-ebml --enable-matroska --enable-ogg --enable-zlib --enable-speexdsp)
fi
../bootstrap --host="$HOST" --disable-gpl --disable-gnuv3 "${CONTRIB_CONF[@]}"
make -j"$(nproc)"
popd > /dev/null

# ---------------------------------------------------------------------------
# VLC itself. We only want libvlc, libvlccore and the plugins - no interfaces, no
# player UI - so most of VLC is disabled here.
# ---------------------------------------------------------------------------
echo "--- Building libvlc ---"
./bootstrap

mkdir -p "build-$HOST"
pushd "build-$HOST" > /dev/null

# Installed into a staging prefix so plugins land in their <subdir>/ layout, which the
# allowlist copy below expects. In the build tree they sit flat in modules/.libs.
STAGE="$WORKDIR/stage-$HOST"

if [[ "$HOST" == *linux* ]]; then
  # libvlccore links libidn (IDN host names) whenever its pkg-config file exists, and
  # VLC 3 has no switch for it. Fedora-based systems like Bazzite only ship libidn2,
  # so a libvlccore linked against libidn.so.12 fails to load there.
  if pkg-config --exists libidn; then
    echo "error: libidn development files are installed; remove them before building" >&2
    exit 1
  fi
fi

../configure \
  --host="$HOST" \
  --prefix="$STAGE" \
  --disable-lua \
  --disable-vlc \
  --disable-qt \
  --disable-skins2 \
  --disable-nls \
  --disable-x264 \
  --disable-x265 \
  --disable-x26410b \
  --disable-crystalhd \
  --disable-postproc \
  --disable-dvdcss \
  --disable-dvdread \
  --disable-dvdnav \
  --disable-bluray \
  --disable-srt \
  --disable-vnc \
  --disable-freerdp \
  --disable-schroedinger \
  --enable-avcodec \
  --enable-mkv \
  --enable-ogg

make -j"$(nproc)"
make install
popd > /dev/null

# ---------------------------------------------------------------------------
# Collect. Reuses the same allowlist as every other platform so the produced runtime
# and the CI-pruned ones cannot drift apart.
# ---------------------------------------------------------------------------
echo "--- Collecting runtime into $OUTDIR ---"
mkdir -p "$OUTDIR/plugins"

# Core libraries, dereferencing symlinks so the content survives archiving.
find "$STAGE" -name "libvlc.dll" -o -name "libvlccore.dll" \
              -o -name "libvlc.so.*" -o -name "libvlccore.so.*" \
              -o -name "libvlc.*.dylib" -o -name "libvlccore.*.dylib" \
  | while read -r lib; do cp -L "$lib" "$OUTDIR/"; done

# The PulseAudio output plugin links VLC's own helper library, installed next to the
# plugins rather than with libvlc. The launcher loads it from the runtime root.
find "$STAGE" -name "libvlc_pulse.so.0" | while read -r lib; do cp -L "$lib" "$OUTDIR/"; done

bash "$SCRIPT_DIR/prune-vlc.sh" copy "$STAGE/lib/vlc/plugins" "$OUTDIR/plugins"

if [[ -z "$(find "$OUTDIR/plugins" -type f)" ]]; then
  echo "error: no plugins were collected from $STAGE/lib/vlc/plugins" >&2
  exit 1
fi

# License texts, which have to accompany the binaries: VLC's own (LGPL 2.1) and those of
# every contrib built into it (FFmpeg, dav1d, Ogg, ...).
mkdir -p "$OUTDIR/licenses"
cp COPYING.LIB "$OUTDIR/licenses/vlc-COPYING.LIB"
for dir in contrib/build-"$HOST"/*/; do
  name="$(basename "$dir")"
  find "$dir" -maxdepth 1 -type f \( -iname 'COPYING*' -o -iname 'LICENSE*' -o -iname 'LICENCE*' \) \
    | while read -r file; do cp "$file" "$OUTDIR/licenses/$name-$(basename "$file")"; done
done
ls "$OUTDIR/licenses"

if [[ "$HOST" == *linux* ]]; then
  # Debug information makes up most of the size; the runtime is never debugged in place.
  find "$OUTDIR" -name "*.so*" -type f -exec strip --strip-unneeded {} +

  # What the runtime needs from the system it runs on. Everything here has to exist on
  # SteamOS and Fedora-based distributions such as Bazzite, and the newest GLIBC symbol
  # version must not be newer than theirs.
  echo "--- System libraries needed ---"
  find "$OUTDIR" -name "*.so*" -type f -exec readelf -d {} + 2>/dev/null \
    | sed -n 's/.*(NEEDED).*\[\(.*\)\]/\1/p' | sort | uniq -c | sort -rn
  echo "--- Newest GLIBC symbol version ---"
  find "$OUTDIR" -name "*.so*" -type f -exec objdump -T {} + 2>/dev/null \
    | grep -o 'GLIBC_[0-9.]*' | sort -V -u | tail -1
fi

echo "--- Verifying license ---"
bash "$SCRIPT_DIR/prune-vlc.sh" verify "$OUTDIR"

echo "=== Done: $OUTDIR ($(du -sh "$OUTDIR" | cut -f1)) ==="
