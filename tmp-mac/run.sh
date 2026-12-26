#!/bin/bash
. tmp-mac/drive.sh true
uname -a; sw_vers; sysctl -n machdep.cpu.brand_string hw.logicalcpu hw.memsize; ls -la "/System/Library/Fonts/Apple Color Emoji.ttc"
echo "== warm-up"; TMP_FONT=old second warmup "$csv" 1; TMP_FONT=old second warmup "$xlsx" 1
echo "== second file"
second small "$small2" 4
for round in 1 2; do
  TMP_FONT=old second csv-old "$csv" 4
  TMP_FONT=old TMP_HOLD_MS=0 second csv-old-hold0 "$csv" 3
  TMP_FONT=old TMP_HOLD_MS=2000 second csv-old-hold2000 "$csv" 3
  TMP_NO_FALLBACK=1 second csv-nofallback "$csv" 4
  TMP_FONT=once second csv-once "$csv" 4
  TMP_FONT=tables second csv-tables "$csv" 4
  TMP_FONT=old second xlsx-old "$xlsx" 3
  TMP_NO_FALLBACK=1 second xlsx-nofallback "$xlsx" 3
  TMP_FONT=tables second xlsx-tables "$xlsx" 3
done
echo "== start"
TMP_FONT=old start small "$small" 5
TMP_FONT=old start csv-old "$csv" 5
TMP_NO_FALLBACK=1 start csv-nofallback "$csv" 5
TMP_FONT=tables start csv-tables "$csv" 5
echo "== memory"
TMP_FONT=old memory csv-old "$csv" 2
TMP_NO_FALLBACK=1 memory csv-nofallback "$csv" 2
TMP_FONT=once memory csv-once "$csv" 2
TMP_FONT=tables memory csv-tables "$csv" 2
TMP_FONT=old memory xlsx-old "$xlsx" 2
TMP_NO_FALLBACK=1 memory xlsx-nofallback "$xlsx" 2
TMP_FONT=tables memory xlsx-tables "$xlsx" 2
TMP_FONT=old memory small "$small" 2
echo "== fonts"
"$exe" --tmp-font-probe > "$log/fonts.txt" 2>&1; cut -c1-330 "$log/fonts.txt"
exit 0
