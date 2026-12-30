#!/usr/bin/env bash
# Measures the add-on packages against code that does the same by hand, in several processes, and prints the median of their medians.
# The database part needs servers: VELOMEDIATOR_TEST_POSTGRESQL and VELOMEDIATOR_TEST_SQLSERVER, connection strings without a database.
set -euo pipefail
cd "$(dirname "$0")"
dotnet build VeloMediator.AddOns -c Release -v q >/dev/null
run() { dotnet VeloMediator.AddOns/bin/Release/net10.0/VeloMediator.AddOns.dll "$@" >>"$out"; }
out=$(mktemp)
for ((i = 0; i < ${1:-5}; i++)); do
  run behaviors
  run http
  run features
  if [ -n "${VELOMEDIATOR_TEST_POSTGRESQL:-}" ]; then run database postgresql "$VELOMEDIATOR_TEST_POSTGRESQL"; run features-database postgresql "$VELOMEDIATOR_TEST_POSTGRESQL"; else echo "NOT MEASURED: PostgreSQL" >&2; fi
  if [ -n "${VELOMEDIATOR_TEST_SQLSERVER:-}" ]; then run database sqlserver "$VELOMEDIATOR_TEST_SQLSERVER"; run features-database sqlserver "$VELOMEDIATOR_TEST_SQLSERVER"; else echo "NOT MEASURED: SQL Server" >&2; fi
done
python3 - "$out" <<'P'
import statistics, sys
rows = {}
for line in open(sys.argv[1]):
    scenario, name, value, size = line.strip().split(";")
    rows.setdefault(scenario, {}).setdefault(name, []).append((float(value), int(size)))
print("| Scenario | Code | Median | Range | Added to the first row | Allocated |\n|---|---|---:|---:|---:|---:|")
for scenario, codes in rows.items():
    first = next(iter(codes.values()))
    for name, v in codes.items():
        x = [a for a, _ in v]
        show = (lambda n: f"{n:.0f}/s") if "per second" in scenario else (lambda n: f"{n / 1e6:.2f} ms") if x[0] > 1e5 else (lambda n: f"{n:.0f} ns")
        size = statistics.median(b for _, b in v)
        # Within each process first, so that the speed of the machine cancels out.
        added = "" if v is first or not size else show(statistics.median(a - f for a, (f, _) in zip(x, first)))
        print(f"| {scenario} | {name} | {show(statistics.median(x))} | {show(min(x))} to {show(max(x))} | {added} | {f'{size:.0f} B' if size else ''} |")
P
