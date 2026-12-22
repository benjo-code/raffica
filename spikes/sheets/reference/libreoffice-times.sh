#!/usr/bin/env bash
# LibreOffice as the reference of the Sheets spikes (spike 4): the time to open a test file and convert it, headless (Linux and macOS).
#
#   libreoffice-times.sh <data dir> <out csv> <machine label> [commit]
#
# For each case, 2 warm-up runs (not recorded) and then 10 runs of one `soffice --headless --convert-to ...` process, each with a fresh
# user profile folder (-env:UserInstallation=file:///<temp>) and a fresh output folder. The time is the wall clock from the start of the
# process to its exit: "open and convert", not open alone, including the start of LibreOffice with a new profile.
#
#   firewall-1m.csv   -> xlsx   CSV filter options: comma, double quote, UTF-8, first line is the header (CSV:44,34,76,1)
#   formulas.xlsx     -> csv    the first sheet
#   formulas-1m.xlsx  -> csv    the first sheet
#
# Result: a CSV with the columns of every spike result (date,machine,os,engine,metric,median,min,max,unit,commit), engine
# `libreoffice`. A process that runs longer than $TIMEOUT_SECONDS (default 900) is stopped (that process and its children, by process
# id) and the case fails: no row, exit code 1. The environment variables SOFFICE (path to soffice), RUNS, WARMUP and TIMEOUT_SECONDS
# change the defaults. The commit argument defaults to `git rev-parse --short HEAD` (commit before you measure).
# Written for the Linux laptop (mains power: read /sys/class/power_supply and the governor, as the former sheets-spikes job of measure.yml did) and the Intel
# Mac; it was not run on a Mac or on Linux when it was written (only `bash -n` and a run of the logic on Windows with Git Bash).
set -u

if [ $# -lt 3 ]; then
  echo "usage: $0 <data dir> <out csv> <machine label> [commit]" >&2
  exit 2
fi
data=$1
out=$2
machine=$3
commit=${4:-}
runs=${RUNS:-10}
warmup=${WARMUP:-2}
timeout_s=${TIMEOUT_SECONDS:-900}

if [ -z "$commit" ]; then
  commit=$(git -C "$(dirname "$0")" rev-parse --short HEAD 2>/dev/null || echo unknown)
  if [ -n "$(git -C "$(dirname "$0")" status --porcelain --untracked-files=no 2>/dev/null)" ]; then
    echo "warning: the working tree has uncommitted changes; the commit column names a tree this run did not use. Commit first." >&2
  fi
fi

soffice=${SOFFICE:-}
if [ -z "$soffice" ]; then
  if command -v soffice >/dev/null 2>&1; then soffice=$(command -v soffice)
  elif [ -x /Applications/LibreOffice.app/Contents/MacOS/soffice ]; then soffice=/Applications/LibreOffice.app/Contents/MacOS/soffice
  else echo "soffice not found: install LibreOffice or set SOFFICE=<path>" >&2; exit 2; fi
fi

# a clock in milliseconds that works with GNU date and with the BSD date of macOS
now_ms() { perl -MTime::HiRes=time -e 'printf "%d\n", time()*1000'; }

# stop a process and its children (only a process this script started)
stop_tree() {
  local pid=$1 child
  for child in $(pgrep -P "$pid" 2>/dev/null); do stop_tree "$child"; done
  kill "$pid" 2>/dev/null || true
}

# one run: prints the elapsed milliseconds, or nothing when it failed or had to be stopped
run_once() {
  local infile=$1 target=$2 filter=$3
  local work profile outdir pid start end waited=0
  work=$(mktemp -d "${TMPDIR:-/tmp}/soffice-run.XXXXXX")
  profile=$work/profile
  outdir=$work/out
  mkdir -p "$profile" "$outdir"
  local args=("-env:UserInstallation=file://$profile" --headless)
  [ -n "$filter" ] && args+=("--infilter=$filter")
  args+=(--convert-to "$target" --outdir "$outdir" "$infile")
  start=$(now_ms)
  "$soffice" "${args[@]}" >"$work/stdout.txt" 2>"$work/stderr.txt" &
  pid=$!
  while kill -0 "$pid" 2>/dev/null; do
    if [ $(( $(now_ms) - start )) -gt $(( timeout_s * 1000 )) ]; then
      echo "warning: soffice (process $pid) ran longer than $timeout_s s; stopping it and its children" >&2
      stop_tree "$pid"
      waited=1
      break
    fi
    sleep 0.1
  done
  wait "$pid" 2>/dev/null
  local code=$?
  end=$(now_ms)
  local produced
  produced=$(find "$outdir" -type f -size +0 2>/dev/null | head -n 1)
  if [ "$waited" -eq 0 ] && [ "$code" -eq 0 ] && [ -n "$produced" ]; then
    echo $(( end - start ))
  else
    echo "warning: soffice exit code $code, output ${produced:-missing}: $(head -c 300 "$work/stderr.txt")" >&2
  fi
  # soffice may still hold the profile for a moment
  for _ in 1 2 3 4 5 6 7 8 9 10; do rm -rf "$work" 2>/dev/null && break; sleep 0.5; done
}

csv_filter='CSV:44,34,76,1'
names=("soffice-open-convert/firewall-1m.csv->xlsx" "soffice-open-convert/formulas.xlsx->csv" "soffice-open-convert/formulas-1m.xlsx->csv")
files=(firewall-1m.csv formulas.xlsx formulas-1m.xlsx)
targets=(xlsx csv csv)
filters=("$csv_filter" "" "")

os_text=$(uname -sr | tr ',' ' ')
if [ "$(uname -s)" = Darwin ]; then os_text="macOS $(sw_vers -productVersion)"; fi
version=$("$soffice" --version 2>/dev/null | head -n 1 | tr ',' ' ')
echo "soffice: $soffice ($version)"

mkdir -p "$(dirname "$out")"
echo "date,machine,os,engine,metric,median,min,max,unit,commit" >"$out"
failed=0
for i in 0 1 2; do
  name=${names[$i]}
  infile=$data/${files[$i]}
  if [ ! -f "$infile" ]; then echo "warning: no $infile" >&2; failed=$((failed + 1)); continue; fi
  samples=()
  bad=0
  for ((r = 1; r <= warmup + runs; r++)); do
    ms=$(run_once "$infile" "${targets[$i]}" "${filters[$i]}")
    if [ -z "$ms" ]; then bad=1; break; fi
    if [ "$r" -le "$warmup" ]; then echo "$name run $r (warm-up): $ms ms"; else echo "$name run $r: $ms ms"; samples+=("$ms"); fi
  done
  if [ "$bad" -eq 1 ]; then failed=$((failed + 1)); echo "warning: $name failed; no row" >&2; continue; fi
  sorted=($(printf '%s\n' "${samples[@]}" | sort -n))
  n=${#sorted[@]}
  if [ $((n % 2)) -eq 1 ]; then median=${sorted[$((n / 2))]}; else median=$(( (sorted[n / 2 - 1] + sorted[n / 2]) / 2 )); fi
  echo "$(date +%Y-%m-%d),$machine,$os_text,libreoffice,$name,$median,${sorted[0]},${sorted[$((n - 1))]},ms,$commit" >>"$out"
  echo "$name: median $median ms (min ${sorted[0]}, max ${sorted[$((n - 1))]})"
done
[ "$failed" -eq 0 ]
