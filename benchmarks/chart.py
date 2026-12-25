#!/usr/bin/env python3
"""Draws docs/benchmarks/{scoped,publish}-{light,dark}.svg from the table that run-interleaved.sh printed. Usage: chart.py <table.md>"""
import pathlib, sys

LIBRARIES = {"VeloMediator": "VeloMediator", "Mediator 3.0.2 (transient behaviors)": "Mediator 3.0.2", "Mediator 3.0.2": "Mediator 3.0.2", "MediatR 12.5.0": "MediatR 12.5.0"}
NAMES = list(dict.fromkeys(LIBRARIES.values()))
# file: scenario in the table, groups with their labels, what is measured, the unit of work, footnote
CHARTS = {
    "scoped": ("scoped", {0: "0 behaviors", 3: "3 behaviors", 6: "6 behaviors"}, "one scoped request with 0, 3 and 6 behaviors", "request",
               "Create a scope, resolve the sender, send, dispose. All libraries: scoped handler, transient behaviors."),
    "publish": ("publish to listeners (scoped)", {1: "1 handler", 5: "5 handlers"}, "one scoped notification with 1 and 5 handlers", "notification",
                "Create a scope, resolve the publisher, publish, dispose. All libraries: scoped handlers, called in order."),
}
THEMES = {"light": ("#ffffff", "#191919", "#666666", "#e4e4e4", ("#257de0", "#f47230", "#00b894")),
          "dark": ("#191919", "#efefef", "#9c9c9c", "#333333", ("#338ced", "#e76624", "#00a888"))}
rows = [[x.strip() for x in line.strip().strip("|").split("|")] for line in open(sys.argv[1]) if line.startswith("|")]


def draw(file, scenario, groups, subject, unit, note):
    values = {(int(c[1]), LIBRARIES[c[2]]): (float(c[3]), int(c[7].split()[0])) for c in rows if c[0] == scenario and c[2] in LIBRARIES}
    for theme, (surface, ink, soft, line, colors) in THEMES.items():
        w, h, top, base = 860, 340, 96, 280
        s = [f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w} {h}" role="img" aria-label="Time and memory of {subject}" font-family="system-ui,-apple-system,Segoe UI,sans-serif">',
             f'<rect width="{w}" height="{h}" fill="{surface}"/>']
        for i, name in enumerate(NAMES):
            s.append(f'<rect x="{24 + i * 150}" y="18" width="12" height="12" rx="2" fill="{colors[i]}"/><text x="{42 + i * 150}" y="28.5" font-size="13" fill="{ink}">{name}</text>')
        for panel, (title, measure) in enumerate((("Time", "ns"), ("Memory", "bytes"))):
            left = 24 + panel * 424
            s.append(f'<text x="{left}" y="62" font-size="14" font-weight="600" fill="{ink}">{title} per {unit}<tspan font-weight="400" fill="{soft}"> ({measure}, lower is better)</tspan></text>')
            most = max(v[panel] for v in values.values())
            for g, (key, label) in enumerate(groups.items()):
                x = left + g * 132 + 6
                for i, name in enumerate(NAMES):
                    v = values[key, name][panel]
                    height = v / most * (base - top)
                    bx, y = x + i * 38, base - height
                    s.append(f'<path d="M{bx} {base}V{y + 4:.1f}q0 -4 4 -4h16q4 0 4 4V{base}z" fill="{colors[i]}"/>'
                             f'<text x="{bx + 12}" y="{y - 6:.1f}" font-size="12" text-anchor="middle" fill="{ink}">{v:.0f}</text>')
                s.append(f'<text x="{x + 50}" y="{base + 20}" font-size="12" text-anchor="middle" fill="{soft}">{label}</text>')
            s.append(f'<path d="M{left} {base + .5}h{len(groups) * 132 - 8}" stroke="{line}"/>')
        s.append(f'<text x="24" y="{h - 14}" font-size="11" fill="{soft}">{note} .NET 10, median of 9 processes.</text></svg>')
        out = pathlib.Path(__file__).resolve().parent.parent / "docs" / "benchmarks" / f"{file}-{theme}.svg"
        out.write_text("\n".join(s) + "\n")


for file, chart in CHARTS.items():
    draw(file, *chart)
