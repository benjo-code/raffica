# Sourced by drive.sh. Throwaway.
session_revisions() { # <lang> <file>
    local lang=$1 f=$DOCS/$2 p=rev-$1
    START "$p" "$lang" "$f"
    SHOT "$p-01-open"
    REVIEWTAB; SHOT "$p-02-review-tab"
    if [ "$lang" = en ]; then CMD "Changes pane"; else CMD "Änderungsbereich"; fi
    SHOT "$p-03-pane"
    if [ "$lang" = en ]; then CMD "Next change"; else CMD "Nächste Änderung"; fi
    SHOT "$p-04-next"
    if [ "$lang" = en ]; then CMD "Accept"; else CMD "Annehmen"; fi
    SHOT "$p-05-accept"
    if [ "$lang" = en ]; then CMD "Next change"; CMD "Reject"; else CMD "Nächste Änderung"; CMD "Ablehnen"; fi
    SHOT "$p-06-reject"
    if [ "$lang" = en ]; then CMD "Show markup"; else CMD "Markierungen anzeigen"; fi
    SHOT "$p-07-markup-off"
    if [ "$lang" = en ]; then CMD "Show markup"; else CMD "Markierungen anzeigen"; fi
    SHOT "$p-08-markup-on"
    if [ "$lang" = en ]; then CMD "Accept all"; else CMD "Alle annehmen"; fi
    SHOT "$p-09-accept-all"
    K z M; sleep 1
    SHOT "$p-10-undo"
    if [ "$lang" = en ]; then CMD "Reject all"; else CMD "Alle ablehnen"; fi
    SHOT "$p-11-reject-all"
    STOP "$p"
}
session_revisions2() { # <lang> <file>
    local lang=$1 f=$DOCS/$2 p=rev2-$1
    START "$p" "$lang" "$f"
    SHOT "$p-01-open"
    CMD "Changes pane"
    SHOT "$p-02-pane"
    STOP "$p"
}
session_proof() { # <lang>
    local lang=$1 p=proof-$1
    START "$p" "$lang" "$DOCS/proof-$lang.docx"
    sleep 2
    SHOT "$p-01-open"
    REVIEWTAB; SHOT "$p-02-review-tab"
    # the right click on the first word of the page (fixed place, refined after the first run)
    CLICK 330 300 right; sleep 1.2
    SHOT "$p-03-rightclick"
    K escape
    # the keyboard routes: the caret inside the second word
    K home M; K right M; K right; K right
    K menu; sleep 1.5
    SHOT "$p-04-menukey"
    K escape; sleep 0.5
    K f10 S; sleep 1.5
    SHOT "$p-05-shiftf10"
    K return; sleep 1
    SHOT "$p-06-chosen"
    # comments: a word, then a new comment
    K home M; K right M S
    if [ "$lang" = en ]; then CMD "New comment"; else CMD "Neuer Kommentar"; fi
    SHOT "$p-07-new-comment"
    K return; sleep 1.2
    SHOT "$p-08-after-card"
    T "Please check this word."; sleep 0.5
    SHOT "$p-09-composer"
    K return M; sleep 1.2
    SHOT "$p-10-posted"
    if [ "$lang" = en ]; then CMD "Reply"; else CMD "Antworten"; fi
    SHOT "$p-11-reply-open"
    T "Done, thanks."; K return M; sleep 1.2
    SHOT "$p-12-replied"
    if [ "$lang" = en ]; then CMD "Resolve or reopen"; else CMD "Erledigen oder"; fi
    SHOT "$p-13-resolved"
    if [ "$lang" = en ]; then CMD "Resolve or reopen"; else CMD "Erledigen oder"; fi
    SHOT "$p-14-reopened"
    if [ "$lang" = en ]; then CMD "Delete comment"; else CMD "Kommentar löschen"; fi
    SHOT "$p-15-deleted"
    # spelling: language, ignore all, add, switch
    K home M; K right M; K right; K right
    if [ "$lang" = en ]; then CMD "Ignore all"; else CMD "Alle ignorieren"; fi
    SHOT "$p-16-ignore-all"
    K right M; K right M; K right M; K right
    if [ "$lang" = en ]; then CMD "Add to dictionary"; else CMD "Zum Wörterbuch"; fi
    SHOT "$p-17-add"
    if [ "$lang" = en ]; then CMD "Proofing language"; else CMD "Prüfsprache"; fi
    SHOT "$p-18-language-picker"
    K escape
    if [ "$lang" = en ]; then CMD "Check spelling"; else CMD "Rechtschreibung prüfen"; fi
    SHOT "$p-19-spell-off"
    if [ "$lang" = en ]; then CMD "Check spelling"; else CMD "Rechtschreibung prüfen"; fi
    SHOT "$p-20-spell-on"
    STOP "$p"
}
