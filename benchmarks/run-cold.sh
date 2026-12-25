#!/usr/bin/env bash
# Starts each library in new processes, in turns, and prints the median time to the first response.
# "console": nothing else is loaded. "host": the diagnostics library of .NET is loaded already, as in every ASP.NET Core application.
set -euo pipefail
cd "$(dirname "$0")"
[ -d contenders ] || python3 generate.py
dotnet build VeloMediator.Benchmarks -c Release -v q >/dev/null
out=$(mktemp -d)
for ((i = 0; i < ${1:-25}; i++)); do
  for kind in console host; do for count in 10 500; do for library in Velo Mediator MediatR; do
    dotnet VeloMediator.Benchmarks/bin/Release/net10.0/VeloMediator.Benchmarks.dll cold $library $count $kind >>"$out/$library-$count-$kind"
  done; done; done
done
echo "| Application | Messages | Library | Median ms | Range |"; echo "|---|---:|---|---:|---:|"
for kind in console host; do for count in 10 500; do for library in Velo Mediator MediatR; do
  sort -n "$out/$library-$count-$kind" | awk -v k=$kind -v c=$count -v l=$library '{a[NR]=$1} END {printf "| %s | %s | %s | %.1f | %.1f to %.1f |\n", k, c, l, a[int((NR+1)/2)], a[1], a[NR]}'
done; done; done
