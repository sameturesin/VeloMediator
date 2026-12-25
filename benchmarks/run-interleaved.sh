#!/usr/bin/env bash
# Runs the interleaved comparison in several processes and prints the median of their medians.
set -euo pipefail
cd "$(dirname "$0")"
[ -d contenders ] || python3 generate.py
dotnet build VeloMediator.Benchmarks -c Release -v q >/dev/null
out=$(mktemp)
for ((i = 0; i < ${1:-7}; i++)); do dotnet VeloMediator.Benchmarks/bin/Release/net10.0/VeloMediator.Benchmarks.dll interleaved "${@:2}" >>"$out"; done
python3 - "$out" <<'P'
import statistics, sys
rows = {}
for line in open(sys.argv[1]):
    scenario, behaviors, name, median, fast, size = line.strip().split(",")
    rows.setdefault((scenario, behaviors), {}).setdefault(name, []).append((float(median), float(fast), int(size)))
print("| Scenario | Behaviors | Library | Median ns | Range | Fastest tenth ns | Time against Mediator | Allocated |\n|---|---:|---|---:|---:|---:|---:|---:|")
for (scenario, behaviors), libraries in rows.items():
    # Compare within one process, then take the median of the ratios: the speed of the machine cancels out.
    base = next(v for n, v in libraries.items() if n.startswith("Mediator 3"))
    for name, v in libraries.items():
        m = [x[0] for x in v]
        ratio = statistics.median(x[0] / b[0] for x, b in zip(v, base))
        print(f"| {scenario} | {behaviors} | {name} | {statistics.median(m):.1f} | {min(m):.1f} to {max(m):.1f} | {statistics.median(x[1] for x in v):.1f} | {ratio:.2f} | {v[0][2]} B |")
P
