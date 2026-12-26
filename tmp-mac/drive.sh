#!/bin/bash
# Throwaway driver: second-file, start and memory runs of the published app with time stamps. macOS bash 3.2.
set -u
exe=$PWD/out/app/RafficaSheets
data=$PWD/out/sheets-data
small=$PWD/testdata/sheets-corpus/excel-formulas/excel-formulas.xlsx
small2=$PWD/testdata/sheets-corpus/generated-values/generated-values.xlsx
log=$PWD/out/log
mkdir -p "$log"
export TMP_TRACE=1
csv=$data/firewall-1m.csv
xlsx=$data/formulas-1m.xlsx

second() { # name file runs ; the environment holds the variant
  local name=$1 file=$2 runs=$3 i
  for i in $(seq 1 "$runs"); do
    local dir; dir=$(mktemp -d)
    "$exe" --measure-second --settings-file "$dir/settings.json" "$small" > "$dir/out" 2> "$dir/err" &
    local pid=$! n=0
    while ! grep -q first-page "$dir/out" && [ $n -lt 600 ]; do sleep 0.05; n=$((n+1)); done
    sleep 0.7
    TMP_TRACE=0 "$exe" --settings-file "$dir/settings.json" "$file" > /dev/null 2>&1
    wait $pid
    echo "R second/$name $i $(grep second- "$dir/out" | tr '\n' ' ') exit=$?"
    { echo "=== second/$name run $i"; cat "$dir/out" "$dir/err"; } >> "$log/second.txt"
    rm -rf "$dir"
  done
}

start() { # name file runs
  local name=$1 file=$2 runs=$3 i
  for i in $(seq 1 "$runs"); do
    local dir; dir=$(mktemp -d)
    local ms
    ms=$(python3 - "$exe" --measure-startup --settings-file "$dir/settings.json" "$file" 2> "$dir/err" <<'PY'
import subprocess, sys, time
t = time.perf_counter()
p = subprocess.Popen(sys.argv[1:], stdout=subprocess.PIPE)
for line in p.stdout:
    if line.startswith(b"first-page"):
        print("%.1f" % ((time.perf_counter() - t) * 1000))
p.wait()
PY
)
    echo "R start/$name $i $ms ms"
    { echo "=== start/$name run $i: $ms"; cat "$dir/err"; } >> "$log/start.txt"
    rm -rf "$dir"
    sleep 0.3
  done
}

memory() { # name file runs ; vmmap and footprint for the first
  local name=$1 file=$2 runs=$3 i
  for i in $(seq 1 "$runs"); do
    local dir; dir=$(mktemp -d)
    local pause=1; [ "$i" = 1 ] && pause=25
    TMP_PAUSE_S=$pause "$exe" --measure-memory --settings-file "$dir/settings.json" "$file" > "$dir/out" 2> "$dir/err" &
    local pid=$! n=0
    while ! grep -q READY "$dir/err" && [ $n -lt 1500 ] && kill -0 $pid 2>/dev/null; do sleep 0.1; n=$((n+1)); done
    if [ "$i" = 1 ]; then
      { echo "=== memory/$name"; ps -o rss=,vsz= -p $pid; sudo footprint $pid 2>&1 | head -60; sudo vmmap -summary $pid 2>&1 | head -90; } > "$log/vmmap-$name.txt" 2>&1
      sudo vmmap --wide $pid 2>&1 | awk '$0 ~ /[0-9.]+[MG] +[0-9.]+[KMG]/' | head -120 > "$log/regions-$name.txt" 2>&1
    fi
    wait $pid
    echo "R memory/$name $i $(grep memory-bytes "$dir/out" | awk '{printf "%.1f MiB", $2/1048576}') $(grep '^GC' "$dir/err")"
    { echo "=== memory/$name run $i"; cat "$dir/out" "$dir/err"; } >> "$log/memory.txt"
    rm -rf "$dir"
  done
}

"$@"
