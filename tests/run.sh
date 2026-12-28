#!/usr/bin/env bash
# Runs the tests side by side, in Git Bash on Windows. No deck needed; nothing is played, typed or opened on the PC.
#   tests/run.sh                everything, 2 to 3 minutes
#   tests/run.sh lights knobs   only these: photos inbox markets apps lights rest share knobs mend audio discord soak settings pin stuck talk nap ha twin
# APP=<folder> tests a finished build instead of making one, OUT=<folder> is where the results go. Logs and pictures of every page end up in tests/out.
cd "$(dirname "$0")" || exit 1; out="${OUT:-$PWD/out}"; here="$PWD"; win() { cygpath -w "$1"; }
[ $# -gt 0 ] && names=" $* " || names=" photos inbox markets apps lights rest share knobs mend audio discord soak settings pin stuck talk nap ha twin "
rm -rf "$out"; mkdir -p "$out"
if [ -z "$APP" ]; then APP="$out/app"; dotnet publish ../src -c Release -o "$APP" -v q > "$out/build.txt" 2>&1 || { grep -E "error" "$out/build.txt" | sort -u; echo "the build failed, nothing was tested"; exit 1; }; fi

# one <name> <AX310_TEST> <AX310_PART> [more settings]: its own settings folder, log and pictures
one() {
  case "$names" in *" $1 "*) ;; *) return ;; esac; local name=$1 test=$2 part=$3; shift 3; mkdir -p "$out/$name.dir"
  env "$@" ${part:+AX310_PART=$part} AX310_DIR="$(win "$out/$name.dir")" AX310_TEST=$test timeout 90 "$APP/Knobwave.exe" --shots "$(win "$out/$name")"; echo $? > "$out/$name.dir/ended"
}
# with the made-up Home Assistant on its own port
ha() { case "$names" in *" $1 "*) ;; *) return ;; esac; python home_assistant.py home/porch.jpg $3 > "$out/$1.calls.txt" 2>&1 & local h=$!; sleep 1; one "$1" ha "$2" AX310_HA=http://127.0.0.1:$3 AX310_HOME="$(win "$here/home")"; kill $h; }
google="AX310_HOME=$(win "$here/home")"
for t in photos inbox markets apps lights rest share knobs mend audio discord soak; do one $t $t "" & done
(one pin pin main "$google" & one stuck pin stuck "$google" & wait; one nap pin nap "$google") &
(ha twin twin 18124; one talk pin talk "$google"; ha ha "" 18123) & wait
one settings settings "" # draws many windows, which would disturb the tests that measure time

problems() { grep -E "TEST FAIL|CRASH| page: " "$1" 2>/dev/null | grep -v "TEST PASS"; }
bad=0; total=0
for t in $names; do
  log="$out/$t.dir/log.txt"; p=$(grep -c "TEST PASS" "$log" 2>/dev/null); f=$(problems "$log" | grep -c .); end=$(cat "$out/$t.dir/ended" 2>/dev/null); total=$((total + ${p:-0})); note=""
  [ "${p:-0}" = 0 ] && note=", no results"; [ "$end" = 0 ] || note="$note, ended with ${end:-nothing}"; echo "$t: ${p:-0} passed, ${f:-0} failed$note"; [ "${f:-0}" = 0 ] && [ -z "$note" ] || bad=1; problems "$log" | cut -c12-300
done
if grep -rqlE '2468|1111' "$out"/{pin,stuck,ha}.dir 2>/dev/null; then echo "a PIN was written to a file"; bad=1; fi
echo "$total passed"; exit $bad
