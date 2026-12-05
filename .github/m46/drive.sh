#!/usr/bin/env bash
# Throwaway (branch ci/m46-look): drives the published Native AOT Write app with real input on hosted Linux (Xvfb) and macOS runners.
# Usage: drive.sh <RafficaWrite> <out dir> <ev binary (macOS)> <repo root>
set -u
EXE=$1; OUT=$2; EV=${3:-}; REPO=${4:-.}
mkdir -p "$OUT"
OS=$(uname)
WORK=$(mktemp -d)
PID=

K() { # K <key> [mods comma list: M=command/ctrl, S=shift, A=alt, C=control]
    local key=$1 mods=${2:-}
    if [ "$OS" = Linux ]; then
        local spec="" m k=$key
        IFS=, read -ra ms <<< "$mods"
        for m in "${ms[@]:-}"; do case $m in M) spec+="ctrl+";; S) spec+="shift+";; A) spec+="alt+";; C) spec+="ctrl+";; esac; done
        case $key in return) k=Return;; escape) k=Escape;; left) k=Left;; right) k=Right;; end) k=End;; home) k=Home;; tab) k=Tab;; down) k=Down;; up) k=Up;; menu) k=Menu;; f10) k=F10;; delete) k=BackSpace;; esac
        xdotool key --clearmodifiers "${spec}${k}"
    else
        local mm="" m
        IFS=, read -ra ms <<< "$mods"
        for m in "${ms[@]:-}"; do case $m in M) mm+="cmd,";; S) mm+="shift,";; A) mm+="alt,";; C) mm+="ctrl,";; esac; done
        "$EV" key "$key" "${mm%,}"
    fi
    sleep 0.6
}
T() { if [ "$OS" = Linux ]; then xdotool type --delay 45 -- "$1"; else "$EV" type "$1"; fi; sleep 0.6; }
SHOT() {
    sleep 0.8
    if [ "$OS" = Linux ]; then import -window root "$OUT/$1.png"; else screencapture -x "$OUT/$1.png"; fi
    echo "shot $1"
}
CLICK() { # CLICK x y [right]
    if [ "$OS" = Linux ]; then
        xdotool mousemove "$1" "$2"; sleep 0.3
        if [ "${3:-}" = right ]; then xdotool click 3; else xdotool click 1; fi
    else
        if [ "${3:-}" = right ]; then "$EV" rclick "$1" "$2"; else "$EV" click "$1" "$2"; fi
    fi
    sleep 0.9
}
CMD() { # CMD <text>: the command search, first hit
    if [ "$OS" = Linux ]; then K q A; else K k M,S; fi
    sleep 0.7
    T "$1"; sleep 1
    K return; sleep 1.2
}
REVIEWTAB() { if [ "$OS" = Linux ]; then K e A; sleep 0.8; fi; }

START() { # START <label> <lang> [file]
    local label=$1 lang=$2; shift 2
    mkdir -p "$WORK/$label"
    if [ "$OS" = Linux ]; then
        "$EXE" --settings-file "$WORK/$label/s.json" --lang "$lang" "$@" > "$OUT/app-$label.log" 2>&1 &
        PID=$!
        local wid=""
        for i in $(seq 1 60); do wid=$(xdotool search --pid $PID 2>/dev/null | tail -1); [ -n "$wid" ] && break; sleep 0.5; done
        sleep 4
        wid=$(xdotool search --pid $PID 2>/dev/null | tail -1)
        xdotool windowmove "$wid" 0 0 windowsize "$wid" 1500 960 windowfocus "$wid" 2>/dev/null || true
    else
        nohup "$EXE" --settings-file "$WORK/$label/s.json" --lang "$lang" "$@" > "$OUT/app-$label.log" 2>&1 &
        PID=$!
        sleep 8
        osascript -e "tell application \"System Events\" to set frontmost of (first process whose unix id is $PID) to true" || true
        osascript -e "tell application \"System Events\" to tell (first process whose unix id is $PID) to set position of window 1 to {10, 40}" -e "tell application \"System Events\" to tell (first process whose unix id is $PID) to set size of window 1 to {1300, 800}" || true
        sleep 1.5
    fi
    sleep 2
}
STOP() {
    kill -0 "$PID" 2>/dev/null && echo "process alive at stop ($1)" || echo "PROCESS NOT RUNNING at stop ($1)"
    kill "$PID" 2>/dev/null || true; sleep 2; kill -9 "$PID" 2>/dev/null || true
}

# the documents of the proofing sessions: a minimal DOCX with a language and misspelled words
MAKEDOC() { # MAKEDOC <file> <lang> <paragraph>...
    local f=$1 lang=$2; shift 2
    local d; d=$(mktemp -d)
    mkdir -p "$d/_rels" "$d/word/_rels"
    printf '%s' '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>' > "$d/[Content_Types].xml"
    printf '%s' '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>' > "$d/_rels/.rels"
    printf '%s' '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"/>' > "$d/word/_rels/document.xml.rels"
    local body="" p
    for p in "$@"; do body+="<w:p><w:r><w:rPr><w:lang w:val=\"$lang\"/></w:rPr><w:t xml:space=\"preserve\">$p</w:t></w:r></w:p>"; done
    printf '%s' "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>$body<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"720\" w:footer=\"720\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>" > "$d/word/document.xml"
    (cd "$d" && zip -q -r "$f" '[Content_Types].xml' _rels word)
}

if [ "$OS" = Linux ]; then
    Xvfb :99 -screen 0 1600x1000x24 > "$OUT/xvfb.log" 2>&1 &
    export DISPLAY=:99
    sleep 2
    openbox > "$OUT/openbox.log" 2>&1 &
    sleep 2
fi

DOCS=$WORK/docs; mkdir -p "$DOCS"
MAKEDOC "$DOCS/proof-en.docx" en-US "The wrold is round and I recieve the colour of the flower." "Teh quick brown fox jumpped over the lazy dog, and Berlin is fine."
MAKEDOC "$DOCS/proof-de.docx" de-DE "Die Hauptstat ist Berlin und das Hous ist gross." "Ein Tesst im Garten, aber das Haus ist schoen."
cp "$REPO/testdata/write-corpus/generated-revisions/generated-revisions.docx" "$DOCS/rev1.docx"
cp "$REPO/testdata/write-corpus/poi-58067/poi-58067.docx" "$DOCS/rev2.docx"

MACREV_EN=409; MACREV_DE=436; MACTAB_Y=91
. "$(dirname "$0")/session.sh"
session_revisions en rev1.docx
session_revisions de rev1.docx
session_revisions2 en rev2.docx
if [ "$OS" = Linux ]; then RC_X=283; RC_Y=323; TEH_X=215; TEH_Y=351; else RC_X=240; RC_Y=331; TEH_X=196; TEH_Y=355; fi
lang_words=8
session_proof en
if [ "$OS" = Linux ]; then RC_X=290; TEH_X=265; else RC_X=257; TEH_X=236; fi
session_proof de
echo finished
