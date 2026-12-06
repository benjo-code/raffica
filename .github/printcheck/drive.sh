#!/usr/bin/env bash
# THROWAWAY (milestone 4.7 print check): drives the published Native AOT Write app with real input and prints the thesis to a
# virtual CUPS queue. Lives only on the branch chore/printcheck-47-throwaway; the branch is deleted after the check.
# usage: drive.sh <app> <out dir> <queue> <spool dir> [ev tool (macOS)]
set -u
APP=$1; OUT=$2; QUEUE=$3; SPOOL=$4; EV=${5:-}
OS=$(uname)
mkdir -p "$OUT/settings" "$SPOOL"
DOC="$OUT/thesis.docx"
cp testdata/write-corpus/thesis/thesis.docx "$DOC"
MARK="$OUT/.mark"
DUPLEX=0
if lpoptions -p "$QUEUE" -l 2>/dev/null | grep -qi '^Duplex'; then DUPLEX=1; fi
echo "queue $QUEUE, duplex option: $DUPLEX"

xkey() { case "$1" in tab) echo Tab ;; end) echo End ;; home) echo Home ;; down) echo Down ;; return) echo Return ;; escape) echo Escape ;; *) echo "$1" ;; esac; }

K() { # K <key> [M][S]: M is Ctrl on Linux and Command on macOS
    local key=$1 mods=${2:-}
    if [ "$OS" = Linux ]; then
        local x=""
        case "$mods" in *M*) x="ctrl+" ;; esac
        case "$mods" in *S*) x="${x}shift+" ;; esac
        xdotool key --clearmodifiers "${x}$(xkey "$key")"
    else
        local f=""
        case "$mods" in *M*) f="cmd" ;; esac
        case "$mods" in *S*) f="${f:+$f,}shift" ;; esac
        "$EV" key "$key" "$f"
    fi
    sleep 0.35
}

T() {
    if [ "$OS" = Linux ]; then xdotool type --delay 60 "$1"; else "$EV" type "$1"; fi
    sleep 0.4
}

SHOT() { if [ "$OS" = Linux ]; then import -window root "$OUT/$1.png"; else screencapture -x "$OUT/$1.png"; fi; }

START() {
    "$APP" --settings-file "$OUT/settings/s.json" --lang en "$DOC" > "$OUT/app.log" 2>&1 &
    PID=$!
    sleep 25
    if [ "$OS" = Linux ]; then
        WID=$(xdotool search --onlyvisible --pid "$PID" | head -1)
        xdotool windowmove "$WID" 0 0 windowsize "$WID" 1300 900 windowactivate "$WID"
    else
        osascript -e "tell application \"System Events\" to tell (first process whose unix id is $PID)" \
            -e "set frontmost to true" -e "set position of window 1 to {0, 30}" -e "set size of window 1 to {1300, 900}" -e "end tell"
    fi
    sleep 5
    SHOT 00-open
}

CANCELCLICK() { # clicks the Cancel button of the job card (bottom right of the window, as on Windows: 57 px from the right, 67 px from the bottom)
    if [ "$OS" = Linux ]; then
        eval "$(xdotool getwindowgeometry --shell "$WID")"
        xdotool mousemove --window "$WID" $((WIDTH - 57)) $((HEIGHT - 67)) click 1
    else
        local g
        g=$(osascript -e "tell application \"System Events\" to tell (first process whose unix id is $PID) to get {position, size} of window 1" | tr -d ' ')
        IFS=, read -r x y w h <<< "$g"
        "$EV" click $((x + w - 57)) $((y + h - 67))
    fi
}

WAITPDF() { # WAITPDF <name>: waits for a new, finished file in the spool folder and copies it to <out>/<name>.pdf
    local name=$1 i f size last=-1
    for i in $(seq 1 120); do
        f=$(find "$SPOOL" -maxdepth 1 -type f -name '*.pdf' -newer "$MARK" 2>/dev/null | head -1)
        if [ -n "$f" ]; then
            size=$(wc -c < "$f")
            if [ "$size" -gt 0 ] && [ "$size" = "$last" ] && [ -z "$(lpstat -o "$QUEUE" 2>/dev/null)" ]; then
                cp "$f" "$OUT/$name.pdf"; echo "$name: $f ($size bytes)"; JOBATTRS "$name"; return 0
            fi
            last=$size
        fi
        sleep 1
    done
    echo "$name: no output"; lpstat -W completed -o "$QUEUE" | tail -3; return 1
}

JOBATTRS() { # JOBATTRS <name>: what CUPS holds for the newest job of the queue (copies, collation, orientation, pages)
    local id
    id=$(lpstat -W completed -o "$QUEUE" | awk '{print $1}' | sed 's/.*-//' | sort -n | tail -1)
    ipptool -tv -d job_id="$id" "ipp://localhost/printers/$QUEUE" .github/printcheck/getjob.test > "$OUT/$1-job.txt" 2>&1
    grep -E "^[[:space:]]+(copies|orientation-requested|multiple-document-handling|page-ranges|sides|document-format|job-state|job-impressions-completed|job-media-sheets-completed) " "$OUT/$1-job.txt" | sed -E "s/^[[:space:]]*/  $1 job $id: /"
}

PRINT() { # PRINT <name> <range> <copies> <collate: keep|off> <orientation: keep|landscape>
    local name=$1 range=$2 copies=$3 collate=$4 orientation=$5
    touch "$MARK"; sleep 1.2
    K p M; sleep 5
    SHOT "$name-1-card"
    K tab; K end          # pages: Range
    K tab; K a M; T "$range"
    K tab; K a M; T "$copies"
    if [ "$orientation" = landscape ]; then
        K tab; K tab      # collate, scaling
        [ "$DUPLEX" = 1 ] && K tab
        K tab; K down; sleep 0.8; K end; K return; sleep 0.6
        SHOT "$name-2-filled"
        K tab; K return   # the Print button
    elif [ "$collate" = off ]; then
        K tab; K space; sleep 0.4
        SHOT "$name-2-filled"
        K return          # Enter on a check box answers the card
    else
        SHOT "$name-2-filled"
        K return          # Enter in the copies field prints
    fi
    sleep 1.5
    SHOT "$name-3-after"
    WAITPDF "$name"
}

if [ "$OS" = Linux ]; then
    export DISPLAY=:99
    Xvfb :99 -screen 0 1400x1000x24 > /dev/null 2>&1 &
    sleep 2
    openbox > /dev/null 2>&1 &
    sleep 2
fi

START
PRINT a-range-1-6 "1-6" 1 keep keep
PRINT b-range-302-309 "302-309" 1 keep keep
PRINT c-copies-collated "1-2" 2 keep keep
PRINT d-copies-uncollated "1-2" 2 off keep
PRINT e-landscape-3-4 "3-4" 1 keep landscape

# Cancel: the whole document, Cancel on the job card shortly after Print.
touch "$MARK"; sleep 1.2
K p M; sleep 5
SHOT f-cancel-1-card
K tab; K home; sleep 0.3   # pages: All
K return
sleep 0.05
SHOT f-cancel-2-job
CANCELCLICK
sleep 0.2
SHOT f-cancel-3-after-click
sleep 15
SHOT f-cancel-4-later
echo "cancel: files newer than the mark:"; find "$SPOOL" -maxdepth 1 -type f -newer "$MARK" -exec ls -la {} \;
echo "cancel: completed jobs:"; lpstat -W completed -o "$QUEUE" | tail -5
echo "cancel: active jobs:"; lpstat -o "$QUEUE"

# Control: the same PDF sent with lp and the same options, to tell what the queue does with copies from what Write sends.
for mdh in separate-documents-collated-copies separate-documents-uncollated-copies; do
    touch "$MARK"; sleep 1.2
    lp -d "$QUEUE" -n 2 -o multiple-document-handling=$mdh "$OUT/a-range-1-6.pdf" -P 1-2 > /dev/null
    WAITPDF "h-control-lp-$mdh"
done

kill "$PID" 2> /dev/null
sleep 2
cp "$OUT/app.log" "$OUT/app-log.txt" 2> /dev/null || true
