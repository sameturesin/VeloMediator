#!/usr/bin/env bash
# Real process launches: registration, provider build and the first Send, with a scoped handler and three behaviors.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd); out=${1:?output directory}; launches=${2:-20}
python3 "$here/generate.py" "$out"
names=(Velo10 Mediator10 MediatR10 Velo500 Mediator500 MediatR500)
for n in "${names[@]}"; do dotnet build "$out/$n" -c Release -v q -o "$out/bin/$n" >"$out/$n.log" 2>&1 || { grep error "$out/$n.log" | head -5; exit 1; }; done
for ((i = 0; i < launches; i++)); do for n in "${names[@]}"; do dotnet "$out/bin/$n/$n.dll" >>"$out/$n.txt"; done; done # interleaved on purpose
for n in "${names[@]}"; do sort -n "$out/$n.txt" | awk -v n="$n" '{a[NR]=$1} END {printf "%-12s median %7.2f ms   min %7.2f   max %7.2f   n=%d\n", n, a[int((NR+1)/2)], a[1], a[NR], NR}'; done
