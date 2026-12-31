#!/usr/bin/env bash
# A temporary check of editing in Raffica Sheets on a hosted machine: real keys, the clipboard, saving, the questions. Every text in it is made up here.
set -uo pipefail
EXE="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"
mkdir -p "$2"; OUT="$(cd "$2" && pwd)"
HERE="$(cd "$(dirname "$0")" && pwd)"; REPO="$(cd "$HERE/../.." && pwd)"
SYSTEM="$(uname -s)"; WORK="$OUT/files"; mkdir -p "$WORK"
export LC_ALL="${LC_ALL:-en_US.UTF-8}"; [ "$SYSTEM" = Linux ] && export LC_ALL=C.UTF-8
PID=""; WID=""
say() { echo "$(date +%H:%M:%S) $*" | tee -a "$OUT/log.txt"; }

if [ "$SYSTEM" = Linux ]; then
  openbox > /dev/null 2>&1 & sleep 1
  windows() { local id i; for id in $(xdotool search --onlyvisible --pid "$PID" 2> /dev/null); do i="$(xwininfo -id "$id")"; echo "$i" | awk '/Absolute upper-left X:/{x=$4}/Absolute upper-left Y:/{y=$4}/Width:/{w=$2}/Height:/{h=$2}END{if(w>=40&&h>=20)print x,y,w,h}'; done; }
  front() { local id; id="$(xdotool search --onlyvisible --pid "$PID" 2> /dev/null | head -n 1)"; WID="$id"; xdotool windowactivate --sync "$id" 2> /dev/null; xdotool windowfocus "$id" 2> /dev/null; }
  place() { front; xdotool windowsize "$WID" 1280 860 windowmove "$WID" 20 20; }
  k() { local s="$1"; s="${s//mod+/ctrl+}"; s="${s//datekey/ctrl+semicolon}"; xdotool key --clearmodifiers "$s"; sleep "${2:-0.35}"; }
  t() { xdotool type --delay 40 -- "$1"; sleep 0.25; }
  click() { xdotool mousemove "$1" "$2"; sleep 0.1; xdotool click 1; sleep 0.35; }
  snap() { import -window root "$1"; }
  targets() { timeout 10 xclip -o -selection clipboard -t TARGETS 2>&1 | tr '\n' ' '; }
  clip_text() { timeout 10 xclip -o -selection clipboard 2>&1; }
  clip_set() { printf "$1" | xclip -i -selection clipboard; }
  clip_bytes() { timeout 10 xclip -o -selection clipboard -t "$1" 2> /dev/null | wc -c; }
else
  swiftc -O "$HERE/input.swift" -o "$OUT/input" 2> "$OUT/swiftc.log" || { cat "$OUT/swiftc.log"; exit 2; }
  I="$OUT/input"
  windows() { "$I" windows "$PID"; }
  front() { "$I" activate "$PID"; sleep 0.4; }
  place() { osascript -e "tell application \"System Events\" to tell (first process whose unix id is $PID) to tell window 1 to set {position, size} to {{20, 40}, {1280, 860}}" 2>&1; front; }
  k() { local s="$1" key mods=(); s="${s//datekey/ctrl+semicolon}"; while [[ "$s" == *+* ]]; do case "${s%%+*}" in mod) mods+=(cmd) ;; *) mods+=("${s%%+*}") ;; esac; s="${s#*+}"; done; "$I" key "$s" ${mods[@]+"${mods[@]}"}; sleep "${2:-0.35}"; }
  t() { "$I" type "$1"; sleep 0.25; }
  click() { "$I" click "$1" "$2"; sleep 0.35; }
  snap() { screencapture -x "$1"; }
  targets() { "$I" types | tr '\n' ';'; }
  clip_text() { pbpaste; }
  clip_set() { printf "$1" | pbcopy; }
  clip_bytes() { "$I" types | awk -v n="$1" '$1==n{print $2}'; }
fi
shot() { sleep 0.3; snap "$OUT/$1.png"; say "shot $1: $(windows | tr '\n' ';')"; }
start() { # <settings name> args...
  local s="$OUT/settings/$1"; shift; mkdir -p "$s"
  "$EXE" --settings-file "$s/settings.json" "$@" > "$OUT/app.log" 2>&1 & PID=$!
  for _ in $(seq 1 60); do sleep 0.5; [ -n "$(windows)" ] && break; done
  sleep 1; place > /dev/null; sleep 1.5; front
}
stop() { kill -9 "$PID" 2> /dev/null; wait "$PID" 2> /dev/null; }
goto() { k F5 0.5; t "$1"; k Return 0.4; }
hash() { (sha256sum "$1" 2> /dev/null || shasum -a 256 "$1") | cut -c1-12; }
cells() { python3 "$HERE/cells.py" "$1" "${2:-40}"; }
alive() { kill -0 "$PID" 2> /dev/null && echo running || echo ended; }
B="$REPO/testdata/sheets-corpus/generated-formulas/generated-formulas.xlsx"

make() { python3 - "$B" "$1" "$2" <<'PY'
import sys, zipfile
source, target, kind = sys.argv[1:]
with zipfile.ZipFile(source) as z, zipfile.ZipFile(target, 'w', zipfile.ZIP_DEFLATED) as o:
    for n in z.namelist():
        data = z.read(n)
        if n == '[Content_Types].xml':
            data = data.replace(b'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml', kind.encode())
        o.writestr(n, data)
PY
}
saveas() { if [ "$SYSTEM" = Darwin ]; then k mod+shift+s "$1"; else k ctrl+shift+s "$1"; fi; }
quit() { if [ "$SYSTEM" = Darwin ]; then k mod+q 1.5; else k alt+F4 1.5; fi; }

say "== cells inside one Sheets and between two"
start one --lang en --theme light
k mod+n 1.2
t "Item gqy"; k Tab; t "3"; k Return; t "Sum"; k Tab; t "=B1*2"; k Return 0.6
goto A4; t "Item gqy 123"; shot 40-entry-letters; k Return
goto B2; k F2; shot 41-entry-formula; k Escape
goto A1:B2; k mod+c 0.8; goto F1; k mod+v 0.8
k mod+s 2.5; t "pair-one"; k Return 2.5
P1="$(find "$HOME" "$REPO" /tmp "$OUT" -name 'pair-one*' -not -path '*/Library/*' 2> /dev/null | head -n 1)"; cp "$P1" "$WORK/pair-one.xlsx"; say "inside one: $(cells "$WORK/pair-one.xlsx")"
goto A1:B2; k mod+c 0.8; say "formats: $(targets)"; FIRST=$PID
start two --lang en --theme light "$WORK/pair-one.xlsx"
goto H1; k mod+v 1; shot 42-between-two; k mod+s 1.5; say "between two: $(cells "$WORK/pair-one.xlsx")"
SECOND=$PID; PID=$FIRST; front; quit; say "the first: $(alive)"; PID=$SECOND; front
goto J1; k mod+v 1; shot 43-after-a-normal-end; k mod+s 1.5; say "after a normal end: $(cells "$WORK/pair-one.xlsx")"
stop

say "== a name without extension that is there already"
cp "$B" "$WORK/exists.xlsx"; cp "$B" "$WORK/other.xlsx"; H="$(hash "$WORK/exists.xlsx")"
start three --lang en --theme light "$WORK/other.xlsx"
goto A2; t "5"; k Return 0.6
saveas 2.5; t "exists"; shot 44-name-typed; k Return 2; shot 45-name-that-exists; say "without extension: $H -> $(hash "$WORK/exists.xlsx")"
k Escape 1; k Escape 1; shot 46-afterwards
goto A3; t "6"; k Return 0.6; H="$(hash "$WORK/exists.xlsx")"
saveas 2.5; if [ "$SYSTEM" = Linux ]; then k ctrl+a; fi; t "exists.xlsx"; k Return 2; shot 47-with-extension; say "with extension: $H -> $(hash "$WORK/exists.xlsx")"
k Escape 1; k Escape 1
stop

say "== templates and add-ins"
make "$WORK/tem.xltx" application/vnd.openxmlformats-officedocument.spreadsheetml.template.main+xml
make "$WORK/add.xlam" application/vnd.ms-excel.addin.macroEnabled.main+xml
for f in tem.xltx add.xlam; do
  start "k-$f" --lang en --theme light "$WORK/$f"
  goto A2; t "5"; k Return 0.6; saveas 2.5; shot "50-$f"; t "saved-${f%.*}"; k Return 2.5; shot "51-$f"
  say "$f: $(find "$HOME" "$REPO" /tmp "$OUT" -name "saved-${f%.*}*" -not -path '*/Library/*' 2> /dev/null | xargs -n1 basename | tr '\n' ' ')"
  for g in $(find "$HOME" "$REPO" /tmp "$OUT" -name "saved-${f%.*}*" -not -path '*/Library/*' 2> /dev/null | head -n 1); do cp "$g" "$WORK/"; done
  stop
done

say "== what is not up to date, calculation by hand"
cp "$REPO/testdata/sheets-corpus/generated-unsupported/generated-unsupported.xlsx" "$WORK/unsupported.xlsx"
start six --lang en --theme light "$WORK/unsupported.xlsx"
shot 60-unsupported-open; goto A2; t "5"; k Return 1.5; shot 61-not-up-to-date
goto A2:H12; k mod+c 1; say "text with old results: $(clip_text | wc -c | tr -d ' ') bytes"; shot 62-copied-old
k F9 1.5; shot 63-f9
stop

if [ "$SYSTEM" = Linux ]; then
  say "== the mouse"
  start seven --lang en --theme light; k mod+n 1.2; t "1"; k Return; t "3"; k Return; goto A1:A2
  xdotool mousemove 144 281; sleep 0.3; xdotool mousedown 1; for y in 300 320 340 360 380 400; do xdotool mousemove 120 $y; sleep 0.1; done; shot 70-filling; xdotool mouseup 1; sleep 0.8; shot 71-filled
  stop
  say "== 150 percent, high contrast"
  export AVALONIA_GLOBAL_SCALE_FACTOR=1.5
  start eight --lang en --theme light "$WORK/exists.xlsx"; goto B2:C4; k mod+c 0.6; goto E8; t "=SUM(A2:A4)"; shot 72-150-entry; k Return 1; goto B2:C4; k mod+c 0.6; shot 73-150-copied; stop
  start nine --lang de --theme dark "$WORK/unsupported.xlsx"; goto A2; t "7"; k Return 1.5; shot 74-150-dark; stop
  unset AVALONIA_GLOBAL_SCALE_FACTOR
fi
start ten --lang en --theme light --high-contrast "$WORK/unsupported.xlsx"; goto A3; t "7"; k Return 1.5; goto A2:B5; k mod+c 0.6; shot 75-high-contrast; stop
[ "$SYSTEM" = Darwin ] && rm -f "$OUT/input"
rm -rf "$OUT/settings"
say "done"
