#!/usr/bin/env bash
# Throwaway (milestone 1.3.4, Task 8): pictures of Start and the document window of Raffica Write and Raffica PDF and of the gallery's frame on a hosted runner.
# Never merged. Built on tools/live/live-pass.sh (same platform layer).
#   tools/screens/screens.sh --bin <folder with write/ pdf/ gallery/> --out <folder> --scale <1|1.25|1.5|2> [--themes light,dark] [--langs en,de]
set -uo pipefail

BIN=""; OUT=""; SCALE="1"; THEMES="light,dark"; LANGS="en,de"
while [ $# -gt 0 ]; do
  case "$1" in
    --bin) BIN="$2"; shift 2 ;;
    --out) OUT="$2"; shift 2 ;;
    --scale) SCALE="$2"; shift 2 ;;
    --themes) THEMES="$2"; shift 2 ;;
    --langs) LANGS="$2"; shift 2 ;;
    *) echo "unknown argument $1" >&2; exit 2 ;;
  esac
done
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO="$(cd "$HERE/../.." && pwd)"
BIN="$(cd "$BIN" && pwd)"
mkdir -p "$OUT"; OUT="$(cd "$OUT" && pwd)"
LOG="$OUT/screens.log"
SYSTEM="$(uname -s)"
log() { echo "$(date +%H:%M:%S) $*" | tee -a "$LOG"; }

PID=""; WID=""; RUN=""
WX=0; WY=0 # the window's top left on the screen (points on macOS, pixels on Linux)

if [ "$SYSTEM" = "Linux" ]; then
  export LC_ALL=C.UTF-8
  export AVALONIA_GLOBAL_SCALE_FACTOR="$SCALE"
  if ! pgrep -x openbox > /dev/null; then openbox > "$OUT/openbox.log" 2>&1 & sleep 1; fi
  p_windows() {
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
  p_resize() { xdotool windowsize "$WID" "$1" "$2" windowmove "$WID" 20 20 2>&1; }
  p_focus() { xdotool windowfocus "$WID" 2> /dev/null; xdotool windowactivate "$WID" 2> /dev/null; return 0; }
  p_key() {
    case "$1" in
      alt) xdotool key Alt_L ;;
      mod+?) xdotool key "ctrl+${1#mod+}" ;;
      shift+F10) xdotool key shift+F10 ;;
      *) xdotool key "$1" ;;
    esac
  }
  p_type() { xdotool type --delay 60 -- "$1"; }
  p_click() { # window-relative logical point
    local x y
    x="$(awk "BEGIN {printf \"%d\", $WX + $1 * $SCALE}")"; y="$(awk "BEGIN {printf \"%d\", $WY + $2 * $SCALE}")"
    if [ "${3:-}" = "right" ]; then xdotool mousemove "$x" "$y" click 3; else xdotool mousemove "$x" "$y" click 1; fi
  }
  p_capture() { import -window root -crop "$4x$5+$2+$3" +repage "$1"; }
  p_origin() { local r; r="$(p_windows | head -n 1)"; WX="${r%% *}"; r="${r#* }"; WY="${r%% *}"; }
  p_prepare() { return 0; }
else
  HELPER="$OUT/mac-input"
  p_prepare() {
    swiftc -O "$HERE/mac-input.swift" -o "$HELPER" 2> "$OUT/swiftc.log" || { echo "the helper did not compile" >&2; cat "$OUT/swiftc.log" >&2; exit 2; }
  }
  p_windows() { "$HELPER" windows "$PID"; }
  p_main_window() { "$HELPER" windows "$PID" | head -n 1 | tr ' ' ','; }
  p_resize() {
    osascript -e "tell application \"System Events\" to tell (first process whose unix id is $PID) to tell window 1 to set {position, size} to {{20, 40}, {$1, $2}}" 2>&1
  }
  p_focus() { "$HELPER" activate "$PID"; sleep 0.3; }
  p_key() {
    case "$1" in
      alt) return 0 ;;
      mod+?) "$HELPER" key "${1#mod+}" cmd ;;
      shift+F10) "$HELPER" key F10 shift ;;
      *) "$HELPER" key "$1" ;;
    esac
  }
  p_type() { "$HELPER" type "$1"; }
  p_click() { "$HELPER" click "$((WX + $1))" "$((WY + $2))" ${3:-}; }
  p_capture() { screencapture -x -R "$2,$3,$4,$5" "$1"; }
  p_origin() { local r; r="$(p_windows | head -n 1)"; WX="${r%% *}"; r="${r#* }"; WY="${r%% *}"; }
fi

shoot() {
  local png="$1" rects left top right bottom x y w h
  rects="$(p_windows)"
  echo "$(date +%H:%M:%S) $(basename "$png"): $(echo "$rects" | tr '\n' ';')" >> "$OUT/windows.log"
  [ -n "$rects" ] || return 1
  left=999999; top=999999; right=0; bottom=0
  while read -r x y w h; do
    [ -n "${w:-}" ] || continue
    [ "$x" -lt "$left" ] && left="$x"; [ "$y" -lt "$top" ] && top="$y"
    [ $((x + w)) -gt "$right" ] && right=$((x + w)); [ $((y + h)) -gt "$bottom" ] && bottom=$((y + h))
  done <<< "$rects"
  [ "$left" -lt 0 ] && left=0; [ "$top" -lt 0 ] && top=0
  p_capture "$png" "$left" "$top" $((right - left)) $((bottom - top)) || return 1
  [ -s "$png" ]
}

stop_app() {
  [ -n "$PID" ] || return 0
  if kill -0 "$PID" 2> /dev/null; then
    kill "$PID" 2> /dev/null
    for _ in 1 2 3 4 5 6; do kill -0 "$PID" 2> /dev/null || break; sleep 0.5; done
    kill -0 "$PID" 2> /dev/null && kill -9 "$PID" 2> /dev/null
  fi
  wait "$PID" 2> /dev/null; PID=""
}

# ---- the recent files: copies of corpus files under ~/Documents (a known place) and one outside -----------------------------------------------------------------
LOOK="$HOME/Documents/Raffica look"
OUTSIDE="${TMPDIR:-/tmp}/raffica-elsewhere"
seed_files() {
  mkdir -p "$LOOK/Garden" "$LOOK/Thesis 2026/Chapters" "$LOOK/Invoices" "$OUTSIDE"
  local d="$REPO/testdata/write-corpus" p="$REPO/testdata/pdfs"
  cp "$d/thesis/thesis.docx" "$LOOK/Thesis 2026/Thesis draft.docx"
  cp "$d/poi-60316/"*.docx "$LOOK/Thesis 2026/Chapters/Chapter 3 - Methods and the long discussion of every result we found.docx"
  cp "$d/poi-comment/"*.docx "$LOOK/Garden/Garden plan.docx"
  cp "$d/poi-test-document/"*.docx "$LOOK/Quarterly report.docx"
  cp "$d/generated-revisions/"*.docx "$LOOK/Invoices/Letter to the landlord.docx"
  cp "$d/poi-60329/"*.docx "$OUTSIDE/Meeting notes.docx"
  cp "$p/hello_world.pdf" "$LOOK/Invoices/Invoice 2026-11.pdf"
  cp "$p/outline.pdf" "$LOOK/Thesis 2026/Reading list.pdf"
  cp "$p/forms-basic.pdf" "$LOOK/Garden/Allotment application form.pdf"
  cp "$p/annotations.pdf" "$LOOK/Quarterly figures with comments and a name long enough to be trimmed.pdf"
  cp "$p/image-rgb.pdf" "$OUTSIDE/Scan.pdf"
  cp "$p/print-mixed.pdf" "$LOOK/Invoices/Invoice 2026-10.pdf"
}
iso() { # <hours ago>
  date -u -d "$1 hours ago" +%Y-%m-%dT%H:%M:%S+00:00 2> /dev/null || date -u -v-"$1"H +%Y-%m-%dT%H:%M:%S+00:00
}
entry() { # <path> <hours ago> <pinned>
  printf '{"Path":"%s","LastOpened":"%s","View":null,"pinned":%s}' "$1" "$(iso "$2")" "$3"
}
recent_json() { # <app>
  local items
  if [ "$1" = "write" ]; then
    items="$(entry "$LOOK/Thesis 2026/Thesis draft.docx" 30 true),$(entry "$LOOK/Garden/Garden plan.docx" 900 true),$(entry "$LOOK/Quarterly report.docx" 1 false),$(entry "$LOOK/Thesis 2026/Chapters/Chapter 3 - Methods and the long discussion of every result we found.docx" 2 false),$(entry "$LOOK/Invoices/Letter to the landlord.docx" 200 false),$(entry "$OUTSIDE/Meeting notes.docx" 3000 false),$(entry "$LOOK/Garden/Garden plan old.docx" 9000 false)"
  else
    items="$(entry "$LOOK/Invoices/Invoice 2026-11.pdf" 40 true),$(entry "$LOOK/Thesis 2026/Reading list.pdf" 1 false),$(entry "$LOOK/Garden/Allotment application form.pdf" 2 false),$(entry "$LOOK/Quarterly figures with comments and a name long enough to be trimmed.pdf" 300 true),$(entry "$OUTSIDE/Scan.pdf" 2500 false),$(entry "$LOOK/Invoices/Invoice 2026-10.pdf" 9500 false)"
  fi
  printf '{"Version":1,"Items":[%s]}' "$items"
}

# ---- scenes ---------------------------------------------------------------------------------------------------------------------------------------------------------
# <app> <scene> <recents 0|1> <document arg or ""> <steps>
run_scene() {
  local app="$1" scene="$2" recents="$3" doc="$4" steps="$5" theme="$6" lang="$7" w="$8" h="$9"
  local tag="$app/$scene $theme-$lang x$SCALE" exe picdir
  RUN="$(mktemp -d "${TMPDIR:-/tmp}/raffica-shot-XXXXXXXX")"; mkdir -p "$RUN/s"
  picdir="$OUT/$app/$theme-$lang"; mkdir -p "$picdir"
  local -a args=(--settings-file "$RUN/s/settings.json" --lang "$lang" --theme "$theme")
  case "$app" in
    write) exe="$BIN/write/RafficaWrite"; echo '{"DefaultAppPrompt":"Never","UpdateCheck":false,"Spelling":false}' > "$RUN/s/write-settings.json"
           [ "$recents" = 1 ] && recent_json write > "$RUN/s/write-recent.json" ;;
    pdf) exe="$BIN/pdf/RafficaPdf"; echo '{"DefaultAppPrompt":"Never","UpdateCheck":false}' > "$RUN/s/pdf-settings.json"
         [ "$recents" = 1 ] && recent_json pdf > "$RUN/s/recent.json" ;;
    gallery) exe="$BIN/gallery/RafficaGallery"; args=(--lang "$lang" --theme "$theme") ;;
  esac
  case "$doc" in
    "") ;;
    --*) args+=($doc) ;;
    *) cp "$doc" "$RUN/doc.${doc##*.}"; args+=("$RUN/doc.${doc##*.}") ;;
  esac
  "$exe" "${args[@]}" > "$RUN/app.log" 2>&1 &
  PID=$!
  local waited=0; WID=""
  while [ $waited -lt 60 ]; do
    kill -0 "$PID" 2> /dev/null || { log "FAIL $tag: exited at start: $(tail -n 3 "$RUN/app.log" | tr '\n' ' ')"; PID=""; rm -rf "$RUN"; return; }
    WID="$(p_main_window)"; [ -n "$WID" ] && break
    sleep 0.5; waited=$((waited + 1))
  done
  [ -n "$WID" ] || { log "FAIL $tag: no window"; stop_app; rm -rf "$RUN"; return; }
  p_resize "$w" "$h" > /dev/null
  if [ -n "$doc" ]; then sleep 3.5; else sleep 2.5; fi
  p_focus; p_origin
  local step verb arg
  IFS=';' read -r -a parts <<< "$steps"
  for step in ${parts[@]+"${parts[@]}"}; do
    step="$(echo "$step" | sed -e 's/^ *//' -e 's/ *$//')"; [ -n "$step" ] || continue
    verb="${step%% *}"; arg=""; [ "$step" != "$verb" ] && arg="${step#* }"
    case "$verb" in
      wait) sleep "$(awk "BEGIN {print $arg / 1000}")" ;;
      key) p_focus; p_key "$arg"; sleep 0.6 ;;
      type) p_focus; p_type "$arg"; sleep 0.6 ;;
      click) p_focus; p_click ${arg}; sleep 0.8 ;;
      rclick) p_focus; p_click ${arg} right; sleep 0.8 ;;
      search) p_focus; if [ "$SYSTEM" = "Linux" ]; then xdotool key alt+q; else "$HELPER" key k cmd shift; fi; sleep 0.6; p_type "$arg"; sleep 0.7; p_key Return; sleep 1.2 ;;
      shot) shoot "$picdir/$scene-$arg-x$SCALE.png" || log "FAIL $tag: no picture $arg" ;;
    esac
  done
  sleep 0.4
  if shoot "$picdir/$scene-x$SCALE.png"; then log "ok $tag"; else log "FAIL $tag: no picture"; fi
  stop_app; rm -rf "$RUN"
}

trap 'stop_app' EXIT
p_prepare
seed_files
THESIS="$REPO/testdata/write-corpus/thesis/thesis.docx"
PDFDOC="$REPO/testdata/pdfs/outline.pdf"
if [ "$SYSTEM" = "Darwin" ]; then
  read -r SW SH SBS <<< "$("$HELPER" screen)"; log "screen $SW x $SH points, backing scale $SBS"
  W=$(( SW - 40 < 1280 ? SW - 40 : 1280 )); H=$(( SH - 80 < 860 ? SH - 80 : 860 ))
  SPINE_X=$((80 + 46))
else
  W="$(awk "BEGIN {printf \"%d\", 1280 * $SCALE}")"; H="$(awk "BEGIN {printf \"%d\", 860 * $SCALE}")"
  SPINE_X=46
fi
log "screens on $SYSTEM scale $SCALE: window ${W}x${H}"
# The steps that reach the filter: Write starts on the Blank tile (one Tab to the filter), PDF on Open (Open, the nav list, the filter).
IFS=',' read -r -a theme_list <<< "$THEMES"
IFS=',' read -r -a lang_list <<< "$LANGS"
for theme in "${theme_list[@]}"; do
  for lang in "${lang_list[@]}"; do
    LW="$W"; [ "$SYSTEM" = "Linux" ] && LW=1280
    FX=$((LW - 180))
    run_scene write start-empty 0 "" "" "$theme" "$lang" "$W" "$H"
    run_scene write start-recents 1 "" "" "$theme" "$lang" "$W" "$H"
    run_scene write start-filter 1 "" "click $FX 377; type gar" "$theme" "$lang" "$W" "$H"
    run_scene write start-more 1 "" "click $FX 377; key Down; key shift+F10; wait 500" "$theme" "$lang" "$W" "$H"
    run_scene write start-rclick 1 "" "rclick 500 514; wait 500" "$theme" "$lang" "$W" "$H"
    run_scene write start-narrow 1 "" "" "$theme" "$lang" "$((W * 800 / 1280))" "$H"
    run_scene write blank 0 "" "key mod+n; wait 1500" "$theme" "$lang" "$W" "$H"
    run_scene write doc 1 "$THESIS" "" "$theme" "$lang" "$W" "$H"
    run_scene write doc-outline 0 "$THESIS" "search Outline" "$theme" "$lang" "$W" "$H"
    run_scene write doc-start 1 "$THESIS" "click $SPINE_X 18; wait 800" "$theme" "$lang" "$W" "$H"
    run_scene pdf start-empty 0 "" "" "$theme" "$lang" "$W" "$H"
    run_scene pdf start-recents 1 "" "" "$theme" "$lang" "$W" "$H"
    run_scene pdf start-filter 1 "" "click $FX 84; type gar" "$theme" "$lang" "$W" "$H"
    run_scene pdf start-more 1 "" "click $FX 84; key Down; key shift+F10; wait 500" "$theme" "$lang" "$W" "$H"
    run_scene pdf doc 1 "$PDFDOC" "" "$theme" "$lang" "$W" "$H"
    run_scene pdf doc-start 1 "$PDFDOC" "click $SPINE_X 18; wait 800" "$theme" "$lang" "$W" "$H"
    run_scene gallery frame 0 "--view frame" "" "$theme" "$lang" "$W" "$H"
    run_scene gallery section-frame 0 "--section frame" "" "$theme" "$lang" "$W" "$H"
    if [ "$SYSTEM" = "Darwin" ]; then
      run_scene write f6 0 "$THESIS" "key F6; shot f6-1; key F6; shot f6-2; key F6; shot f6-3; key F6; shot f6-4; key F6; shot f6-5" "$theme" "$lang" "$W" "$H"
    fi
  done
done
log "done: $(find "$OUT" -name '*.png' | wc -l | tr -d ' ') pictures, $(grep -c FAIL "$LOG") failures"
