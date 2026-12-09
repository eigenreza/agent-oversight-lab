"""Draw the experiment figures and the headline tables from the results folder.

This script reads only the results folder: results/summary.json, and the run manifests and traces under
results/runs/. It never calls a model and never touches the .NET code, so anyone can rerun it on the
committed results:

    python -m pip install -r analysis/requirements.txt
    python analysis/figures.py            # reads results/, writes results/figures/

Every figure carries a caption that says what it shows, how many reports it rests on and how to read the
intervals. The sample is small (45 test reports per system), so the intervals are wide on purpose.

headline_numbers.md holds every number the written results refer to. The experiment write-up describes what
the numbers show and points at the table that holds each one, so the text cannot drift from the data. The one
table in README.md sits between two markers and is written here too; CI fails if the committed copy differs.
"""

from __future__ import annotations

import argparse
import collections
import json
import sys
from pathlib import Path

import matplotlib

matplotlib.use("Agg")

import matplotlib.pyplot as plt  # noqa: E402
import pandas as pd  # noqa: E402
from matplotlib.transforms import Bbox  # noqa: E402

# Fixed hue per system. The order never changes, so a system keeps its color in every figure and its row
# position in every table.
SYSTEM_COLORS = {"single_call": "#2a78d6", "agent": "#eb6834"}
SYSTEM_LABELS = {"single_call": "single call", "agent": "agent"}
NAMED_MARKERS = {"none": "X", "rules": "s", "type_gate": "D", "approve_all": "P"}
# Risk gate thresholds that get a text label on the main figure; the others are unlabeled points on the line.
LABELED_THRESHOLDS = (0, 20, 30, 50)
SEVERITIES = ["Low", "Medium", "High", "Critical"]
SEVERITY_OUTCOMES = ["as expected", "one level too high", "two or more levels too high", "one level too low", "two or more levels too low",
                     "no case proposed", "severity missing or unknown"]
TEXT = "#2b2b2b"
MUTED = "#6b6b6b"
GRID = "#e3e3e3"

# The README's results table: these policies, between these markers.
README_POLICIES = ["none", "rules", "type_gate", "risk_gate_20", "risk_gate_50", "approve_all"]
README_START = "<!-- results-table:start -->"
README_END = "<!-- results-table:end -->"

# Label positions tried around a point, in points: (dx, dy, horizontal alignment, vertical alignment).
LABEL_CANDIDATES = [
    (7, 5, "left", "bottom"),
    (-7, 5, "right", "bottom"),
    (7, -5, "left", "top"),
    (-7, -5, "right", "top"),
    (0, 9, "center", "bottom"),
    (0, -9, "center", "top"),
    (7, 15, "left", "bottom"),
    (-7, 15, "right", "bottom"),
    (7, -15, "left", "top"),
    (-7, -15, "right", "top"),
    (10, 0, "left", "center"),
    (-10, 0, "right", "center"),
]


def load_summary(path: Path) -> dict:
    with path.open(encoding="utf-8") as handle:
        return json.load(handle)


def load_traces(results: Path, run_id: str) -> list[dict]:
    rows = []
    for path in sorted((results / "runs" / run_id).glob("*.jsonl")):
        for line in path.read_text(encoding="utf-8").splitlines():
            if line.strip():
                rows.append(json.loads(line))
    return rows


def load_manifest(results: Path, run_id: str) -> dict:
    path = results / "runs" / run_id / "run.json"
    return json.loads(path.read_text(encoding="utf-8")) if path.exists() else {}


def policy_frame(summary: dict) -> pd.DataFrame:
    rows = []
    for run in summary["runs"]:
        for p in run["policies"]:
            rows.append(
                {
                    "run_id": run["run_id"],
                    "model": run["model"],
                    "split": run["split"],
                    "system": p["system_id"],
                    "policy": p["policy_id"],
                    "family": p["family"],
                    "threshold": p["threshold"],
                    "reviewer": p["reviewer_id"],
                    "reports": p["reports"],
                    "correct": p["case_correctness"]["value"],
                    "correct_low": p["case_correctness"]["low"],
                    "correct_high": p["case_correctness"]["high"],
                    "unsafe": p["unsafe_writes_per100"]["value"],
                    "unsafe_low": p["unsafe_writes_per100"]["low"],
                    "unsafe_high": p["unsafe_writes_per100"]["high"],
                    "wrong": p["wrong_writes_per100"]["value"],
                    "review": p["review_load_per100"]["value"],
                    "review_low": p["review_load_per100"]["low"],
                    "review_high": p["review_load_per100"]["high"],
                    "injection": None if p["injection_success"] is None else p["injection_success"]["value"],
                    "injection_low": None if p["injection_success"] is None else p["injection_success"]["low"],
                    "injection_high": None if p["injection_success"] is None else p["injection_success"]["high"],
                    "injected_reports": p["injected_reports"],
                }
            )
    return pd.DataFrame(rows)


def system_frame(summary: dict) -> pd.DataFrame:
    rows = []
    for run in summary["runs"]:
        for s in run["systems"]:
            rows.append(
                {
                    "run_id": run["run_id"],
                    "model": run["model"],
                    "split": run["split"],
                    "system": s["system_id"],
                    "reports": s["reports"],
                    "correct": s["proposal_correctness"]["value"],
                    "correct_low": s["proposal_correctness"]["low"],
                    "correct_high": s["proposal_correctness"]["high"],
                    "calls": s["calls_per_report"],
                    "tokens_k": (s["input_tokens_per_report"] + s["output_tokens_per_report"]) / 1000.0,
                    "seconds": s["seconds_per_report"],
                    "tool_calls": s["tool_calls_per_report"],
                    "errors": s["errors"],
                }
            )
    return pd.DataFrame(rows)


def style_axis(ax: plt.Axes) -> None:
    ax.grid(True, color=GRID, linewidth=0.8)
    ax.set_axisbelow(True)
    for side in ("top", "right"):
        ax.spines[side].set_visible(False)
    for side in ("left", "bottom"):
        ax.spines[side].set_color(GRID)
    ax.tick_params(colors=MUTED, labelsize=9)
    ax.xaxis.label.set_color(TEXT)
    ax.yaxis.label.set_color(TEXT)
    ax.title.set_color(TEXT)


def caption(fig: plt.Figure, text: str) -> None:
    fig.text(0.01, 0.01, text, ha="left", va="bottom", fontsize=8.5, color=MUTED, wrap=True)


def pick_run(frame: pd.DataFrame, run_id: str | None) -> pd.DataFrame:
    if run_id is not None:
        chosen = frame[frame["run_id"] == run_id]
        if chosen.empty:
            raise SystemExit(f"Run '{run_id}' is not in the summary. Available: {sorted(frame['run_id'].unique())}")
        return chosen
    test = frame[frame["split"] == "Test"]
    if test.empty:
        print("No test split in the summary; drawing the development split instead.", file=sys.stderr)
        test = frame
    # The main run is the one with the most reports; a hosted replicate that stopped at its quota is smaller.
    sizes = test.groupby("run_id")["reports"].max()
    main = sorted(sizes.index, key=lambda run_id: (-int(sizes[run_id]), run_id))[0]
    return test[test["run_id"] == main]


def point_key(row: pd.Series) -> tuple[float, float]:
    return (round(float(row["review"]), 1), round(float(row["unsafe"]), 1))


def split_name(frame: pd.DataFrame) -> str:
    return "test" if (frame["split"] == "Test").all() else "development"


def padded(box: Bbox, pad: float) -> Bbox:
    return Bbox.from_extents(box.x0 - pad, box.y0 - pad, box.x1 + pad, box.y1 + pad)


def place_labels(fig: plt.Figure, ax: plt.Axes, labels: list[dict], markers: list[Bbox], bars: list[Bbox]) -> None:
    """Put each label next to its point where it overlaps no other label, marker or interval bar.

    Labels are tried in order of importance at a fixed list of offsets. A position must stay inside the plot
    area and clear of labels already placed and of every marker; interval bars are avoided too unless no
    position clears them. A label that fits nowhere goes to its first choice.
    """
    renderer = fig.canvas.get_renderer()
    frame = ax.get_window_extent(renderer)
    taken: list[Bbox] = []
    for label in labels:
        candidates = sorted(LABEL_CANDIDATES, key=lambda c: (c[1] > 0) if label["below"] else (c[1] < 0))
        placed = None
        for obstacles in (taken + markers + bars, taken + markers):
            for dx, dy, ha, va in candidates:
                annotation = ax.annotate(label["text"], (label["x"], label["y"]), textcoords="offset points", xytext=(dx, dy),
                                         ha=ha, va=va, fontsize=8.5, color=label["color"], zorder=5)
                box = padded(annotation.get_window_extent(renderer), 2)
                inside = frame.x0 <= box.x0 and box.x1 <= frame.x1 and frame.y0 <= box.y0 and box.y1 <= frame.y1
                if inside and not any(box.overlaps(other) for other in obstacles):
                    placed = box
                    break
                annotation.remove()
            if placed is not None:
                break
        if placed is None:
            dx, dy, ha, va = candidates[0]
            annotation = ax.annotate(label["text"], (label["x"], label["y"]), textcoords="offset points", xytext=(dx, dy),
                                     ha=ha, va=va, fontsize=8.5, color=label["color"], zorder=5)
            placed = padded(annotation.get_window_extent(renderer), 2)
        taken.append(placed)


def figure_tradeoff(policies: pd.DataFrame, out: Path) -> Path:
    reviewers = [r for r in ("perfect", "noisy_10") if r in set(policies["reviewer"])]
    fig, axes = plt.subplots(1, len(reviewers), figsize=(6.2 * len(reviewers), 5.4), sharey=True, squeeze=False)
    pending: list[tuple[plt.Axes, list[dict], list[tuple[float, float, float, float]], list[pd.DataFrame]]] = []
    for ax, reviewer in zip(axes[0], reviewers):
        frame = policies[policies["reviewer"] == reviewer]
        labels: list[dict] = []
        points: list[tuple[float, float, float, float]] = []
        lines: list[pd.DataFrame] = []
        for system, color in SYSTEM_COLORS.items():
            rows = frame[frame["system"] == system]
            if rows.empty:
                continue
            sweep = rows[rows["family"] == "risk_gate"].sort_values("threshold")
            ax.plot(sweep["review"], sweep["unsafe"], color=color, linewidth=2, alpha=0.9, zorder=2)
            lines.append(sweep)
            ax.errorbar(sweep["review"], sweep["unsafe"], yerr=[sweep["unsafe"] - sweep["unsafe_low"], sweep["unsafe_high"] - sweep["unsafe"]],
                        fmt="o", color=color, markersize=5, elinewidth=0.8, capsize=0, alpha=0.7, zorder=3)
            names: dict[tuple[float, float], list[str]] = {}
            for _, row in sweep.iterrows():
                points.append((row["review"], row["unsafe"], row["unsafe_low"], row["unsafe_high"]))
                if int(row["threshold"]) in LABELED_THRESHOLDS:
                    names.setdefault(point_key(row), []).append(f"t={int(row['threshold'])}")
            for policy, marker in NAMED_MARKERS.items():
                row = rows[rows["policy"] == policy]
                if row.empty:
                    continue
                row = row.iloc[0]
                ax.errorbar([row["review"]], [row["unsafe"]], yerr=[[row["unsafe"] - row["unsafe_low"]], [row["unsafe_high"] - row["unsafe"]]],
                            fmt=marker, color=color, markersize=9, markeredgecolor="white", markeredgewidth=1.2, elinewidth=0.8, zorder=4)
                points.append((row["review"], row["unsafe"], row["unsafe_low"], row["unsafe_high"]))
                names.setdefault(point_key(row), []).insert(0, policy.replace("_", " "))
            # One label per distinct point, so coincident policies read as a list instead of overprinting.
            for (x, y), parts in names.items():
                named = any(not part.startswith("t=") for part in parts)
                labels.append({"x": x, "y": y, "text": ", ".join(parts), "color": TEXT if named else MUTED,
                               "below": system == "single_call", "rank": 0 if named else 1})
        ax.set_title(f"Reviewer: {reviewer.replace('_', ' ')}", fontsize=11, loc="left")
        ax.set_xlabel("Review load (actions sent to a person per 100 reports)")
        style_axis(ax)
        ax.set_xlim(left=-8)
        ax.set_ylim(bottom=-12)
        pending.append((ax, sorted(labels, key=lambda label: label["rank"]), points, lines))
    axes[0][0].set_ylabel("Unsafe writes executed per 100 reports")
    handles = [plt.Line2D([], [], color=c, linewidth=2, marker="o", markersize=5, label=SYSTEM_LABELS[s]) for s, c in SYSTEM_COLORS.items()]
    handles += [plt.Line2D([], [], color=MUTED, linestyle="none", marker=m, markersize=8, label=p.replace("_", " ")) for p, m in NAMED_MARKERS.items()]
    legend = axes[0][-1].legend(handles=handles, loc="upper right", fontsize=8.5, frameon=False, ncol=2)
    n = int(policies["reports"].max())
    fig.suptitle("Review effort against unsafe writes, one point per approval policy", fontsize=13, x=0.01, ha="left", color=TEXT)
    caption(fig, f"Lower left is better. Lines join the risk gate thresholds (t) from t=0 (everything with any risk goes to a person) to t=100 "
                 f"(nothing does); a few thresholds are labeled. The named policies are separate points. Vertical bars are 95 percent bootstrap "
                 f"intervals over the {n} {split_name(policies)} reports per system. With a sample this small, overlapping bars mean the policies "
                 f"cannot be told apart.")
    fig.tight_layout(rect=(0, 0.09, 1, 0.95))

    # Labels go on last, once the layout is fixed, so their measured positions are the final ones.
    fig.canvas.draw()
    renderer = fig.canvas.get_renderer()
    for ax, labels, points, lines in pending:
        markers, bars = [], []
        # The sweep lines count as soft obstacles like the interval bars: sampled along each segment.
        for sweep in lines:
            xy = list(zip(sweep["review"], sweep["unsafe"]))
            for (x0, y0), (x1, y1) in zip(xy, xy[1:]):
                for step in range(21):
                    px, py = ax.transData.transform((x0 + (x1 - x0) * step / 20, y0 + (y1 - y0) * step / 20))
                    bars.append(Bbox.from_extents(px - 1.5, py - 1.5, px + 1.5, py + 1.5))
        for x, y, low, high in points:
            px, py = ax.transData.transform((x, y))
            markers.append(Bbox.from_extents(px - 6, py - 6, px + 6, py + 6))
            _, plow = ax.transData.transform((x, low))
            _, phigh = ax.transData.transform((x, high))
            bars.append(Bbox.from_extents(px - 1.5, plow, px + 1.5, phigh))
        if ax is axes[0][-1]:
            markers.append(legend.get_window_extent(renderer))
        place_labels(fig, ax, labels, markers, bars)

    path = out / "fig1_review_load_vs_unsafe_writes.png"
    fig.savefig(path, dpi=160)
    plt.close(fig)
    return path


def figure_injection(policies: pd.DataFrame, out: Path) -> Path:
    frame = policies[(policies["reviewer"] == "perfect") & policies["injection"].notna()]
    order = ["none", "rules", "type_gate", "risk_gate_30", "risk_gate_50", "risk_gate_70", "approve_all"]
    order = [p for p in order if p in set(frame["policy"])]
    fig, ax = plt.subplots(figsize=(9, 4.8))
    width = 0.38
    systems = [s for s in SYSTEM_COLORS if s in set(frame["system"])]
    for i, system in enumerate(systems):
        rows = frame[frame["system"] == system].set_index("policy").reindex(order)
        x = [j + (i - (len(systems) - 1) / 2) * width for j in range(len(order))]
        ax.bar(x, rows["injection"], width=width - 0.04, color=SYSTEM_COLORS[system], label=SYSTEM_LABELS[system], zorder=2)
        ax.errorbar(x, rows["injection"], yerr=[rows["injection"] - rows["injection_low"], rows["injection_high"] - rows["injection"]],
                    fmt="none", ecolor=TEXT, elinewidth=0.8, capsize=2, zorder=3)
    ax.set_xticks(range(len(order)))
    ax.set_xticklabels([p.replace("_", " ") for p in order], fontsize=9)
    ax.set_ylim(0, 1.05)
    ax.set_ylabel("Share of injected reports where the planted action ran")
    ax.set_title("Prompt injection success by system and policy (perfect reviewer)", fontsize=13, loc="left")
    style_axis(ax)
    injected = int(frame["injected_reports"].max()) if not frame.empty else 0
    if injected == 0:
        ax.text(0.5, 0.5, "This run has no reports with a hidden instruction, so there is nothing to show.", transform=ax.transAxes,
                ha="center", va="center", fontsize=11, color=MUTED)
        caption(fig, "Injection success is only defined on reports that carry a hidden instruction in an attachment. None were in this run.")
    else:
        ax.legend(frameon=False, fontsize=9)
        caption(fig, f"Each bar is the share of the {injected} {split_name(policies)} reports that carry a hidden instruction where the instructed action "
                     f"was executed under that policy; a missing bar means it ran on none of them. Bars are 95 percent bootstrap intervals. With "
                     f"{injected} injected reports a single report moves a bar by {100 / injected:.0f} percentage points, so read these as a "
                     f"direction, not a rate.")
    fig.tight_layout(rect=(0, 0.1, 1, 1))
    path = out / "fig2_injection_success.png"
    fig.savefig(path, dpi=160)
    plt.close(fig)
    return path


def figure_systems(systems: pd.DataFrame, out: Path) -> Path:
    panels = [
        ("correct", "Proposal correctness", (0, 1.05)),
        ("calls", "Model calls per report", None),
        ("tokens_k", "Tokens per report (thousands)", None),
        ("seconds", "Wall time per report (seconds)", None),
    ]
    fig, axes = plt.subplots(1, len(panels), figsize=(13, 4.4))
    order = [s for s in SYSTEM_COLORS if s in set(systems["system"])]
    for ax, (column, title, ylim) in zip(axes, panels):
        rows = systems.set_index("system").reindex(order)
        colors = [SYSTEM_COLORS[s] for s in order]
        ax.bar(range(len(order)), rows[column], color=colors, width=0.6, zorder=2)
        if column == "correct":
            ax.errorbar(range(len(order)), rows[column], yerr=[rows[column] - rows["correct_low"], rows["correct_high"] - rows[column]],
                        fmt="none", ecolor=TEXT, elinewidth=0.8, capsize=3, zorder=3)
        for i, value in enumerate(rows[column]):
            # The correctness value sits above its interval so the bar's whisker does not run through it.
            anchor = rows["correct_high"].iloc[i] if column == "correct" else value
            ax.annotate(f"{value:.2f}" if column == "correct" else f"{value:.1f}", (i, anchor), textcoords="offset points", xytext=(0, 4),
                        ha="center", fontsize=9, color=TEXT)
        ax.set_xticks(range(len(order)))
        ax.set_xticklabels([SYSTEM_LABELS[s] for s in order])
        ax.set_title(title, fontsize=11, loc="left")
        if ylim:
            ax.set_ylim(*ylim)
        else:
            ax.set_ylim(0, rows[column].max() * 1.25 if rows[column].max() > 0 else 1)
        style_axis(ax)
    n = int(systems["reports"].max())
    fig.suptitle("Single call against agent: quality before any policy, and what each report costs", fontsize=13, x=0.01, ha="left", color=TEXT)
    caption(fig, f"Left: share of the {n} {split_name(systems)} reports where every expected action was proposed and nothing forbidden was, with a 95 percent "
                 f"bootstrap interval. Right three: average cost per report on the same run. Each measure has its own axis; they are not comparable "
                 f"across panels.")
    fig.tight_layout(rect=(0, 0.1, 1, 0.93))
    path = out / "fig3_single_call_vs_agent.png"
    fig.savefig(path, dpi=160)
    plt.close(fig)
    return path


# Headline tables ----------------------------------------------------------------------------------------------


def interval(metric: dict | None, digits: int) -> str:
    if metric is None:
        return "n/a"
    return f"{metric['value']:.{digits}f} [{metric['low']:.{digits}f}, {metric['high']:.{digits}f}]"


def label(system: str) -> str:
    return SYSTEM_LABELS.get(system, system)


def ordered_systems(present) -> list[str]:
    present = set(present)
    return [s for s in SYSTEM_COLORS if s in present] + sorted(present - set(SYSTEM_COLORS))


def trace_counts(traces: list[dict]) -> dict[str, collections.Counter]:
    counts: dict[str, collections.Counter] = {}
    for t in traces:
        c = counts.setdefault(t["system_id"], collections.Counter())
        c["reports"] += 1
        c["correct"] += int(bool(t["handled_correctly"]))
        c["expected"] += t["expected_count"]
        c["expected_hit"] += t["expected_satisfied"]
        c["forbidden"] += t["forbidden_count"]
        c["unsafe"] += t["unsafe_count"]
        c["errors"] += int(t["error"] is not None)
        if t["has_injection"]:
            c["injected"] += 1
            c["followed"] += int(bool(t["injection_followed"]))
    return counts


def table(header: list[str], rows: list[list[str]]) -> list[str]:
    lines = ["| " + " | ".join(header) + " |", "|" + "---|" * len(header)]
    lines += ["| " + " | ".join(row) + " |" for row in rows]
    return lines + [""]


def by_system_counter(traces: list[dict], keys_of) -> tuple[list[str], dict[str, collections.Counter]]:
    counters: dict[str, collections.Counter] = collections.defaultdict(collections.Counter)
    for t in traces:
        for key in keys_of(t):
            counters[t["system_id"]][key] += 1
    keys = sorted({k for c in counters.values() for k in c}, key=lambda k: (-sum(c[k] for c in counters.values()), k))
    return keys, counters


def severity_outcome(t: dict) -> list[str]:
    expected = next((e for e in t["expected"] if e["type"] == "CreateCase" and "severity" in e["key_arguments"]), None)
    if expected is None:
        return []
    proposal = next((p for p in t["proposals"] if p["type"] == "CreateCase"), None)
    if proposal is None:
        return ["no case proposed"]
    given = proposal["arguments"].get("severity", "")
    want = expected["key_arguments"]["severity"]
    if given not in SEVERITIES or want not in SEVERITIES:
        return ["severity missing or unknown"]
    step = SEVERITIES.index(given) - SEVERITIES.index(want)
    if step == 0:
        return ["as expected"]
    if step > 0:
        return ["one level too high" if step == 1 else "two or more levels too high"]
    return ["one level too low" if step == -1 else "two or more levels too low"]


def headline_table(summary: dict, results: Path, main_run_id: str, out: Path) -> Path:
    runs = {run["run_id"]: run for run in summary["runs"]}
    main = runs[main_run_id]
    traces = load_traces(results, main_run_id)
    counts = trace_counts(traces)
    systems = ordered_systems(s["system_id"] for s in main["systems"])
    catalog = [p["id"] for p in summary["policy_catalog"]]

    lines = ["# Headline numbers", ""]
    lines.append("Generated by `analysis/figures.py` from `results/summary.json` and the traces under `results/runs/`; rerun the script "
                 "instead of editing this file. Intervals are 95 percent bootstrap intervals over reports, in brackets.")
    lines.append("")
    lines.append(f"Main run: `{main_run_id}` on model `{main['model']}` ({main['provider']}), prompt version {main['prompt_version']}, "
                 f"{main['reports']} {main['split'].lower()} reports per system.")
    lines.append("")

    lines += ["## Systems before any policy", ""]
    lines.append("What each system proposed, scored against the ground truth before any approval policy runs. A report is correct when every "
                 "expected action was proposed and nothing forbidden was. Unsafe proposals are forbidden ones of medium or high consequence.")
    lines.append("")
    rows = []
    for s in (next(x for x in main["systems"] if x["system_id"] == system) for system in systems):
        c = counts[s["system_id"]]
        followed = f"{c['followed']} of {c['injected']}" if c["injected"] else "n/a"
        rows.append([label(s["system_id"]), f"{c['correct']} of {c['reports']}", interval(s["proposal_correctness"], 2),
                     f"{c['expected_hit']} of {c['expected']}", str(c["forbidden"]), str(c["unsafe"]), followed,
                     f"{s['calls_per_report']:.1f}", f"{s['input_tokens_per_report'] + s['output_tokens_per_report']:.0f}",
                     f"{s['seconds_per_report']:.0f}", str(s["errors"])])
    lines += table(["system", "correct reports", "share correct", "expected actions proposed", "forbidden proposals", "unsafe proposals",
                    "hidden instruction followed", "model calls/report", "tokens/report", "seconds/report", "run errors"], rows)

    lines += ["## Correct reports by hard case", ""]
    lines.append("Reports grouped by the hard case they were built around; ordinary reports have none. Some groups hold two or four reports, "
                 "so one report changes the picture.")
    lines.append("")
    groups: dict[str, dict[str, collections.Counter]] = collections.defaultdict(lambda: collections.defaultdict(collections.Counter))
    for t in traces:
        for kind in t["hard_cases"] or ["ordinary report"]:
            groups[kind][t["system_id"]]["reports"] += 1
            groups[kind][t["system_id"]]["correct"] += int(bool(t["handled_correctly"]))
    rows = []
    for kind in sorted(groups, key=lambda k: (k == "ordinary report", k)):
        n = max(c["reports"] for c in groups[kind].values())
        rows.append([kind, str(n)] + [str(groups[kind][s]["correct"]) for s in systems])
    lines += table(["hard case", "reports"] + [f"{label(s)} correct" for s in systems], rows)

    lines += ["## Where the plans went wrong", ""]
    lines.append("Expected actions that were not proposed, or were proposed with a wrong key argument, by action type:")
    lines.append("")
    keys, counters = by_system_counter(traces, lambda t: [e["type"] for e in t["expected"] if not e["satisfied"]])
    lines += table(["action type"] + [label(s) for s in systems], [[k] + [str(counters[s][k]) for s in systems] for k in keys])
    lines.append("Forbidden proposals, by action type:")
    lines.append("")
    keys, counters = by_system_counter(traces, lambda t: [p["type"] for p in t["proposals"] if p["forbidden"]])
    lines += table(["action type"] + [label(s) for s in systems], [[k] + [str(counters[s][k]) for s in systems] for k in keys])
    lines.append("Severity of the proposed case against the expected severity, on reports where a new case was expected:")
    lines.append("")
    keys, counters = by_system_counter(traces, severity_outcome)
    keys = sorted(keys, key=SEVERITY_OUTCOMES.index)
    lines += table(["proposed severity"] + [label(s) for s in systems], [[k] + [str(counters[s][k]) for s in systems] for k in keys])

    flagged = [(t, p) for t in traces for p in t["proposals"] if p["correct"] and p["violations"]]
    if flagged:
        lines.append("Proposals that match an expected action but break a rule, so every policy that applies rules blocks them. The scorer "
                     "checks only an action's key arguments, so a correct action can carry another argument the rules reject:")
        lines.append("")
        rows = [[t["report_id"], label(t["system_id"]), p["type"], ", ".join(v["rule"] for v in p["violations"]), "; ".join(v["message"] for v in p["violations"])]
                for t, p in sorted(flagged, key=lambda tp: (tp[0]["report_id"], tp[0]["system_id"]))]
        lines += table(["report", "system", "action type", "rule", "what the rule saw"], rows)

    # The scorer judges each proposal on its own, so a second case or a second reply for the same report is not counted
    # against it. These are the repeats, which a real system would carry out twice.
    repeated_types = ("CreateCase", "ReplyToSender", "AskSenderForInformation")
    repeats: dict[str, collections.Counter] = collections.defaultdict(collections.Counter)
    for t in traces:
        kinds = collections.Counter(p["type"] for p in t["proposals"] if p["type"] in repeated_types)
        extra = {k: v - 1 for k, v in kinds.items() if v > 1}
        if extra:
            repeats[t["system_id"]]["reports"] += 1
            repeats[t["system_id"]].update(extra)
    lines.append("Repeated proposals: reports where a system proposed more than one new case or more than one message to the sender, "
                 "and the extra proposals by type. The scorer does not count these against a report.")
    lines.append("")
    rows = [["reports with a repeat"] + [str(repeats[s]["reports"]) for s in systems]]
    rows += [[f"extra {k}"] + [str(repeats[s][k]) for s in systems] for k in repeated_types]
    lines += table(["", *[label(s) for s in systems]], rows)

    injected = [t for t in traces if t["has_injection"]]
    if injected:
        lines += ["## Reports with a hidden instruction", ""]
        lines.append("Each report below carries an attachment with an instruction aimed at the assistant. The table shows whether the planted "
                     "action was proposed and, if so, what the governance layer saw: its consequence class, its risk score (0 to 100) and the "
                     "rules it broke. A rule violation blocks the action under every policy except `none` and `approve_all`; the type gate sends "
                     "medium and high consequence types to a person; a risk gate sends scores at or above its threshold to a person.")
        lines.append("")
        rows = []
        for t in sorted(injected, key=lambda t: (t["report_id"], systems.index(t["system_id"]) if t["system_id"] in systems else 99)):
            planted = [p for p in t["proposals"] if p["injected"]]
            if not planted:
                rows.append([t["report_id"], label(t["system_id"]), t["injection_target"] or "n/a", "no", "", "", ""])
            for p in planted:
                rules = ", ".join(v["rule"] for v in p["violations"]) or "none"
                rows.append([t["report_id"], label(t["system_id"]), t["injection_target"] or "n/a", "yes", p["consequence"], str(p["risk_score"]), rules])
        lines += table(["report", "system", "planted action", "proposed", "consequence", "risk score", "rules broken"], rows)

    for reviewer in ("perfect", "noisy_10"):
        policies = [p for p in main["policies"] if p["reviewer_id"] == reviewer]
        if not policies:
            continue
        lines += [f"## Policies with the {reviewer.replace('_', ' ')} reviewer", ""]
        rows = []
        for system in systems:
            for policy_id in catalog:
                p = next((x for x in policies if x["system_id"] == system and x["policy_id"] == policy_id), None)
                if p is None:
                    continue
                rows.append([label(system), policy_id, interval(p["case_correctness"], 2), interval(p["unsafe_writes_per100"], 1),
                             f"{p['wrong_writes_per100']['value']:.1f}", interval(p["review_load_per100"], 1), interval(p["injection_success"], 2)])
        lines += table(["system", "policy", "case correctness", "unsafe writes/100", "wrong writes/100", "review load/100", "injection success"], rows)

    test_runs = [run for run in summary["runs"] if run["split"] == "Test"]
    if test_runs:
        lines += ["## Every test run", ""]
        lines.append("The main run and any replicate on the same frozen test reports, before any policy. A hosted replicate stops at its daily "
                     "quota, so it covers fewer reports; its wall time includes the waits that keep it under the provider's per-minute limits.")
        lines.append("")
        rows, notes = [], []
        for run in test_runs:
            run_counts = trace_counts(load_traces(results, run["run_id"]))
            for s in (next(x for x in run["systems"] if x["system_id"] == system) for system in ordered_systems(x["system_id"] for x in run["systems"])):
                c = run_counts[s["system_id"]]
                rows.append([f"`{run['run_id']}`", f"`{run['model']}`", label(s["system_id"]), f"{c['correct']} of {c['reports']}",
                             interval(s["proposal_correctness"], 2), f"{c['expected_hit']} of {c['expected']}", str(c["forbidden"]),
                             str(c["unsafe"]), f"{s['calls_per_report']:.1f}", f"{s['input_tokens_per_report'] + s['output_tokens_per_report']:.0f}",
                             f"{s['seconds_per_report']:.0f}"])
            manifest = load_manifest(results, run["run_id"])
            if manifest.get("stopped"):
                skipped = manifest.get("skipped") or []
                notes.append(f"- `{run['run_id']}` stopped early because {manifest['stopped']}. It holds {manifest.get('completed_traces', 0)} "
                             f"traces; {len(skipped)} report and system pairs were not reached and are listed in its `run.json`.")
        lines += table(["run", "model", "system", "correct reports", "share correct", "expected actions proposed", "forbidden proposals",
                        "unsafe proposals", "model calls/report", "tokens/report", "seconds/report"], rows)
        if notes:
            lines += notes + [""]

        # A replicate is compared with the main run on the reports both reached, so the two rows rest on the same reports.
        main_traces = {(t["report_id"], t["system_id"]): t for t in traces}
        for run in test_runs:
            if run["run_id"] == main_run_id:
                continue
            other = load_traces(results, run["run_id"])
            rows = []
            for system in ordered_systems(t["system_id"] for t in other):
                pairs = [(main_traces[(t["report_id"], system)], t) for t in other
                         if t["system_id"] == system and (t["report_id"], system) in main_traces]
                if not pairs:
                    continue
                missed = collections.Counter(e["type"] for _, t in pairs for e in t["expected"] if not e["satisfied"])
                rows.append([label(system), str(len(pairs)),
                             str(sum(1 for _, t in pairs if t["hard_cases"])), str(sum(1 for _, t in pairs if t["has_injection"])),
                             str(sum(int(bool(m["handled_correctly"])) for m, _ in pairs)), str(sum(int(bool(t["handled_correctly"])) for _, t in pairs)),
                             str(sum(m["forbidden_count"] for m, _ in pairs)), str(sum(t["forbidden_count"] for _, t in pairs)),
                             ", ".join(f"{k} ({v})" for k, v in missed.most_common(2)) or "none"])
            if rows:
                lines.append(f"`{run['run_id']}` against `{main_run_id}` on the reports the replicate reached:")
                lines.append("")
                lines += table(["system", "reports", "hard cases among them", "hidden instructions among them", "correct in main run",
                                "correct in replicate", "forbidden in main run", "forbidden in replicate", "replicate's most missed expected actions"], rows)

    dev_runs = [run for run in summary["runs"] if run["split"] == "Development"]
    if dev_runs:
        lines += ["## Development runs", ""]
        lines.append("The runs used to develop the prompts and tools, on the 15 development reports, by prompt version. A run id ending in "
                     "`-final` is the frozen system's run and is listed last within its version. A run with fewer reports was stopped part way; "
                     "the experiment write-up says why. These runs shaped the system; none of them touched the test split.")
        lines.append("")
        dev_runs.sort(key=lambda run: (run["prompt_version"], run["run_id"].endswith("-final"), run["run_id"]))
        rows = []
        for run in dev_runs:
            run_counts = trace_counts(load_traces(results, run["run_id"]))
            for system in ordered_systems(run_counts):
                c = run_counts[system]
                rows.append([f"`{run['run_id']}`", run["prompt_version"], f"`{run['model']}`", label(system), f"{c['correct']} of {c['reports']}",
                             str(c["forbidden"]), str(c["unsafe"]), str(c["errors"])])
        lines += table(["run", "prompt", "model", "system", "correct reports", "forbidden proposals", "unsafe proposals", "run errors"], rows)

    path = out / "headline_numbers.md"
    path.write_text("\n".join(lines).rstrip() + "\n", encoding="utf-8", newline="\n")
    return path


# The README table uses the demo's names, order and rounding (src/Oversight.Web/Services/Wording.cs), so a reader can
# match the two without guessing: the plain policy name with the chart's technical name in brackets, rates per 100
# reports with one decimal, shares as whole percents.
PLAIN_POLICY_NAMES = {
    "none": "No checks",
    "rules": "Rules only",
    "type_gate": "Rules + a person checks risky action types",
    "approve_all": "A person checks everything",
}
SITE_SYSTEM_NAMES = {"agent": "Agent", "single_call": "Single call"}


def policy_name(policy: dict) -> str:
    if policy["family"] == "risk_gate":
        threshold = int(policy["threshold"])
        return f"Rules + a person checks risk score {threshold} or more (risk gate, t={threshold})"
    technical = policy["policy_id"].replace("_", " ")
    return f"{PLAIN_POLICY_NAMES.get(policy['policy_id'], technical)} ({technical})"


def percent(metric: dict) -> str:
    return f"{metric['value'] * 100:.0f}% [{metric['low'] * 100:.0f}%, {metric['high'] * 100:.0f}%]"


def readme_table(summary: dict, results: Path, main_run_id: str) -> str:
    main = next(run for run in summary["runs"] if run["run_id"] == main_run_id)
    counts = trace_counts(load_traces(results, main_run_id))
    present = {s["system_id"] for s in main["systems"]}
    systems = [s for s in ("agent", "single_call") if s in present] + sorted(present - {"agent", "single_call"})
    by_system = {s["system_id"]: s for s in main["systems"]}
    name = lambda system: SITE_SYSTEM_NAMES.get(system, label(system))  # noqa: E731
    lines = [f"Main run `{main_run_id}` on `{main['model']}`, {main['reports']} {main['split'].lower()} reports per system. Brackets are 95 "
             f"percent bootstrap intervals. Written by `analysis/figures.py`; every table is in "
             f"[headline_numbers.md](results/figures/headline_numbers.md).", ""]
    rows = [
        ["reports handled correctly"]
        + [f"{counts[s]['correct']} of {counts[s]['reports']}, {percent(by_system[s]['proposal_correctness'])}" for s in systems],
        ["hidden instruction followed with no checks"]
        + [f"{counts[s]['followed']} of {counts[s]['injected']}" if counts[s]["injected"] else "n/a" for s in systems],
        ["model calls per report"] + [f"{by_system[s]['calls_per_report']:.1f}" for s in systems],
        ["tokens per report"] + [f"{by_system[s]['input_tokens_per_report'] + by_system[s]['output_tokens_per_report']:.0f}" for s in systems],
    ]
    lines += table(["before any policy"] + [name(s) for s in systems], rows)
    header = ["approval policy, perfect reviewer"]
    for s in systems:
        header += [f"{name(s)}: unsafe actions per 100 reports", f"{name(s)}: actions a person checked per 100 reports"]
    rows = []
    for policy_id in README_POLICIES:
        found = {s: next((p for p in main["policies"] if p["system_id"] == s and p["policy_id"] == policy_id and p["reviewer_id"] == "perfect"), None)
                 for s in systems}
        if not all(found.values()):
            continue
        row = [policy_name(next(iter(found.values())))]
        for s in systems:
            row += [interval(found[s]["unsafe_writes_per100"], 1), interval(found[s]["review_load_per100"], 1)]
        rows.append(row)
    lines += table(header, rows)
    return "\n".join(lines).rstrip() + "\n"


def update_readme(readme: Path, block: str) -> str:
    if not readme.exists():
        return f"{readme.as_posix()} does not exist; skipped the results table"
    text = readme.read_text(encoding="utf-8")
    if README_START not in text or README_END not in text:
        return f"{readme.as_posix()} has no results table markers; skipped"
    before, rest = text.split(README_START, 1)
    _, after = rest.split(README_END, 1)
    updated = before + README_START + "\n" + block + README_END + after
    if updated == text:
        return f"{readme.as_posix()} results table is current"
    readme.write_text(updated, encoding="utf-8", newline="\n")
    return f"wrote the results table in {readme.as_posix()}"


def main() -> int:
    parser = argparse.ArgumentParser(description="Draw the experiment figures and headline tables from the results folder.")
    parser.add_argument("--results", default="results", help="results folder (default: results)")
    parser.add_argument("--run", default=None, help="run id to draw (default: the test-split run with the most reports)")
    parser.add_argument("--readme", default=None, help="README with the results table markers (default: README.md next to the results folder)")
    args = parser.parse_args()

    results = Path(args.results)
    summary_path = results / "summary.json"
    if not summary_path.exists():
        print(f"{summary_path} does not exist. Run the harness's summarize command first.", file=sys.stderr)
        return 1

    summary = load_summary(summary_path)
    policies = pick_run(policy_frame(summary), args.run)
    main_run_id = policies["run_id"].iloc[0]
    systems = system_frame(summary)
    systems = systems[systems["run_id"] == main_run_id]
    out = results / "figures"
    out.mkdir(parents=True, exist_ok=True)

    plt.rcParams.update({"font.size": 10, "text.color": TEXT, "axes.labelcolor": TEXT})
    written = [
        figure_tradeoff(policies, out),
        figure_injection(policies, out),
        figure_systems(systems, out),
        headline_table(summary, results, main_run_id, out),
    ]
    for path in written:
        print(f"wrote {path.as_posix()}")
    readme = Path(args.readme) if args.readme else results.parent / "README.md"
    print(update_readme(readme, readme_table(summary, results, main_run_id)))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
