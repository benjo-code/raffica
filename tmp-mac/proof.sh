#!/bin/bash
# The unchanged measurement switches of two builds without any instrumentation, in turn: ef57a9c9 (before) and the same with the fix (after).
. tmp-mac/drive.sh true
unset TMP_TRACE
uname -a; sysctl -n machdep.cpu.brand_string hw.logicalcpu hw.memsize
of() { exe=$PWD/out/$1/RafficaSheets; }
echo "== warm-up"; for b in before after; do of $b; second warmup-$b "$csv" 1; second warmup-$b "$xlsx" 1; done
for round in 1 2 3; do
  for b in before after; do
    of $b
    second small-$b "$small2" 3
    second csv-$b "$csv" 4
    second xlsx-$b "$xlsx" 4
    start small-$b "$small" 3
    start csv-$b "$csv" 4
    start xlsx-$b "$xlsx" 3
  done
done
for b in before after; do of $b; memory small-$b "$small" 3; memory csv-$b "$csv" 3; memory xlsx-$b "$xlsx" 3; done
exit 0
