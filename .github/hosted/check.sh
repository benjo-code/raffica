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

say "== typing in a new workbook"
start one --lang en --theme light
k mod+n 1.2
for row in "Item 3" "Käse 4" "Öl 5"; do t "${row% *}"; k Tab; t "${row#* }"; k Return; done
t "Sum"; k Tab; t "=SUM(B1:B3)"; k Return 0.6
shot 01-typed
goto D1; k datekey; k Return
if [ "$SYSTEM" = Darwin ]; then k mod+semicolon; else k ctrl+shift+semicolon; fi; k Return
t "=B4"; k F4; k F4; k Return; t "x"; k Return; k Up; k F2; t "yz"; k Return; k Up; k Delete
shot 02-keys
goto D8; t "=SUM(1"; k Return 0.7; shot 03-refused; k Escape; k Escape
goto A1:B4; k mod+c 0.8; shot 04-copied
say "formats: $(targets)"
say "text: $(clip_text | od -An -c | tr -s ' ' | tr '\n' ' ')"
say "cells format: $(clip_bytes application/x-raffica-sheets-cells) source format: $(clip_bytes application/x-raffica-sheets-source)"
goto F1; k mod+v 0.8; shot 05-pasted
k mod+z 0.6; shot 06-undone
if [ "$SYSTEM" = Darwin ]; then k mod+shift+z 0.6; else k mod+y 0.6; fi; shot 07-redone
if [ "$SYSTEM" = Darwin ]; then
  for m in File Edit Data View; do say "menu $m: $(osascript -e "tell application \"System Events\" to tell (first process whose unix id is $PID) to get {name, enabled} of menu items of menu 1 of menu bar item \"$m\" of menu bar 1" 2>&1)"; done
  say "menu undo: $(osascript -e "tell application \"System Events\" to tell (first process whose unix id is $PID) to click menu item 1 of menu 1 of menu bar item \"Edit\" of menu bar 1" 2>&1)"; sleep 0.8; shot 08-menu-undo
  front; goto B1; t "77"; say "menu while an entry is open: $(osascript -e "tell application \"System Events\" to tell (first process whose unix id is $PID) to get enabled of menu items of menu 1 of menu bar item \"Edit\" of menu bar 1" 2>&1)"; k Escape
fi
k mod+s 2.5; shot 09-save-dialog
t "hosted-new"; k Return 2.5; shot 10-saved
FOUND="$(find "$HOME" "$REPO" /tmp "$OUT" -name 'hosted-new*' -not -path '*/Library/*' 2> /dev/null | head -n 3)"
say "saved: $(echo "$FOUND" | xargs -n1 basename 2> /dev/null | tr '\n' ' ')"
F1="$(echo "$FOUND" | head -n 1)"; [ -n "$F1" ] && { cp "$F1" "$WORK/new.xlsx"; say "cells: $(cells "$WORK/new.xlsx")"; }
k mod+s 0.8; shot 11-nothing-to-save
stop

say "== saving, the close question, the quit question"
cp "$B" "$WORK/edited.xlsx"; H0="$(hash "$WORK/edited.xlsx")"
start two --lang en --theme light "$WORK/edited.xlsx"
goto A2; t "5"; k Return 0.6; shot 12-edited
k mod+s 1.5; say "saved over the file: $H0 -> $(hash "$WORK/edited.xlsx"); cells: $(cells "$WORK/edited.xlsx" 12)"; shot 13-saved
goto A3; t "6"; k Return 0.6; H1="$(hash "$WORK/edited.xlsx")"
k mod+w 1; shot 14-close-question
k Escape 0.6; shot 15-close-cancelled
k mod+w 1; k Return 1.5; shot 16-close-saved; say "close with save: $H1 -> $(hash "$WORK/edited.xlsx"); cells: $(cells "$WORK/edited.xlsx" 12)"
stop
start two --lang en --theme light "$WORK/edited.xlsx"
goto A4; t "99"; k Return 0.6; H2="$(hash "$WORK/edited.xlsx")"
if [ "$SYSTEM" = Darwin ]; then k mod+q 1.2; else k alt+F4 1.2; fi; shot 17-quit-question; say "app: $(alive)"
k Escape 0.6; say "after cancel: $(alive)"
if [ "$SYSTEM" = Darwin ]; then k mod+q 1.2; else k alt+F4 1.2; fi
k Tab 0.3; shot 18-dont-save-focused; k Return 2; say "after don't save: $(alive), file $H2 -> $(hash "$WORK/edited.xlsx"), copies: $(ls "$OUT/settings/two/sheets-recovery" 2> /dev/null | wc -l | tr -d ' ')"
stop

say "== from one running Sheets to another"
cp "$B" "$WORK/target.xlsx"
start one --lang en --theme light "$WORK/new.xlsx"; FIRST=$PID
goto A1:B4; k mod+c 0.8
start three --lang en --theme light "$WORK/target.xlsx"
goto H1; k mod+v 1; shot 20-second-app; k mod+s 1.5; say "cells: $(cells "$WORK/target.xlsx" 60)"
kill -9 "$FIRST" 2> /dev/null; sleep 1; goto H10; k mod+v 1; shot 21-after-the-first-ended
clip_set '5\t7\n8\t=H1\n"a\tb"\t1,5'; goto H20; k mod+v 1; shot 22-text-from-outside
k mod+s 1.5; say "cells: $(cells "$WORK/target.xlsx" 80)"
stop

say "== a text file"
printf 'Name;Menge\nKäse;4\nÖl;5\n' > "$WORK/text.csv"
start four --lang de --theme dark "$WORK/text.csv"
goto B4; t "=SUM(B2:B3)"; k Return 0.8; shot 23-text-file-german-dark
k mod+s 2.5; shot 24-save-as-workbook; t "hosted-text"; k Return 2.5; shot 25-text-file-saved
F2="$(find "$HOME" "$REPO" /tmp "$OUT" -name 'hosted-text*' -not -path '*/Library/*' 2> /dev/null | head -n 1)"; say "saved: $(basename "$F2")"
[ -n "$F2" ] && { cp "$F2" "$WORK/from-text.xlsx"; say "cells: $(cells "$WORK/from-text.xlsx")"; }
stop

say "== killed and restored"
cp "$B" "$WORK/killed.xlsx"; H3="$(hash "$WORK/killed.xlsx")"
start five --lang en --theme light "$WORK/killed.xlsx"
goto A2; t "123"; k Return 0.6; sleep 36; say "copies: $(ls "$OUT/settings/five/sheets-recovery" 2> /dev/null | wc -l | tr -d ' ')"
stop
start five --lang en --theme light; sleep 2; shot 26-offer
k Return 2; shot 27-restored; say "file $H3 -> $(hash "$WORK/killed.xlsx")"
stop

if [ "$SYSTEM" = Linux ]; then
  say "== LibreOffice"
  soffice --version 2>&1 | cut -c1-40 | tee -a "$OUT/log.txt"
  mkdir -p "$OUT/lo"; for f in new edited target from-text; do [ -f "$WORK/$f.xlsx" ] && soffice --headless --convert-to csv --outdir "$OUT/lo" "$WORK/$f.xlsx" > /dev/null 2>&1; [ -f "$OUT/lo/$f.csv" ] && say "$f in LibreOffice: $(head -n 6 "$OUT/lo/$f.csv" | tr '\n' '|')"; done
  start one --lang en --theme light "$WORK/new.xlsx"; SHEETS=$PID
  goto A1:B4; k mod+c 0.8
  soffice --norestore --nologo --nofirststartwizard --calc > /dev/null 2>&1 &
  for _ in $(seq 1 60); do sleep 1; LO="$(xdotool search --onlyvisible --name 'LibreOffice Calc' 2> /dev/null | tail -n 1)"; [ -n "$LO" ] && break; done
  sleep 6; xdotool windowactivate --sync "$LO"; k Escape; k ctrl+v 2.5; shot 30-calc-paste
  k Return 2; shot 31-calc-pasted
  k ctrl+Home; k ctrl+a; k ctrl+c 1.5
  say "formats of Calc: $(targets)"; say "text of Calc: $(clip_text | od -An -c | tr -s ' ' | tr '\n' ' ')"
  PID=$SHEETS; front; goto F10; k mod+v 1.2; shot 32-from-calc
  stop; pkill -f soffice
fi
[ "$SYSTEM" = Darwin ] && rm -f "$OUT/input"
rm -rf "$OUT/settings"
say "done"
