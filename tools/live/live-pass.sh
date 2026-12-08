#!/usr/bin/env bash
# The live pass of Raffica Write on Linux and macOS (milestone 4.8): every scene of tools/live/scenes.txt as a picture of the real, Native AOT app, driven by real
# key events. tools/live/live-pass.ps1 is the Windows twin; both read the same scene list.
#
#   tools/live/live-pass.sh --exe <RafficaWrite> [--out <folder>] [--langs en,de] [--themes light,dark] [--sizes 1280x860,1024x600] [--only <regex>] [--no-esc] [--search-shots]
#
# Linux: the script needs a display (the workflow runs it under xvfb-run), starts openbox as the window manager, and uses xdotool for the keys, xwininfo for the window
# rectangles and ImageMagick import for the pictures. macOS: a Swift helper (tools/live/mac-input.swift, compiled here) posts the keys as CGEvents (Command is key code 55;
# AppleScript "keystroke ... using command down" would press Cmd+A first), screencapture takes the pictures, osascript only moves and sizes the window.
# A picture is the bounding box of the visible windows of the app's own process, and what lies in that box outside the windows of the app is painted grey, so nothing
# of the desktop is ever in a picture. Each run has its own scratch settings folder (never the settings of the user, never a shared recovery folder), the documents are
# scratch copies of the corpus files, and the pictures go to <out>/<theme>-<lang>-<width>x<height>/<scene>.png (the log is <out>/live-pass.log).
# Exit codes: 0 every scene was photographed; 1 no picture was made or a scene logged FAIL or NO WINDOW (the log and the pictures stay); 2 a bad argument (the values of
# --themes, --langs and --sizes are checked, --only must be a valid regular expression).
set -uo pipefail

EXE=""
OUT="artifacts/live-pass/$(uname -s | tr '[:upper:]' '[:lower:]')"
LANGS="en,de"
THEMES="light,dark"
SIZES="1280x860,1024x600"
ONLY=""
ESC=1
SEARCH_SHOTS=0
while [ $# -gt 0 ]; do
  case "$1" in
    --exe) EXE="$2"; shift 2 ;;
    --out) OUT="$2"; shift 2 ;;
    --langs) LANGS="$2"; shift 2 ;;
    --themes) THEMES="$2"; shift 2 ;;
    --sizes) SIZES="$2"; shift 2 ;;
    --only) ONLY="$2"; shift 2 ;;
    --no-esc) ESC=0; shift ;;
    --search-shots) SEARCH_SHOTS=1; shift ;;
    *) echo "unknown argument $1" >&2; exit 2 ;;
  esac
done
[ -x "$EXE" ] || { echo "--exe must name the Write binary" >&2; exit 2; }
# The values reach the app's command line and (a size) AppleScript: refuse anything but the known shapes before any of it is used.
for value in ${THEMES//,/ }; do [[ "$value" =~ ^(light|dark)$ ]] || { echo "--themes takes light and dark, not '$value'" >&2; exit 2; }; done
for value in ${LANGS//,/ }; do [[ "$value" =~ ^(en|de)$ ]] || { echo "--langs takes en and de, not '$value'" >&2; exit 2; }; done
for value in ${SIZES//,/ }; do [[ "$value" =~ ^[0-9]+x[0-9]+$ ]] || { echo "--sizes takes WIDTHxHEIGHT, not '$value'" >&2; exit 2; }; done
if [ -n "$ONLY" ]; then
  # In [[ =~ ]] a malformed regular expression is status 2 (no match is 1), which the scene filter below would read as "no match" and select nothing.
  { [[ "" =~ $ONLY ]]; } 2> /dev/null
  if [ $? -eq 2 ]; then echo "--only is not a valid regular expression: '$ONLY'" >&2; exit 2; fi
fi
EXE="$(cd "$(dirname "$EXE")" && pwd)/$(basename "$EXE")"
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$HERE/../.." && pwd)"
mkdir -p "$OUT"
OUT="$(cd "$OUT" && pwd)"
LOG="$OUT/live-pass.log"
SYSTEM="$(uname -s)"

FAILURES=0
# A line that starts with FAIL, or says NO WINDOW, counts: the script exits 1 at the end when one was logged or no picture was made.
log() {
  local line
  line="$(date +%H:%M:%S) $*"
  echo "$line" >> "$LOG"
  echo "$line"
  case "$*" in FAIL*|*"NO WINDOW"*) FAILURES=$((FAILURES + 1)) ;; esac
}

# ---- the platform layer ---------------------------------------------------------------------------------------------------------------------------------------
PID=""
WID=""
RUN=""

if [ "$SYSTEM" = "Linux" ]; then
  # xdotool types the umlaut of scenes.txt only in a UTF-8 locale (a bare container has none: "Invalid multi-byte sequence").
  case "${LC_ALL:-${LANG:-}}" in *UTF-8*|*utf8*) ;; *) export LC_ALL=C.UTF-8 ;; esac
  for tool in xdotool xwininfo import; do
    command -v "$tool" > /dev/null || { echo "$tool is missing (apt-get install xdotool x11-utils imagemagick)" >&2; exit 2; }
  done
  if [ -z "${DISPLAY:-}" ]; then echo "no display: run it under xvfb-run" >&2; exit 2; fi
  if command -v openbox > /dev/null && ! pgrep -x openbox > /dev/null; then
    openbox > "$OUT/openbox.log" 2>&1 &
    sleep 1
  fi

  p_windows() { # prints "x y w h" for every viewable window of the process
    local ids id info x y w h
    ids="$(xdotool search --onlyvisible --pid "$PID" 2> /dev/null)"
    for id in $ids; do
      info="$(xwininfo -id "$id" 2> /dev/null)" || continue
      echo "$info" | grep -q 'Map State: IsViewable' || continue
      x="$(echo "$info" | awk '/Absolute upper-left X:/ {print $4}')"
      y="$(echo "$info" | awk '/Absolute upper-left Y:/ {print $4}')"
      w="$(echo "$info" | awk '/Width:/ {print $2}')"
      h="$(echo "$info" | awk '/Height:/ {print $2}')"
      if [ "${w:-0}" -ge 40 ] && [ "${h:-0}" -ge 20 ]; then echo "$x $y $w $h"; fi
    done
  }
  p_main_window() { xdotool search --onlyvisible --pid "$PID" 2> /dev/null | head -n 1; }
  p_pointer() { xdotool getmouselocation 2> /dev/null | awk '{print $1 " " $2}' | tr -d 'xy:' ; }
  p_resize() { xdotool windowsize "$WID" "$1" "$2" windowmove "$WID" 20 20 2>&1; }
  p_focus() { xdotool windowfocus "$WID" 2> /dev/null; xdotool windowactivate "$WID" 2> /dev/null; return 0; }
  p_key() { # a key spec of scenes.txt
    case "$1" in
      alt) xdotool key Alt_L ;;
      mod+?) xdotool key "ctrl+${1#mod+}" ;;
      *) xdotool key "$1" ;;
    esac
  }
  p_type() { xdotool type --delay 45 -- "$1"; }
  p_search_open() { xdotool key alt+q; }
  p_capture() { # <png> <x> <y> <w> <h> then the window rectangles as "x y w h" on stdin
    import -window root -crop "$4x$5+$2+$3" +repage "$1"
  }
  p_prepare() { return 0; }
else
  HELPER="$OUT/mac-input"
  p_prepare() {
    if [ ! -x "$HELPER" ]; then
      swiftc -O "$HERE/mac-input.swift" -o "$HELPER" 2> "$OUT/swiftc.log" || { echo "the input helper did not compile (see $OUT/swiftc.log)" >&2; exit 2; }
    fi
  }
  p_windows() { "$HELPER" windows "$PID"; }
  p_pointer() { "$HELPER" pointer; }
  p_main_window() { "$HELPER" windows "$PID" | head -n 1 | tr ' ' ','; }
  p_resize() { # width height: the first window of the process through System Events (the keys never go through AppleScript)
    # $PID is a process id of ours and the size was checked against ^[0-9]+x[0-9]+$ at the start; nothing else reaches the script text. The output (an error text of
    # System Events, for example a missing Accessibility right) is printed so that the caller logs it.
    [[ "$1" =~ ^[0-9]+$ && "$2" =~ ^[0-9]+$ && "$PID" =~ ^[0-9]+$ ]] || { echo "refused: not a number"; return 2; }
    osascript -e "tell application \"System Events\" to tell (first process whose unix id is $PID) to tell window 1 to set {position, size} to {{20, 40}, {$1, $2}}" 2>&1
  }
  p_focus() { "$HELPER" activate "$PID"; sleep 0.3; }
  p_key() {
    case "$1" in
      alt) return 0 ;; # macOS has no key tips
      mod+?) "$HELPER" key "${1#mod+}" cmd ;;
      *) "$HELPER" key "$1" ;;
    esac
  }
  p_type() { "$HELPER" type "$1"; }
  p_search_open() { "$HELPER" key k cmd shift; }
  p_capture() {
    screencapture -x -R "$2,$3,$4,$5" "$1"
  }
fi

# The bounding box of the windows of the app; the picture is taken, then everything outside the windows is painted grey.
shoot() { # <png>
  local png="$1" rects left top right bottom x y w h
  rects="$(p_windows)"
  # What the helper listed (the rectangles only, never text) goes to its own file: a popup that is missing from a picture is missing here too, or it is not.
  echo "$(date +%H:%M:%S) $(basename "$png"): $(echo "$rects" | tr '\n' ';') pointer: $(p_pointer | tr '\n' ' ')" >> "$OUT/windows.log"
  [ -n "$rects" ] || return 1
  left=999999; top=999999; right=0; bottom=0
  while read -r x y w h; do
    [ -n "${w:-}" ] || continue
    [ "$x" -lt "$left" ] && left="$x"
    [ "$y" -lt "$top" ] && top="$y"
    [ $((x + w)) -gt "$right" ] && right=$((x + w))
    [ $((y + h)) -gt "$bottom" ] && bottom=$((y + h))
  done <<< "$rects"
  [ "$left" -lt 0 ] && left=0
  [ "$top" -lt 0 ] && top=0
  p_capture "$png" "$left" "$top" $((right - left)) $((bottom - top)) || return 1
  [ -s "$png" ] || return 1
  # Paint the gaps (the box minus the windows) grey: a grey canvas with the picture of each window put back on it. The picture is left as the screen drew it where
  # ImageMagick is missing (macOS has it on the hosted runner; a runner has nothing else on its screen).
  local cmd=""
  if command -v magick > /dev/null; then cmd="magick"; elif command -v convert > /dev/null; then cmd="convert"; fi
  if [ -n "$cmd" ]; then
    local -a layers=()
    while read -r x y w h; do
      [ -n "${w:-}" ] || continue
      layers+=( '(' "$png" -crop "${w}x${h}+$((x - left))+$((y - top))" +repage ')' -geometry "+$((x - left))+$((y - top))" -composite )
    done <<< "$rects"
    # built into a temporary file, because the picture is read while the result is made
    "$cmd" -size "$((right - left))x$((bottom - top))" "xc:#808080" "${layers[@]}" "$RUN/masked.png" 2> /dev/null && mv "$RUN/masked.png" "$png"
  fi
  return 0
}

# ---- scenes ---------------------------------------------------------------------------------------------------------------------------------------------------
declare -a SCENE_NAMES SCENE_NEEDS SCENE_STEPS
while IFS= read -r raw; do
  line="$(echo "$raw" | sed -e 's/^[[:space:]]*//' -e 's/[[:space:]]*$//')"
  case "$line" in ''|'#'*) continue ;; esac
  name="${line%% | *}"; rest="${line#* | }"; needs="${rest%% | *}"; steps="${rest#* | }"
  if [ -n "$ONLY" ] && ! [[ "$name" =~ $ONLY ]]; then continue; fi
  SCENE_NAMES+=("$name"); SCENE_NEEDS+=("$needs"); SCENE_STEPS+=("$steps")
done < "$HERE/scenes.txt"

pick() { # <text> <lang>
  local text="$1" lang="$2"
  if [[ "$text" == *=* ]]; then
    if [ "$lang" = "de" ]; then echo "${text#*=}" | sed 's/^ *//'; else echo "${text%%=*}" | sed 's/ *$//'; fi
  else
    echo "$text"
  fi
}

corpus() { ls "$REPO/testdata/write-corpus/$1/"*.docx | head -n 1; }

make_unsafe() { # an entry name that climbs out of the folder: the app refuses the package as not safe
  python3 - "$1" << 'PY'
import sys, zipfile
with zipfile.ZipFile(sys.argv[1], 'w') as z:
    z.writestr('[Content_Types].xml', '<x/>')
    z.writestr('../escape.xml', '<x/>')
PY
}

make_recovery() { # <settings folder> <docx>
  local folder="$1/recovery" id="0123456789abcdef0123456789abcdef" bytes written started
  mkdir -p "$folder"
  cp "$2" "$folder/$id.docx"
  bytes="$(wc -c < "$folder/$id.docx" | tr -d ' ')"
  written="$(date -u -d '3 minutes ago' +%Y-%m-%dT%H:%M:%SZ 2> /dev/null || date -u -v-3M +%Y-%m-%dT%H:%M:%SZ)"
  started="$(date -u -d '1 hour ago' +%Y-%m-%dT%H:%M:%SZ 2> /dev/null || date -u -v-1H +%Y-%m-%dT%H:%M:%SZ)"
  # The owner is a process id that no longer exists: the copy is not a live process's and is offered.
  printf '{"Id":"%s","Title":"Quarterly report.docx","OriginalPath":null,"Written":"%s","Bytes":%s,"OwnerProcessId":999999,"OwnerStarted":"%s"}' "$id" "$written" "$bytes" "$started" > "$folder/$id.json"
}

stop_app() {
  [ -n "$PID" ] || return 0
  if kill -0 "$PID" 2> /dev/null; then
    kill "$PID" 2> /dev/null
    for _ in 1 2 3 4 5 6 7 8; do kill -0 "$PID" 2> /dev/null || break; sleep 0.5; done
    # An unsaved question or a crash card keeps it open; it is our own process on a scratch copy, so end it.
    kill -0 "$PID" 2> /dev/null && kill -9 "$PID" 2> /dev/null
  fi
  wait "$PID" 2> /dev/null
  PID=""
}

run_scene() { # <index> <theme> <lang> <size>
  local i="$1" theme="$2" lang="$3" size="$4" name needs steps width height tag picdir
  name="${SCENE_NAMES[$i]}"; needs="${SCENE_NEEDS[$i]}"; steps="${SCENE_STEPS[$i]}"
  tag="$name $theme-$lang-$size"
  case ",$needs," in *,windows-only,*|*,crash,*) log "skip $name: Windows only"; return ;; esac
  if [ "$SYSTEM" = "Darwin" ]; then case ",$needs," in *,keytips,*) log "skip $name: macOS has no key tips"; return ;; esac; fi
  width="${size%x*}"; height="${size#*x}"
  RUN="$(mktemp -d "${TMPDIR:-/tmp}/raffica-live-XXXXXXXX")"
  mkdir -p "$RUN/s"
  # A fresh folder would offer to become the default app (a card over the scene) and look for an update on the network: both are off in a scene.
  echo '{"DefaultAppPrompt":"Never","UpdateCheck":false}' > "$RUN/s/write-settings.json"
  picdir="$OUT/$theme-$lang-$size"
  mkdir -p "$picdir"
  local -a args=(--settings-file "$RUN/s/settings.json" --lang "$lang" --theme "$theme")
  local doc=""
  case ",$needs," in
    *,doc:thesis,*) doc="$(corpus thesis)" ;;
    *,doc:revisions,*) doc="$(corpus generated-revisions)" ;;
    *,doc:comments,*) doc="$(corpus poi-comment)" ;;
    *,doc:rtl,*) doc="$(corpus generated-rtl)" ;;
    *,doc:unsafe,*) doc="$RUN/document.docx"; make_unsafe "$doc" ;;
  esac
  if [ -n "$doc" ] && [ "$doc" != "$RUN/document.docx" ]; then cp "$doc" "$RUN/document.docx"; doc="$RUN/document.docx"; fi
  [ -n "$doc" ] && args+=("$doc")
  case ",$needs," in *,recovery,*) make_recovery "$RUN/s" "$(corpus poi-60316)" ;; esac

  "$EXE" "${args[@]}" > "$RUN/app.log" 2>&1 &
  PID=$!
  local waited=0
  WID=""
  while [ $waited -lt 80 ]; do
    kill -0 "$PID" 2> /dev/null || { log "FAIL $tag: the app exited at start ($(tail -n 2 "$RUN/app.log" | tr '\n' ' '))"; PID=""; rm -rf "$RUN"; return; }
    WID="$(p_main_window)"
    [ -n "$WID" ] && break
    sleep 0.5; waited=$((waited + 1))
  done
  if [ -z "$WID" ]; then log "FAIL $tag: no window"; stop_app; rm -rf "$RUN"; return; fi
  local resized
  resized="$(p_resize "$width" "$height")" || log "FAIL $tag: the window could not be resized ($(echo "$resized" | tr '\n' ' ' | cut -c 1-200))"
  if [ -n "$doc" ]; then sleep 3; else sleep 2; fi
  p_focus

  local step verb arg text down ok=1
  local IFS_SAVE="$IFS"
  IFS=';' read -r -a parts <<< "$steps"
  IFS="$IFS_SAVE"
  for step in "${parts[@]}"; do
    step="$(echo "$step" | sed -e 's/^[[:space:]]*//' -e 's/[[:space:]]*$//')"
    [ -n "$step" ] || continue
    verb="${step%% *}"; arg=""; [ "$step" != "$verb" ] && arg="${step#* }"
    kill -0 "$PID" 2> /dev/null || { log "FAIL $tag: the app exited during the scene"; ok=0; break; }
    case "$verb" in
      wait) sleep "$(awk "BEGIN {print $arg / 1000}")" ;;
      key) p_focus; p_key "$arg"; sleep 0.5 ;;
      type) p_focus; p_type "$(pick "$arg" "$lang")"; sleep 0.4 ;;
      search|searchtype)
        p_focus
        text="$(pick "$arg" "$lang")"; down=0
        if [[ "$text" =~ ^(.*[^[:space:]])[[:space:]]*#([0-9]+)$ ]]; then text="${BASH_REMATCH[1]}"; down="${BASH_REMATCH[2]}"; fi
        p_search_open; sleep 0.5
        p_type "$text"; sleep 0.6
        if [ "$verb" = "search" ]; then
          for _ in $(seq 1 "$down"); do p_key Down; sleep 0.15; done
          # --search-shots: the list as it stands just before Return (which command is first, whether the popup is on screen)
          if [ $SEARCH_SHOTS -eq 1 ]; then shoot "$picdir/$name-results.png" || log "shot $tag: no picture of the results"; fi
          p_key Return; sleep 1.1
        fi ;;
      shot) shoot "$picdir/$name-$arg.png" || log "FAIL $tag: no picture '$arg' (NO WINDOW)" ;;
      *) log "FAIL $tag: unknown step '$step'"; ok=0; break ;;
    esac
  done

  if [ $ok -eq 1 ]; then
    sleep 0.5
    if shoot "$picdir/$name.png"; then log "shot $tag: ok"; else log "shot $tag: NO WINDOW"; fi
    case ",$needs," in
      *,card,*)
        if [ $ESC -eq 1 ] && kill -0 "$PID" 2> /dev/null; then
          p_focus; p_key Escape; sleep 0.9
          if kill -0 "$PID" 2> /dev/null; then
            if shoot "$picdir/$name-esc.png"; then log "shot $name-esc $theme-$lang-$size"; else log "shot $name-esc $theme-$lang-$size: NO WINDOW"; fi
          else
            log "FAIL $tag: the app exited on Esc"
          fi
        fi ;;
    esac
  fi
  stop_app
  rm -rf "$RUN"
}

trap 'stop_app; [ -n "${RUN:-}" ] && rm -rf "$RUN"' EXIT
p_prepare
log "live pass on $SYSTEM: ${#SCENE_NAMES[@]} scenes, themes $THEMES, languages $LANGS, sizes $SIZES"
IFS=',' read -r -a theme_list <<< "$THEMES"
IFS=',' read -r -a lang_list <<< "$LANGS"
IFS=',' read -r -a size_list <<< "$SIZES"
for theme in "${theme_list[@]}"; do
  for lang in "${lang_list[@]}"; do
    for size in "${size_list[@]}"; do
      for i in "${!SCENE_NAMES[@]}"; do
        run_scene "$i" "$theme" "$lang" "$size"
      done
    done
  done
done
PICTURES="$(find "$OUT" -name '*.png' | wc -l | tr -d ' ')"
log "live pass done: $PICTURES pictures, $FAILURES failures"
# Fail loudly (the workflow still uploads the pictures and this log): nothing was photographed, or a scene logged FAIL or NO WINDOW.
if [ "$PICTURES" -eq 0 ]; then log "FAIL: no picture was made"; exit 1; fi
if [ "$FAILURES" -gt 0 ]; then exit 1; fi
exit 0
