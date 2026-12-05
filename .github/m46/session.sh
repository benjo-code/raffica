# Sourced by drive.sh. Throwaway.
# Linux: window at 0,0 (content from 9,9). macOS: set by START.
L() { if [ "$lang" = en ]; then echo "$1"; else echo "$2"; fi; }
REVTAB() { # click the Review tab (the key tip route is tried apart)
    if [ "$OS" = Linux ]; then if [ "$lang" = en ]; then CLICK 408 60; else CLICK 435 60; fi
    else if [ "$lang" = en ]; then CLICK "$MACREV_EN" "$MACTAB_Y"; else CLICK "$MACREV_DE" "$MACTAB_Y"; fi; fi
    sleep 0.8
}
session_revisions() { # <lang> <file>
    lang=$1; local f=$DOCS/$2 p=rev-$1
    START "$p" "$lang" "$f"
    SHOT "$p-01-open"
    REVTAB; SHOT "$p-02-review-tab"
    MENU "$(L Review Überprüfen)"; SHOT "$p-02b-review-menu"; K escape
    CMD "$(L 'Changes pane' 'Änderungsbereich')"
    SHOT "$p-03-pane"
    CMD "$(L 'Next change' 'Nächste Änderung')"
    SHOT "$p-04-next"
    CMD "$(L 'Accept' 'Annehmen')"
    SHOT "$p-05-accept"
    CMD "$(L 'Next change' 'Nächste Änderung')"; CMD "$(L 'Reject' 'Ablehnen')"
    SHOT "$p-06-reject"
    CMD "$(L 'Show markup' 'Markierungen anzeigen')"
    SHOT "$p-07-markup-off"
    CMD "$(L 'Show markup' 'Markierungen anzeigen')"
    SHOT "$p-08-markup-on"
    CMD "$(L 'Accept all' 'Alle annehmen')"
    SHOT "$p-09-accept-all"
    K z M; sleep 1
    SHOT "$p-10-undo"
    CMD "$(L 'Reject all' 'Alle ablehnen')"
    SHOT "$p-11-reject-all"
    STOP "$p"
}
session_revisions2() { # <lang> <file>
    lang=$1; local f=$DOCS/$2 p=rev2-$1
    START "$p" "$lang" "$f"
    SHOT "$p-01-open"
    CMD "Changes pane"
    SHOT "$p-02-pane"
    STOP "$p"
}
session_proof() { # <lang>
    lang=$1; local p=proof-$1
    START "$p" "$lang" "$DOCS/proof-$lang.docx"
    sleep 2
    SHOT "$p-01-open"
    REVTAB; SHOT "$p-02-review-tab"
    if [ "$lang" = en ]; then
        # the key tip route: Alt alone, then the letter
        if [ "$OS" = Linux ]; then
            xdotool key alt; sleep 1; SHOT "$p-02b-alt-tap"
            xdotool key e; sleep 1; SHOT "$p-02c-alt-then-e"
            K escape
        fi
    fi
    if [ "$lang" = en ]; then
        # the squiggle next to the caret: at the start, inside, at the end and away from the word "wrold"
        CLICK "$RC_X" "$RC_Y"; DOCSTART; WR
        SHOT "$p-02e-caret-at-word-start"
        K right; K right; SHOT "$p-02f-caret-inside-word"
        K right; K right; K right; SHOT "$p-02g-caret-at-word-end"
        WR; WR; SHOT "$p-02h-caret-away"
        DOCSTART
    fi
    CLICK "$TEH_X" "$TEH_Y" right; sleep 1.5
    SHOT "$p-02d-rightclick-line2"
    K escape
    CLICK "$RC_X" "$RC_Y" right; sleep 1.2
    SHOT "$p-03-rightclick"
    K escape
    # the keyboard routes, caret inside the seventh word (recieve / Hous)
    DOCSTART
    local n=6; for i in $(seq 1 $n); do WR; done
    K right; K right
    K menu; sleep 1.5
    SHOT "$p-04-menukey"
    K escape; sleep 0.5
    K f10 S; sleep 1.5
    SHOT "$p-05-shiftf10"
    SHOT "$p-05b-menu-before-ignore"; K up; K up; sleep 0.5; SHOT "$p-05c-menu-up-up"; K return; sleep 1
    SHOT "$p-06-ignore-all"
    # comments: select the first word, then a new comment
    DOCSTART; SELWORD
    CMD "$(L 'New comment' 'Neuer Kommentar')"
    SHOT "$p-07-new-comment"
    T "Alex Tester"; K tab; T "AT"; sleep 0.5
    SHOT "$p-08-card-filled"
    K return; sleep 1.5
    SHOT "$p-09-after-card"
    T "Please check this word."; sleep 0.5; SHOT "$p-09b-composer-typed"
    POST
    SHOT "$p-10-posted"
    CMD "$(L 'Reply' 'Antworten')"
    SHOT "$p-11-reply-open"
    T "Done, thanks."; POST
    SHOT "$p-12-replied"
    CMD "$(L 'Resolve or reopen' 'Erledigen oder')"
    SHOT "$p-13-resolved"
    CMD "$(L 'Resolve or reopen' 'Erledigen oder')"
    SHOT "$p-14-reopened"
    CMD "$(L 'Delete comment' 'Kommentar löschen')"
    SHOT "$p-15-deleted"
    K z M; sleep 1
    SHOT "$p-16-undo-delete"
    CMD "$(L 'Comments pane' 'Kommentarbereich')"; sleep 1.5; SHOT "$p-16b-pane-closed"
    # spelling: right click menu, choose a suggestion with the keyboard
    CLICK "$RC_X" "$RC_Y" right; sleep 1.5
    SHOT "$p-17-rightclick-again"
    K return; sleep 1
    SHOT "$p-18-suggestion-chosen"
    DOCSTART; local m=$(( lang_words )); for i in $(seq 1 $m); do WR; done; K right; K right
    CMD "$(L 'Add to dictionary' 'Zum Wörterbuch')"
    SHOT "$p-19-add"
    CMD "$(L 'Proofing language' 'Prüfsprache')"
    SHOT "$p-20-language-picker"
    K down; sleep 0.5; SHOT "$p-21-language-picker-down"
    K return; sleep 1.5
    SHOT "$p-22-language-set"
    CMD "$(L 'Check spelling' 'Rechtschreibung prüfen')"
    SHOT "$p-23-spell-off"
    CMD "$(L 'Check spelling' 'Rechtschreibung prüfen')"
    SHOT "$p-24-spell-on"
    if [ "$OS" = Darwin ] && [ "$lang" = en ]; then
        DOCSTART; SELWORD
        CMD "New comment"; sleep 1
        T "Cmd return test"; sleep 0.5; SHOT "$p-30-composer-before-cmd-return"
        K return M; sleep 1.5; SHOT "$p-31-after-cmd-return"
        MENU Insert; SHOT "$p-32-insert-menu"; K escape
    fi
    STOP "$p"
}
DOCSTART() { if [ "$OS" = Linux ]; then K home M; else K up M; fi; }
WR() { if [ "$OS" = Linux ]; then K right M; else K right A; fi; }
SELWORD() { if [ "$OS" = Linux ]; then K right M,S; else K right A,S; fi; }
MENU() { # MENU <title> (macOS only): opens a menu of the menu bar for a picture
    [ "$OS" = Darwin ] || return 0
    ( osascript -e "tell application \"System Events\" to tell (first process whose unix id is $PID) to click menu bar item \"$1\" of menu bar 1" > /dev/null 2>&1 & )
    sleep 1.8
}
POST() { if [ "$OS" = Linux ]; then K return M; else CLICK 1123 783; fi; sleep 1.5; }
