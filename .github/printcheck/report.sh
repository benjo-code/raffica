#!/usr/bin/env bash
# THROWAWAY (milestone 4.7 print check): what poppler reads from every PDF of the check (pages, page sizes, first and last words).
set -u
for f in "$1"/*.pdf; do
    n=$(pdfinfo "$f" | awk '/^Pages:/ {print $2}')
    echo "$(basename "$f"): $n pages, $(wc -c < "$f") bytes"
    for i in $(seq 1 "$n"); do
        size=$(pdfinfo -f "$i" -l "$i" "$f" | awk -F': *' '/^Page +[0-9]+ size/ {print $2}' | head -1)
        rot=$(pdfinfo -f "$i" -l "$i" "$f" | awk -F': *' '/^Page +[0-9]+ rot/ {print $2}' | head -1)
        words=$(pdftotext -f "$i" -l "$i" "$f" - | tr -s '[:space:]' ' ')
        count=$(echo "$words" | wc -w)
        first=$(echo "$words" | cut -d' ' -f1-6)
        last=$(echo "$words" | awk '{for (k = NF - 2; k <= NF; k++) if (k > 0) printf "%s ", $k}')
        if [ "$n" -le 12 ] || [ "$i" -le 3 ] || [ "$i" -ge $((n - 7)) ]; then echo "  p$i: $size rot $rot, $count words |$first ... $last"; fi
        [ "$count" -eq 0 ] && echo "  p$i: NO TEXT"
    done
done
