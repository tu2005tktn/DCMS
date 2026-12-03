"""Generate DCMS clinical swimlane diagrams (.drawio): common flow WF0 and service groups A-E.

Usage: python gen_swimlanes.py
Spec: ../../CLINICAL-WORKFLOW-SWIMLANES.vi.md. Edit this script, not the .drawio files.

Before writing, the script checks and stops on any failure:
- actors: every lane is an actor of ../../USE-CASE-CATALOG.md or the DCMS system lane; every task names its
  use case(s); the lane's actor is an actor or secondary actor of each of them (or the actor's own row names
  the use case); a system step must follow directly from an actor step of the same use case;
- coverage: every service in DevelopmentTreatmentCatalogSeeder.cs belongs to exactly one group, every
  group name exists in the seeder, and every step of the 17 sample plans has a group;
- flow: unique ids, no overlapping cells, edges between known nodes, every node reachable from a start,
  every non-end node has an outgoing edge, every decision has >= 2 labelled branches, group diagrams end
  only in the standard outcomes, and every link event (circled number) has one catch and >= 1 throw;
- drawing: each edge is routed here as an orthogonal polyline; no edge passes through a node or an
  event label, and no two edges share a segment unless they lead to the same node.
"""
import heapq
import re
import sys
import textwrap
import xml.etree.ElementTree as ET
from collections import deque
from pathlib import Path

HERE = Path(__file__).resolve().parent
CATALOG = HERE.parents[1] / "USE-CASE-CATALOG.md"
SEEDER = HERE.parents[3] / "backend/src/DCMS.Infrastructure/Features/Treatment/DevelopmentTreatmentCatalogSeeder.cs"

GROUPS = {
    "DAT_LICH": ("Appointment Booking, Reminders & No-Show Handling", []),
    "KHAM": ("Check-in, Examination & Disposition", [
        "Chụp phim panorama", "Chụp phim quanh chóp", "Chụp CT Cone Beam", "Tái khám"]),
    "DIEU_TRI": ("Service Sheet, Treatment Execution & Billing", []),
    "A": ("Group A – Preventive, Periodontics & Non-Invasive Cosmetic", [
        "Cạo vôi răng, đánh bóng", "Cạo vôi răng nhiều", "Bôi fluor", "Trám bít hố rãnh",
        "Điều trị ê buốt răng", "Nạo túi nha chu (túi không quá 5 mm)", "Tẩy trắng răng tại ghế",
        "Tẩy trắng răng tại nhà"]),
    "B": ("Group B – Restorative & Endodontics (Permanent & Primary Teeth)", [
        "Trám răng GIC", "Trám răng composite", "Trám composite thẩm mỹ răng trước", "Hàn cổ răng",
        "Đóng khe thưa bằng composite", "Mở tủy giảm đau", "Điều trị tủy răng 1 chân",
        "Điều trị tủy răng hàm nhỏ", "Điều trị tủy răng hàm lớn", "Chốt sợi, cùi giả", "Trám răng sữa",
        "Lấy tủy răng sữa và trám"]),
    "C": ("Group C – Minor Oral Surgery", [
        "Nhổ răng đơn giản", "Nhổ răng khôn hàm trên độ 1-2", "Nhổ răng khôn hàm dưới độ 1-2",
        "Nhổ răng sữa", "Cắt chỉ, tái khám sau nhổ", "Rạch dẫn lưu áp xe lợi",
        "Cắt lợi trùm, tạo hình lợi nhỏ"]),
    "D": ("Group D – Prosthodontics & Implantology", [
        "Mão răng sứ kim loại", "Mão răng sứ Titanium", "Mão răng toàn sứ Zirconia", "Mão răng Emax",
        "Cầu răng sứ kim loại", "Inlay/Onlay sứ", "Mặt dán sứ Veneer", "Hàm tháo lắp nhựa",
        "Hàm tháo lắp khung kim loại", "Tháo mão, phục hình tạm", "Lấy dấu, thử khung phục hình",
        "Gắn phục hình, giao hàm", "Cắm trụ Implant (ca đơn giản)", "Abutment Implant",
        "Mão răng trên Implant"]),
    "E": ("Group E – Basic Orthodontics", [
        "Niềng răng mắc cài kim loại (ca đơn giản)", "Tái khám siết niềng răng", "Hàm duy trì sau niềng"]),
}

# Lanes are actors of USE-CASE-CATALOG.md (checked), plus the DCMS system itself (SYSTEM_LANE) for what
# the system does on its own: the effect of an actor's command or a background job (System (Timer)).
# People or partners without an account (the patient at the chair, the dental lab) are not lanes.
LANES = {
    "PT": ("Patient", "incl. Guest online", "#f5f5f5", "#666666"),
    "CA": ("Clinic Assistant", "Reception / Assistant", "#e1d5e7", "#9673a6"),
    "DE": ("Dentist", "", "#dae8fc", "#6c8ebf"),
    "AI": ("AI Service", "ai-service", "#fff2cc", "#d6b656"),
    "PG": ("Payment Gateway", "PayOS", "#ffe6cc", "#d79b00"),
    "NS": ("Notification Service", "Push / In-app", "#fce5cd", "#b45f06"),
    "SY": ("DCMS System", "incl. System Timer", "#d5e8d4", "#82b366"),
}
SYSTEM_LANE = "SY"
# End events. Group diagrams use only the first four; all of them return to the common flow.
OUTCOMES = {
    "done": ("#d5e8d4", "#82b366"),    # ✔ Hoàn thành
    "next": ("#dae8fc", "#6c8ebf"),    # ⏭ Còn buổi
    "switch": ("#fff2cc", "#d6b656"),  # ⇄ Chuyển hướng
    "fail": ("#f8cecc", "#b85450"),    # ✖ Thất bại
    "stop": ("#eeeeee", "#666666"),    # kết thúc lượt (chỉ luồng chung)
}
GROUP_OUTCOMES = {"done", "next", "switch", "fail"}

HEAD, PAD, TOP = 40, 12, 50
GAP_X, GAP_Y = 38, 36               # compact spacing with clean corridors for multi-arrow routing
SIZES = {"wait": (38, 38), "task": (154, 76), "dec": (122, 76), "start": (38, 38), "end": (38, 38), "lout": (32, 32), "lin": (32, 32)}
EVENTS = {"start", "end", "wait"}   # circles with the label below; "wait" is an intermediate event
LINKS = {"lout", "lin"}             # link events: number inside the circle
LABEL_CHARS, LINE_H, EV_LABEL_W = 22, 13, 132
MARGIN, BEND, CROSS, OVERLAP = 6, 65, 30, 10 ** 6
SIDES = {"right": (1, 0.5, (1, 0)), "left": (0, 0.5, (-1, 0)), "top": (0.5, 0, (0, -1)), "bottom": (0.5, 1, (0, 1))}


class Diagram:
    def __init__(self, file, group, lanes, note):
        self.file, self.group, self.lanes, self.note = file, group, lanes, note
        self.nodes, self.edges = [], []

    def n(self, nid, lane, col, label, kind="task", row=0, outcome=None, uc=()):
        if kind in EVENTS:
            label = "<br>".join(w for part in label.split("<br>") for w in textwrap.wrap(part, LABEL_CHARS))
        ucs = (uc,) if isinstance(uc, str) else tuple(uc)
        self.nodes.append(dict(id=nid, lane=lane, col=col, row=row, label=label, kind=kind, outcome=outcome,
                               ucs=ucs))

    def link(self, nid, lane, col, number, kind, row=0):
        self.n(nid, lane, col, number, kind, row)

    def e(self, a, b, label="", dashed=False):
        self.edges.append(dict(a=a, b=b, label=label, dashed=dashed))

    def flow(self, *pairs):
        for p in pairs:
            self.e(*p)


# ---------------------------------------------------------------- coverage

def catalog():
    text = SEEDER.read_text(encoding="utf-8")
    block = text[text.index("Svc[] Services"):]
    services = re.findall(r'new\("([^"]+)", "[^"]*", \d+', block[:block.index("];")])
    block = text[text.index("Plan[] Plans"):]
    block = block[:block.index("];\n")]
    plans = {m.group(1): re.findall(r'new\("([^"]+)", "', m.group(2))
             for m in re.finditer(r'new\("([^"]+)", \[(.*?)\]\)', block, re.S)}
    return services, plans


def check_coverage():
    services, plans = catalog()
    errors, owner = [], {}
    dupes = {s for s in services if services.count(s) > 1}
    if dupes:
        errors.append(f"seeder lists a service twice: {sorted(dupes)}")
    for key, (_, names) in GROUPS.items():
        for s in names:
            if s in owner:
                errors.append(f"'{s}' is in group {owner[s]} and {key}")
            owner[s] = key
            if s not in services:
                errors.append(f"group {key}: '{s}' is not a seeder service")
    errors += [f"seeder service '{s}' has no group" for s in services if s not in owner]
    errors += [f"plan '{p}': step '{s}' has no group" for p, steps in plans.items() for s in steps if s not in owner]
    if errors:
        sys.exit("Coverage check failed:\n  " + "\n  ".join(errors))
    return len(services), len(plans)


# ---------------------------------------------------------------- actors

def actor_catalog():
    """Actors table and use case rows of USE-CASE-CATALOG.md."""
    actors, use_cases, section = {}, {}, None
    for line in CATALOG.read_text(encoding="utf-8").splitlines():
        if line.startswith("## "):
            section = line[3:].strip()
        cells = [c.strip() for c in line.strip().strip("|").split("|")] if line.startswith("|") else []
        if section == "Actors" and len(cells) >= 2 and cells[0] not in ("Actor", "---"):
            actors[cells[0]] = cells[1]
        m = re.fullmatch(r"UC-\d+", cells[0]) if cells else None
        if m and len(cells) >= 5 and cells[0] not in use_cases:
            split = lambda s: {a.strip() for a in s.split(",") if a.strip() not in ("", "—")}
            use_cases[cells[0]] = split(cells[3]) | split(cells[4])
    return actors, use_cases


def check_actors(d):
    actors, use_cases = actor_catalog()
    errors = []
    for ln in d.lanes:
        if ln != SYSTEM_LANE and LANES[ln][0] not in actors:
            errors.append(f"lane {ln}: '{LANES[ln][0]}' is not an actor of USE-CASE-CATALOG.md")
    steps = 0
    by_id = {x["id"]: x for x in d.nodes}
    for x in d.nodes:
        if x["kind"] != "task":
            if x["ucs"]:
                errors.append(f"{x['id']}: only tasks carry use cases")
            continue
        actor = LANES[x["lane"]][0]
        if not x["ucs"]:
            errors.append(f"{x['id']}: task without a use case")
        if x["lane"] == SYSTEM_LANE:
            # The system only reacts: some step of an actor that leads straight into it must share a use case.
            feeders = [by_id[e["a"]] for e in d.edges if e["b"] == x["id"]]
            if not any(f["lane"] != SYSTEM_LANE and set(f["ucs"]) & set(x["ucs"]) for f in feeders):
                errors.append(f"{x['id']}: system step is not triggered by an actor step of {', '.join(x['ucs'])}")
        for uc in x["ucs"]:
            if uc not in use_cases:
                errors.append(f"{x['id']}: {uc} is not in USE-CASE-CATALOG.md")
            elif x["lane"] == SYSTEM_LANE:
                continue
            elif actor not in use_cases[uc] and not re.search(rf"\b{uc}\b", actors.get(actor, "")):
                errors.append(f"{x['id']}: {actor} is not an actor of {uc} ({', '.join(sorted(use_cases[uc]))})")
        steps += 1
    if errors:
        sys.exit(f"Actor check failed in {d.file}:\n  " + "\n  ".join(errors))
    return steps


# ---------------------------------------------------------------- flow

def check_flow(d):
    errors = []
    ids = [x["id"] for x in d.nodes]
    if len(ids) != len(set(ids)):
        errors.append("duplicate node ids")
    slots = [(x["lane"], x["col"], x["row"]) for x in d.nodes]
    if len(slots) != len(set(slots)):
        errors.append(f"overlapping cells: {sorted({s for s in slots if slots.count(s) > 1})}")
    errors += [f"{x['id']}: lane {x['lane']} not in diagram" for x in d.nodes if x["lane"] not in d.lanes]
    out = {i: [] for i in ids}
    inc = {i: [] for i in ids}
    for ed in d.edges:
        if ed["a"] not in out or ed["b"] not in out:
            errors.append(f"edge to unknown node: {ed}")
            continue
        out[ed["a"]].append(ed)
        inc[ed["b"]].append(ed)
    catches = {}
    for x in d.nodes:
        if x["kind"] == "lin":
            if x["label"] in catches:
                errors.append(f"link {x['label']} has two catch events")
            catches[x["label"]] = x["id"]
    for x in d.nodes:
        edges = out[x["id"]]
        if x["kind"] in ("end", "lout"):
            if edges:
                errors.append(f"{x['id']} ends the flow but has outgoing edges")
        elif not edges:
            errors.append(f"{x['id']} has no outgoing edge")
        if x["kind"] == "end" and x["outcome"] not in (GROUP_OUTCOMES if d.group not in ("KHAM", "DIEU_TRI", "DAT_LICH") else OUTCOMES):
            errors.append(f"end {x['id']}: outcome {x['outcome']} not allowed here")
        if x["kind"] == "lout" and x["label"] not in catches:
            errors.append(f"link throw {x['id']} has no catch '{x['label']}'")
        if x["kind"] in ("start", "lin") and inc[x["id"]]:
            errors.append(f"{x['id']} starts a flow but has incoming edges")
        if x["kind"] == "dec" and (len(edges) < 2 or any(not ed["label"] for ed in edges)):
            errors.append(f"decision {x['id']} needs >= 2 labelled branches")
    throws = {x["label"] for x in d.nodes if x["kind"] == "lout"}
    errors += [f"link catch '{k}' has no throw" for k in catches if k not in throws]
    starts = [x["id"] for x in d.nodes if x["kind"] == "start"]
    if not starts or not any(x["kind"] == "end" for x in d.nodes):
        errors.append("needs a start and an end")
    by_id = {x["id"]: x for x in d.nodes}
    seen, queue = set(starts), deque(starts)
    while queue:
        cur = queue.popleft()
        nxt = [ed["b"] for ed in out.get(cur, [])]
        if by_id[cur]["kind"] == "lout" and by_id[cur]["label"] in catches:
            nxt.append(catches[by_id[cur]["label"]])
        for b in nxt:
            if b not in seen:
                seen.add(b)
                queue.append(b)
    if set(ids) - seen:
        errors.append(f"unreachable from a start: {sorted(set(ids) - seen)}")
    if set(d.lanes) - {x["lane"] for x in d.nodes}:
        errors.append(f"empty lanes: {sorted(set(d.lanes) - {x['lane'] for x in d.nodes})}")
    if errors:
        sys.exit(f"Flow check failed in {d.file}:\n  " + "\n  ".join(errors))


# ---------------------------------------------------------------- layout and routing

def node_footprint(x):
    """Visual (width, height) occupied by a node including bottom event label."""
    w, h = SIZES[x["kind"]]
    if x["kind"] in EVENTS:
        lines = x["label"].count("<br>") + 1
        return max(w, EV_LABEL_W), h + lines * LINE_H + 6
    return w, h


def _above(x):
    return SIZES[x["kind"]][1] / 2


def _below(x):
    h = SIZES[x["kind"]][1]
    if x["kind"] in EVENTS:
        lines = x["label"].count("<br>") + 1
        return h / 2 + lines * LINE_H + 6
    return h / 2


def layout(d):
    d.ncols = max(x["col"] for x in d.nodes) + 1
    d.rows = {ln: max(x["row"] for x in d.nodes if x["lane"] == ln) + 1 for ln in d.lanes}

    # Content-fitted column widths so circles/links/decisions don't leave huge empty gaps.
    col_w = [0] * d.ncols
    for x in d.nodes:
        fw, _ = node_footprint(x)
        col_w[x["col"]] = max(col_w[x["col"]], fw + GAP_X)
    # Give slightly more breathing room after decision columns so branch labels fit naturally.
    for x in d.nodes:
        if x["kind"] == "dec":
            col_w[x["col"]] = max(col_w[x["col"]], SIZES["dec"][0] + GAP_X + 18)
    d.col_w = col_w
    d.col_x = [HEAD + PAD]
    for w in col_w:
        d.col_x.append(d.col_x[-1] + w)
    d.lane_w = d.col_x[-1] + PAD

    # Content-fitted row heights per lane, keeping every shape in (lane, row) on the same centerline.
    d.row_h, d.row_above, d.row_below, d.row_y, d.lane_y, d.lane_h = {}, {}, {}, {}, {}, {}
    y = TOP
    for ln in d.lanes:
        n_rows = d.rows[ln]
        aboves = [0.0] * n_rows
        belows = [0.0] * n_rows
        for x in d.nodes:
            if x["lane"] == ln:
                r = x["row"]
                aboves[r] = max(aboves[r], _above(x))
                belows[r] = max(belows[r], _below(x))
        rhs = [max(aboves[r] + belows[r] + GAP_Y, 64) for r in range(n_rows)]
        d.row_above[ln] = aboves
        d.row_below[ln] = belows
        d.row_h[ln] = rhs
        d.lane_y[ln] = y
        ry_acc = [y + 14]
        for h in rhs:
            ry_acc.append(ry_acc[-1] + h)
        d.row_y[ln] = ry_acc
        d.lane_h[ln] = sum(rhs) + 28
        y += d.lane_h[ln]
    d.total_h = y

    for x in d.nodes:
        w, h = SIZES[x["kind"]]
        c, r, ln = x["col"], x["row"], x["lane"]
        rx = d.col_x[c] + (d.col_w[c] - w) / 2
        row_top_rel = d.row_y[ln][r] - d.lane_y[ln]
        row_above = d.row_above[ln][r]
        row_below = d.row_below[ln][r]
        ry = row_top_rel + (d.row_h[ln][r] - (row_above + row_below)) / 2 + row_above - h / 2
        x["rel"] = (rx, ry, w, h)
        x["box"] = (rx, d.lane_y[ln] + ry, w, h)
        x["shapes"] = [x["box"]]
        if x["kind"] in EVENTS:  # the label sits under the circle and must stay clear of edges
            lines = x["label"].count("<br>") + 1
            bx, by, bw, bh = x["box"]
            x["shapes"].append((bx + bw / 2 - EV_LABEL_W / 2, by + bh, EV_LABEL_W, lines * LINE_H + 4))


def port(x, side, offset=0.5):
    bx, by, bw, bh = x["box"]
    fx, fy, (dx, dy) = SIDES[side]
    if dx == 0:
        fx = offset
    else:
        fy = offset
    return (bx + fx * bw, by + fy * bh), (fx, fy)


def inside(px, py, r):
    x, y, w, h = r
    return x < px < x + w and y < py < y + h


def hits(p, q, r):
    """Axis-aligned segment p-q passes through the open rectangle r."""
    x, y, w, h = r
    if p[1] == q[1]:
        return y < p[1] < y + h and max(p[0], q[0]) > x and min(p[0], q[0]) < x + w
    return x < p[0] < x + w and max(p[1], q[1]) > y and min(p[1], q[1]) < y + h


def grow(r, m):
    return (r[0] - m, r[1] - m, r[2] + 2 * m, r[3] + 2 * m)


def route_all(d):
    by_id = {x["id"]: x for x in d.nodes}
    out_deg = {x["id"]: sum(1 for e in d.edges if e["a"] == x["id"]) for x in d.nodes}
    xs, ys = {d.lane_w + 16, d.lane_w + 28}, {TOP - 10, TOP - 22, d.total_h + 14, d.total_h + 26}
    for b in d.col_x:
        xs |= {b - 10, b, b + 10}
    for ln in d.lanes:
        for b in d.row_y[ln]:
            ys |= {b - 9, b, b + 9}
    for x in d.nodes:
        bx, by, bw, bh = x["box"]
        xs |= {bx, bx + bw / 2, bx + bw}
        ys |= {by, by + bh / 2, by + bh}
        if x["kind"] == "task":
            xs |= {bx + 0.25 * bw, bx + 0.75 * bw}
            ys |= {by + 0.25 * bh, by + 0.75 * bh}
    xs, ys = sorted(xs), sorted(ys)
    xi, yi = {v: i for i, v in enumerate(xs)}, {v: i for i, v in enumerate(ys)}
    segments, used, used_ports = [], {}, set()  # used[(node, side)] = "in" | "out"; used_ports = {(node, side, offset)}

    order = [e for e in d.edges if not e["dashed"]] + [e for e in d.edges if e["dashed"]]
    for ed in order:
        s, t = by_id[ed["a"]], by_id[ed["b"]]
        others = [grow(r, MARGIN) for x in d.nodes if x is not s and x is not t for r in x["shapes"]]
        own = [r for x in (s, t) for r in x["shapes"]]

        def port_candidates(x, direction):
            in_sides = {sd for (nid, sd), v in used.items() if nid == x["id"] and v == "in"}
            res = []
            for side in SIDES:
                if x["kind"] in EVENTS and side == "bottom":
                    continue
                state = used.get((x["id"], side))
                if state and state != direction:
                    continue
                if direction == "out" and state == "out" and x["kind"] == "dec":
                    continue
                if direction == "in" and not state and x["kind"] == "dec":
                    if len(in_sides) + 1 + out_deg[x["id"]] > 4:
                        continue
                base_pen = 0
                if direction == "out" and state:
                    base_pen = 350
                elif direction == "in" and state:
                    # Prefer spreading incoming edges across distinct sides rather than piling onto one side.
                    base_pen = 120
                base_pen += {("in", "right"): 80, ("in", "bottom"): 40, ("out", "left"): 80}.get((direction, side), 0)
                offsets = (0.5, 0.25, 0.75) if x["kind"] == "task" else (0.5,)
                for off in offsets:
                    taken = (x["id"], side, off) in used_ports
                    if x["kind"] == "task" and taken:
                        continue  # task boxes have 3 slots per side so arrows never share a port
                    off_pen = 0 if off == 0.5 else 35
                    pt, frac = port(x, side, off)
                    res.append((pt, side, off, frac, base_pen + off_pen))
            if not res:
                for side in SIDES:
                    if x["kind"] in EVENTS and side == "bottom":
                        continue
                    state = used.get((x["id"], side))
                    if state and state != direction:
                        continue
                    pt, frac = port(x, side, 0.5)
                    res.append((pt, side, 0.5, frac, 400))
            return res

        starts = {pt: (sd, off, frac, pen) for pt, sd, off, frac, pen in port_candidates(s, "out")}
        goals = {pt: (sd, off, frac, pen) for pt, sd, off, frac, pen in port_candidates(t, "in")}

        stubs = [(pt, SIDES[sd][2])
                 for x in (s, t)
                 for sd in SIDES
                 for off in ((0.5, 0.25, 0.75) if x["kind"] == "task" else (0.5,))
                 for pt, _ in (port(x, sd, off),)]

        def on_stub(p):
            # Points just outside a port of the source or target, on the line leaving that port.
            for (px, py), (dx, dy) in stubs:
                if (dx == 0 and p[0] == px and (p[1] - py) * dy >= 0) or (dy == 0 and p[1] == py and (p[0] - px) * dx >= 0):
                    return True
            return False

        def ok_point(p):
            if p in starts or p in goals:
                return True
            if xs[0] > p[0] or p[1] < ys[0] or any(inside(p[0], p[1], r) for r in others):
                return False
            return on_stub(p) or not any(inside(p[0], p[1], grow(r, MARGIN)) for r in own)

        def ok_seg(p, q):
            return not any(hits(p, q, r) for r in others) and not any(hits(p, q, r) for r in own)

        def seg_cost(p, q):
            cost = 0
            horiz = p[1] == q[1]
            lo, hi = (min(p[0], q[0]), max(p[0], q[0])) if horiz else (min(p[1], q[1]), max(p[1], q[1]))
            fixed = p[1] if horiz else p[0]
            for sg in segments:
                if sg["h"] == horiz:
                    ov = min(hi, sg["hi"]) - max(lo, sg["lo"])
                    if ov > 0.5:
                        dist = abs(sg["fixed"] - fixed)
                        if dist < 0.5:
                            is_entry_stub = (q in goals and sg["b"] == ed["b"]
                                             and abs(p[0] - q[0]) + abs(p[1] - q[1]) <= 30)
                            if sg["b"] != ed["b"] or (sg["dashed"] != ed["dashed"] and not is_entry_stub):
                                cost += OVERLAP
                            else:
                                cost += 800 + int(30 * ov)
                        elif dist < 10.0:
                            cost += 200 + int(6 * ov)
                elif lo < sg["fixed"] < hi and sg["lo"] < fixed < sg["hi"]:
                    cost += CROSS
            return cost

        dirs = [(1, 0), (-1, 0), (0, 1), (0, -1)]
        heap, best, prev = [], {}, {}
        for p, (sd, _, _, pen) in starts.items():
            out_dir = SIDES[sd][2]
            state = (p, out_dir)
            best[state] = pen
            heapq.heappush(heap, (pen, id(state), state))
        found = None
        while heap:
            cost, _, state = heapq.heappop(heap)
            if cost > best.get(state, 1e18):
                continue
            p, dr = state
            if p in goals and p not in starts:
                gsd = goals[p][0]
                if tuple(-v for v in SIDES[gsd][2]) == dr:
                    found = state
                    break
            i, j = xi[p[0]], yi[p[1]]
            for nd in dirs:
                if nd == (-dr[0], -dr[1]):
                    continue
                if p in starts and nd != dr:
                    continue  # leave the source straight out of its port
                ni, nj = i + nd[0], j + nd[1]
                if not (0 <= ni < len(xs) and 0 <= nj < len(ys)):
                    continue
                q = (xs[ni], ys[nj])
                if not ok_point(q) or not ok_seg(p, q):
                    continue
                c = cost + abs(q[0] - p[0]) + abs(q[1] - p[1]) + (BEND if nd != dr else 0) + seg_cost(p, q)
                if q in goals:
                    c += goals[q][3]
                ns = (q, nd)
                if c < best.get(ns, 1e18):
                    best[ns], prev[ns] = c, state
                    heapq.heappush(heap, (c, id(ns), ns))
        if not found or best[found] >= OVERLAP:
            sys.exit(f"Routing failed in {d.file}: {ed['a']} -> {ed['b']} "
                     f"({'no path' if not found else 'only paths overlapping another edge'}); move a node")
        pts, st = [found[0]], found
        while st in prev:
            st = prev[st]
            pts.append(st[0])
        pts.reverse()
        simple = [pts[0]]
        for k in range(1, len(pts) - 1):
            a, b, c = simple[-1], pts[k], pts[k + 1]
            if not ((a[0] == b[0] == c[0]) or (a[1] == b[1] == c[1])):
                simple.append(b)
        simple.append(pts[-1])
        s_side, s_off, s_frac, _ = starts[simple[0]]
        t_side, t_off, t_frac, _ = goals[simple[-1]]
        used[(s["id"], s_side)] = "out"
        used[(t["id"], t_side)] = "in"
        used_ports.add((s["id"], s_side, s_off))
        used_ports.add((t["id"], t_side, t_off))
        for p, q in zip(simple, simple[1:]):
            horiz = p[1] == q[1]
            segments.append(dict(b=ed["b"], dashed=ed["dashed"], h=horiz, fixed=p[1] if horiz else p[0],
                                 lo=min(p[0], q[0]) if horiz else min(p[1], q[1]),
                                 hi=max(p[0], q[0]) if horiz else max(p[1], q[1])))
        ed["route"], ed["sides"], ed["ports"] = simple, (s_side, t_side), (s_frac, t_frac)


# ---------------------------------------------------------------- drawio output

def write(d):
    title, services = GROUPS[d.group]
    mx = ET.Element("mxfile", host="app.diagrams.net")
    diag = ET.SubElement(mx, "diagram", name=title[:60], id="d")
    model = ET.SubElement(diag, "mxGraphModel", dx="1400", dy="800", grid="1", gridSize="10", guides="1",
                          tooltips="1", connect="1", arrows="1", fold="1", page="0", pageScale="1",
                          math="0", shadow="0")
    root = ET.SubElement(model, "root")
    ET.SubElement(root, "mxCell", id="0")
    ET.SubElement(root, "mxCell", id="1", parent="0")

    def cell(cid, value, style, parent, x, y, w, h):
        c = ET.SubElement(root, "mxCell", id=cid, value=value, style=style, parent=parent, vertex="1")
        ET.SubElement(c, "mxGeometry", x=str(round(x, 1)), y=str(round(y, 1)), width=str(w), height=str(h),
                      **{"as": "geometry"})

    if d.group not in ("DAT_LICH", "KHAM", "DIEU_TRI"):
        title += " (Sub-process of ⊞ in Common Flow)"
    cell("title", f"<b>DCMS – {title}</b>", "text;html=1;fontSize=18;fontColor=#000000;align=left;verticalAlign=middle;",
         "1", 0, 0, d.lane_w, 40)
    for ln in d.lanes:
        actor, sub, _, _ = LANES[ln]
        lane_label = f"{actor}<br><span style=\"font-weight:normal\">({sub})</span>" if sub else actor
        cell(f"lane_{ln}", lane_label, f"swimlane;html=1;horizontal=0;startSize={HEAD};fillColor=#ffffff;"
             f"strokeColor=#000000;fontColor=#000000;fontStyle=1;fontSize=12;swimlaneFillColor=#ffffff;", "1",
             0, d.lane_y[ln], d.lane_w, d.lane_h[ln])

    for x in d.nodes:
        rx, ry, w, h = x["rel"]
        base = "html=1;fontSize=11;fillColor=#ffffff;strokeColor=#000000;fontColor=#000000;"
        if x["kind"] in EVENTS:
            shape = {"end": "strokeWidth=3.5;", "start": "strokeWidth=1.5;", "wait": "shape=doubleEllipse;"}
            style = ("ellipse;" + base + shape[x["kind"]]
                     + "labelPosition=center;verticalLabelPosition=bottom;align=center;verticalAlign=top;")
        elif x["kind"] in LINKS:
            style = ("ellipse;shape=doubleEllipse;fontStyle=1;fontSize=13;strokeColor=#000000;html=1;"
                     + ("fillColor=#000000;fontColor=#ffffff;" if x["kind"] == "lout" else "fillColor=#ffffff;fontColor=#000000;"))
        else:
            style = ("rhombus;" if x["kind"] == "dec" else "rounded=1;arcSize=12;") + "whiteSpace=wrap;" + base
        cell(x["id"], x["label"], style, f"lane_{x['lane']}", rx, ry, w, h)

    kinds = {x["id"]: x["kind"] for x in d.nodes}
    for i, ed in enumerate(d.edges):
        (sx, sy), (tx, ty) = ed["ports"]
        style = ("edgeStyle=none;rounded=0;html=1;endArrow=block;endFill=1;fontSize=10;strokeColor=#000000;fontColor=#000000;labelBackgroundColor=#ffffff;"
                 f"exitX={sx};exitY={sy};exitDx=0;exitDy=0;entryX={tx};entryY={ty};entryDx=0;entryDy=0;")
        if ed["dashed"]:
            style += "dashed=1;"
        c = ET.SubElement(root, "mxCell", id=f"e{i}", value=ed["label"], style=style, parent="1",
                          source=ed["a"], target=ed["b"], edge="1")
        g = ET.SubElement(c, "mxGeometry", relative="1", **{"as": "geometry"})
        if kinds[ed["a"]] == "dec":
            g.set("x", "-0.4")
        inner = ed["route"][1:-1]
        if inner:
            arr = ET.SubElement(g, "Array", **{"as": "points"})
            for px, py in inner:
                ET.SubElement(arr, "mxPoint", x=str(round(px, 1)), y=str(round(py, 1)))

    ET.indent(mx)
    (HERE / d.file).write_text(ET.tostring(mx, encoding="unicode"), encoding="utf-8")


# ---------------------------------------------------------------- diagrams


def build():
    out = []

    # 00 — Appointment booking, reminders, reschedule/cancel (self, support & clinic-initiated), no-show
    # Cross-lane handoffs stack vertically in the same column (like hand-drawn swimlanes) to avoid wide empty gaps.
    d = Diagram("swimlane-00-dat-lich.drawio", "DAT_LICH", ["PT", "CA", "SY", "NS"], "")
    d.n("s_kham", "PT", 0, "Need new exam /<br>periodic recall", "start")
    d.n("tu_dat", "PT", 1, "Book online via<br>app / web?", "dec")
    d.n("dat_online", "PT", 2, "Book online exam (self / relative, branch, dentist / any, slot)", uc="UC-08")
    d.n("s_tiep", "CA", 0, "Need next visit<br>(from 02, DE / CA)", "start", row=1)
    d.n("xep_lich", "CA", 1, "Book at desk / walk-in (Initial Exam service)", uc="UC-16")
    d.n("dat_tiep", "CA", 1, "Book next visit (FollowUp on Open sheet, tick consent)", row=1, uc="UC-19")
    d.link("lin_rebook", "SY", 1, "1", "lin")
    d.n("xac_nhan", "SY", 2, "Check schedule, chair & dentist; save Confirmed, plan 24h / 2h reminders",
        uc=("UC-08", "UC-16", "UC-19"))
    d.n("co_doi_huy", "CA", 3, "Change / cancel<br>before visit?", "dec")
    d.n("moc_12h", "PT", 3, "At least 12h<br>before start?", "dec", row=1)
    d.n("tu_thao_tac", "PT", 4, "Self reschedule or cancel on web / app", uc="UC-09")
    d.n("gui_yc", "PT", 4, "Send support request (or withdraw pending)", row=1, uc="UC-09")
    d.n("xu_ly_yc", "CA", 4, "Support inbox: approve change/cancel or reject (1-step)", row=1, uc="UC-20")
    d.n("nv_doi_huy", "CA", 3, "Clinic-initiated reschedule or cancel (with reason)", row=1, uc=("UC-17", "UC-18"))
    d.n("cap_nhat", "SY", 5, "Update slot / chair or set Cancelled; supersede old reminders",
        uc=("UC-09", "UC-17", "UC-18", "UC-20"))
    d.n("con_hieu_luc", "SY", 6, "Appointment<br>still active?", "dec")
    d.n("end_huy", "SY", 7, "Cancelled", "end", outcome="stop")
    d.n("gui_tb", "NS", 5, "Deliver booking / change notice & 24h / 2h reminders", uc="UC-07")
    d.n("xem_tb", "PT", 6, "Receive status notice & 24h / 2h reminders (app / web)", uc="UC-07")
    d.n("end_tb", "PT", 7, "Notification<br>received", "end", outcome="done")
    d.n("den_gio", "CA", 6, "Patient arrived<br>on time?", "dec")
    d.n("end_checkin", "CA", 7, "To 01: Check-in for exam / treatment", "end", outcome="done")
    d.n("no_show", "CA", 6, "Mark appointment as No-show", row=1, uc="UC-18")
    d.n("thay_the", "CA", 7, "Book walk-in replacement in freed slot", row=1, uc="UC-16")
    d.n("end_tt", "CA", 8, "Replacement -> Check-in (01)", "end", row=1, outcome="done")
    d.n("ct", "SY", 6, "Hourly job creates MissedAppointment CareTask", row=1, uc="UC-18")
    d.n("goi", "CA", 7, "Call patient & log contact attempt", row=2, uc="UC-26")
    d.n("dat_lai", "CA", 8, "Rebook new<br>appointment?", "dec", row=2)
    d.n("dat_moi", "CA", 9, "Book new appointment (Standard / FollowUp) & close CareTask", row=1,
        uc=("UC-16", "UC-19", "UC-26"))
    d.link("lout_rebook", "CA", 10, "1", "lout", row=1)
    d.n("dong_ct", "CA", 9, "Close CareTask (no rebook)", row=2, uc="UC-26")
    d.n("end_ns", "CA", 10, "CareTask closed", "end", row=2, outcome="stop")
    d.flow(("s_kham", "tu_dat"), ("tu_dat", "dat_online", "Yes"), ("tu_dat", "xep_lich", "No / walk-in"),
           ("s_tiep", "dat_tiep"), ("lin_rebook", "xac_nhan"),
           ("dat_online", "xac_nhan"), ("xep_lich", "xac_nhan"), ("dat_tiep", "xac_nhan"),
           ("xac_nhan", "co_doi_huy"),
           ("co_doi_huy", "moc_12h", "Patient"), ("co_doi_huy", "nv_doi_huy", "Clinic staff"),
           ("co_doi_huy", "den_gio", "No"),
           ("moc_12h", "tu_thao_tac", ">= 12h"), ("moc_12h", "gui_yc", "< 12h"),
           ("tu_thao_tac", "cap_nhat"),
           ("gui_yc", "xu_ly_yc"), ("xu_ly_yc", "cap_nhat"),
           ("nv_doi_huy", "cap_nhat"),
           ("cap_nhat", "con_hieu_luc"),
           ("con_hieu_luc", "end_huy", "Cancelled"),
           ("den_gio", "end_checkin", "Yes"), ("den_gio", "no_show", "No-show"),
           ("no_show", "ct"), ("ct", "goi"), ("goi", "dat_lai"),
           ("dat_lai", "dong_ct", "No"), ("dong_ct", "end_ns"),
           ("dat_lai", "dat_moi", "Yes"), ("dat_moi", "lout_rebook"),
           ("thay_the", "end_tt"), ("xem_tb", "end_tb"))
    d.e("con_hieu_luc", "den_gio", "Rescheduled / Rejected", dashed=True)
    d.e("xac_nhan", "gui_tb", "Outbox & 24h/2h schedule", dashed=True)
    d.e("cap_nhat", "gui_tb", "Status update", dashed=True)
    d.e("gui_tb", "xem_tb", dashed=True)
    d.e("no_show", "thay_the", "Slot time left", dashed=True)
    out.append(d)

    # 01 — Check-in, clinical examination, investigations + AI, completion & disposition
    d = Diagram("swimlane-01-kham-lam-sang.drawio", "KHAM", ["CA", "DE", "SY", "AI"], "")
    d.n("s", "CA", 0, "Booked patient arrives (from 00)", "start")
    d.n("checkin", "CA", 1, "Check-in: verify / create patient record, confirm arrival (New / Continue)",
        uc=("UC-23", "UC-24"))
    d.n("visit", "SY", 1, "Create Visit & add to queue", uc="UC-23")
    d.n("muc_dich", "DE", 2, "Visit<br>purpose?", "dec")
    d.n("end_tiep_dt", "DE", 2, "To 02: Continue open sheet", "end", row=1, outcome="next")
    d.n("kham", "DE", 3, "Exam: symptoms, medical alerts (optional), 2D/3D odontogram, diagnosis",
        uc="UC-27")
    d.n("can_cls", "DE", 4, "Need<br>investigations?", "dec")
    d.n("chi_dinh_cls", "DE", 5, "Order investigation & upload X-ray / file", row=1, uc=("UC-28", "UC-29"))
    d.n("ai", "AI", 5, "Detect suspected caries (boxes & confidence)", uc="UC-30")
    d.n("doc_cls", "DE", 6, "Review results & update diagnosis", row=1, uc=("UC-28", "UC-29"))
    d.n("hoan_tat", "DE", 7, "Complete exam (1-step, disposition; prescribe if needed)", row=1, uc=("UC-27", "UC-38"))
    d.n("completed", "SY", 7, "Unread order -> block; else set Visit & Appointment Completed", uc="UC-27")
    d.n("tiep", "DE", 8, "Treatment or<br>billable exam / X-ray?", "dec", row=1)
    d.n("end_dt", "DE", 8, "To 02: Create sheet & bill / treat", "end", outcome="done")
    d.n("xu_tri", "DE", 9, "Other<br>disposition?", "dec", row=1)
    d.n("end_ck", "DE", 9, "Referral, end visit", "end", outcome="stop")
    d.n("end_hen_kham", "DE", 10, "To 00: Book Standard recall (Exam)", "end", row=1, outcome="next")
    d.n("end_tv", "DE", 9, "End visit", "end", row=2, outcome="stop")
    d.flow(("s", "checkin"), ("checkin", "visit"), ("visit", "muc_dich"),
           ("muc_dich", "kham", "New exam /<br>recall"),
           ("muc_dich", "end_tiep_dt", "Continue treatment<br>(open sheet)"),
           ("kham", "can_cls"),
           ("can_cls", "chi_dinh_cls", "Yes"), ("can_cls", "hoan_tat", "No"),
           ("chi_dinh_cls", "doc_cls"), ("doc_cls", "hoan_tat"),
           ("hoan_tat", "completed"), ("completed", "tiep"),
           ("tiep", "xu_tri", "No (free)"), ("tiep", "end_dt", "Yes"),
           ("xu_tri", "end_hen_kham", "FollowUp recall<br>(note reason)"),
           ("xu_tri", "end_ck", "Referral<br>(destination)"),
           ("xu_tri", "end_tv", "Counseling /<br>Deferred"))
    d.e("chi_dinh_cls", "ai", "X-ray image", dashed=True)
    d.e("ai", "doc_cls", "AI hint; dentist decides", dashed=True)
    out.append(d)

    # 02 — Service sheet, treatment execution (A-E), recording, payment / PayOS & close
    d = Diagram("swimlane-02-dieu-tri-thanh-toan.drawio", "DIEU_TRI", ["CA", "DE", "SY", "PG"], "")
    d.n("s_moi", "DE", 0, "From 01: New sheet (treat / billable exam)", "start", row=1)
    d.n("phieu", "DE", 1, "Create sheet (exam / X-ray &/or plan template), quote price", row=1,
        uc="UC-31")
    d.n("coc", "CA", 1, "Collect deposit if agreed (cash / PayOS QR)", uc="UC-39")
    d.n("lam_ngay", "DE", 2, "Perform / bill<br>today?", "dec", row=1)
    d.n("end_hen_dau", "DE", 1, "To 00: Book first session (FollowUp)", "end", row=2, outcome="next")
    d.n("s_tiep", "DE", 2, "From 01: Continue open sheet", "start", row=2)
    d.link("lin_rev", "DE", 3, "1", "lin")
    d.n("tien_de", "DE", 3, "Next item:<br>prerequisites done?", "dec", row=1)
    d.n("lam_truoc", "DE", 3, "Select prerequisite item first", row=2, uc="UC-31")
    d.n("sub", "DE", 4, "<b>⊞ Perform Group A–E</b><br>(swimlane-a … -e)", row=1, uc="UC-32")
    d.n("co_lam", "DE", 5, "Any procedure<br>done today?", "dec", row=1)
    d.n("ghi", "DE", 6, "Record work done (exam / X-ray / A–E) & materials used", row=1, uc=("UC-32", "UC-37"))
    d.n("sinh", "SY", 6, "Deduct stock, create payable amount by agreed price", uc=("UC-32", "UC-37"))
    d.n("thu", "CA", 7, "Collect payment / apply advance (>=30% Lab priority)", uc="UC-39")
    d.n("qr", "CA", 8, "PayOS QR<br>transfer?", "dec")
    d.n("pg", "PG", 8, "Receive patient bank<br>transfer (PayOS)", uc="UC-39")
    d.n("doi_soat", "SY", 9, "Confirm payment: PayOS webhook or 15s background reconcile",
        uc="UC-39")
    d.n("ket_qua", "DE", 10, "Item<br>outcome?", "dec", row=1)
    d.n("sua_phieu", "DE", 10, "Revise sheet: add / remove / reorder items", row=2, uc="UC-31")
    d.link("lout_rev", "DE", 11, "1", "lout", row=2)
    d.n("con", "DE", 11, "Remaining items<br>or sessions?", "dec", row=1)
    d.n("end_tiep", "DE", 12, "To 00: Book next visit (FollowUp)", "end", row=1, outcome="next")
    d.n("dong", "DE", 11, "Close treatment sheet", uc="UC-33")
    d.n("care", "CA", 11, "Create CareTask for 3–6 mo recall (if needed)", uc="UC-26")
    d.n("end_dot", "CA", 12, "End course (due -> 00)", "end", outcome="done")
    d.flow(("s_moi", "phieu"), ("phieu", "coc"), ("coc", "lam_ngay"),
           ("lam_ngay", "tien_de", "Yes (treat)"), ("lam_ngay", "end_hen_dau", "No, book<br>later"),
           ("s_tiep", "tien_de"), ("lin_rev", "tien_de"),
           ("tien_de", "sub", "Yes"), ("tien_de", "lam_truoc", "No"), ("lam_truoc", "sub"),
           ("sub", "co_lam"), ("co_lam", "ghi", "Yes"), ("co_lam", "ket_qua", "No (deferred /<br>prereq)"),
           ("ghi", "sinh"), ("sinh", "thu"), ("thu", "qr"),
           ("qr", "pg", "Yes"), ("pg", "doi_soat"), ("doi_soat", "ket_qua"),
           ("qr", "ket_qua", "No (cash /<br>advance / due)"),
           ("ket_qua", "con", "Done /<br>More sessions"),
           ("ket_qua", "sua_phieu", "Switch /<br>Failed"), ("sua_phieu", "lout_rev"),
           ("con", "end_tiep", "Yes"), ("con", "dong", "No"),
           ("dong", "care"), ("care", "end_dot"))
    d.e("lam_ngay", "ghi", "Exam / X-ray<br>fee only", dashed=True)
    out.append(d)

    # A — prevention, periodontics, non-invasive cosmetic
    d = Diagram("swimlane-a-phong-ngua.drawio", "A", ["DE"], "")
    d.n("s", "DE", 0, "Item due (from 02)", "start", row=1)
    d.n("loai", "DE", 1, "Service<br>type?", "dec", row=1)
    d.n("cao_voi", "DE", 2, "Scaling & polishing / subgingival curettage <=5mm; oral hygiene advice", uc="UC-32")
    d.n("fluor", "DE", 2, "Fluoride varnish / pit & fissure sealant / desensitizing", row=1, uc="UC-32")
    d.n("tt_tien_de", "DE", 2, "Whitening: scaling &<br>caries filled?", "dec", row=2)
    d.n("end_td", "DE", 2, "Do prerequisites first", "end", row=3, outcome="switch")
    d.n("cach", "DE", 3, "In-office or<br>take-home?", "dec", row=2)
    d.n("tai_ghe", "DE", 4, "In-office whitening<br>(~75 min)", row=2, uc="UC-32")
    d.n("tai_nha", "DE", 4, "Take impression, press trays in-clinic; dispense gel & guide", row=3, uc="UC-32")
    d.n("phat_hien", "DE", 5, "New caries or<br>other issue?", "dec", row=1)
    d.n("end_sw", "DE", 6, "Add Group B item (revise sheet)", "end", row=2, outcome="switch")
    d.n("dan_do", "DE", 6, "Post-care advice; gingivitis: recheck in 2–4 weeks", row=1, uc="UC-32")
    d.n("end_done", "DE", 7, "Item completed", "end", row=1, outcome="done")
    d.flow(("s", "loai"), ("loai", "cao_voi", "Scaling /<br>periodontics"), ("loai", "fluor", "Fluoride /<br>sealant"),
           ("loai", "tt_tien_de", "Whitening"), ("tt_tien_de", "cach", "Yes"), ("tt_tien_de", "end_td", "No"),
           ("cach", "tai_ghe", "In-office"), ("cach", "tai_nha", "Take-home"),
           ("cao_voi", "phat_hien"), ("fluor", "phat_hien"), ("tai_ghe", "phat_hien"), ("tai_nha", "phat_hien"),
           ("phat_hien", "end_sw", "Yes"), ("phat_hien", "dan_do", "No"), ("dan_do", "end_done"))
    out.append(d)

    # B — restorative and endodontics
    d = Diagram("swimlane-b-phuc-hoi-noi-nha.drawio", "B", ["DE", "SY"], "")
    d.n("s", "DE", 0, "Item due (from 02)", "start", row=2)
    d.n("loai", "DE", 1, "Service<br>type?", "dec", row=2)
    d.n("tram", "DE", 2, "GIC / composite / aesthetic filling, cervical, diastema, primary tooth filling", uc="UC-32")
    d.n("lo_tuy", "DE", 3, "Pulp exposure /<br>near pulp?", "dec")
    d.n("tram_tam", "DE", 4, "Temporary filling, note switch reason", uc="UC-32")
    d.n("end_sw", "DE", 5, "Add endodontic item (revise sheet)", "end", outcome="switch")
    d.n("end_tram", "DE", 3, "Completed", "end", row=1, outcome="done")
    d.n("tuy_sua", "DE", 2, "Primary tooth pulpectomy & filling (1 visit)", row=3, uc="UC-32")
    d.n("end_sua", "DE", 3, "Completed", "end", row=3, outcome="done")
    d.n("mo_tuy", "DE", 2, "Pulpotomy / access (pain relief), working length, prescribe", row=2,
        uc=("UC-32", "UC-38"))
    d.n("sua_soan", "DE", 3, "Shape, irrigate, medicate; temporary filling between visits", row=2, uc="UC-32")
    d.n("du_dk", "DE", 4, "Canals clean,<br>symptom-free?", "dec", row=2)
    d.n("end_next", "DE", 4, "More visits: book next", "end", row=3, outcome="next")
    d.n("luu_sy", "SY", 6, "Save file; auto-review for attending dentist (open visit)", uc="UC-29")
    d.n("end_fail", "DE", 4, "Switch to Group C extraction (revise sheet)", "end", row=1, outcome="fail")
    d.n("tram_bit", "DE", 5, "Obturate canals, take control X-ray", row=2, uc="UC-32")
    d.n("luu_phim", "DE", 6, "Upload control X-ray to record", row=2, uc="UC-29")
    d.n("mat_mo", "DE", 7, "Extensive tooth<br>loss?", "dec", row=2)
    d.n("chot", "DE", 8, "Fiber post & core build-up", row=2, uc="UC-32")
    d.n("end_done", "DE", 9, "Completed; crown (if any) continues in Group D", "end", row=1, outcome="done")
    d.flow(("s", "loai"), ("loai", "tram", "Filling /<br>restoration"), ("loai", "mo_tuy", "Permanent<br>endodontics"),
           ("loai", "tuy_sua", "Primary tooth<br>pulpitis"), ("tuy_sua", "end_sua"),
           ("tram", "lo_tuy"), ("lo_tuy", "tram_tam", "Yes"), ("lo_tuy", "end_tram", "No"),
           ("tram_tam", "end_sw"), ("mo_tuy", "sua_soan"), ("sua_soan", "du_dk"),
           ("du_dk", "tram_bit", "Yes"), ("du_dk", "end_next", "No"),
           ("du_dk", "end_fail", "Failed /<br>unrestorable"), ("tram_bit", "luu_phim"),
           ("luu_phim", "luu_sy"), ("luu_sy", "mat_mo"), ("mat_mo", "chot", "Yes"), ("mat_mo", "end_done", "No"),
           ("chot", "end_done"))
    out.append(d)

    # C — minor oral surgery
    d = Diagram("swimlane-c-tieu-phau.drawio", "C", ["DE"], "")
    d.n("s", "DE", 0, "Item due (from 02)", "start", row=1)
    d.n("hoi", "DE", 1, "Review record: anticoagulants, diabetes, allergies (alert strip), X-ray", row=1, uc="UC-24")
    d.n("an_toan", "DE", 2, "Safe to operate<br>today?", "dec", row=1)
    d.n("end_hoan", "DE", 2, "Defer: update planned date, rebook", "end", row=2, outcome="next")
    d.n("thu_thuat", "DE", 3, "Procedure?", "dec", row=1)
    d.n("nho", "DE", 4, "Anesthesia, extraction (simple / wisdom deg. 1-2 / primary); suture if needed", uc="UC-32")
    d.n("cat_loi", "DE", 4, "Operculectomy /<br>minor gingivoplasty", row=1, uc="UC-32")
    d.n("rach", "DE", 4, "Incise & drain<br>abscess, prescribe", row=2, uc=("UC-32", "UC-38"))
    d.n("end_ax", "DE", 5, "Follow-up 24–48h, then Group B or C plan", "end", row=2, outcome="next")
    d.n("dan_do", "DE", 5, "Post-op advice &<br>prescription", uc=("UC-32", "UC-38"))
    d.n("end_done", "DE", 6, "Completed; suture removal later", "end", outcome="done")
    d.n("s2", "DE", 0, "Suture removal & post-op item", "start", row=3)
    d.n("cat_chi", "DE", 1, "Remove sutures,<br>check socket", row=3, uc="UC-32")
    d.n("lanh", "DE", 2, "Healing well?", "dec", row=3)
    d.n("bien_chung", "DE", 3, "Manage complication,<br>prescribe", row=3, uc=("UC-32", "UC-38"))
    d.n("end_bc", "DE", 4, "Book re-evaluation visit", "end", row=3, outcome="next")
    d.n("phuc_hinh", "DE", 2, "Need prosthesis<br>for missing tooth?", "dec", row=4)
    d.n("end_d", "DE", 3, "Completed; heal 4–8 wks -> Group D", "end", row=4, outcome="done")
    d.n("end_ok", "DE", 2, "Completed", "end", row=5, outcome="done")
    d.flow(("s", "hoi"), ("hoi", "an_toan"), ("an_toan", "thu_thuat", "Yes"), ("an_toan", "end_hoan", "No"),
           ("thu_thuat", "nho", "Extraction"), ("thu_thuat", "cat_loi", "Gingivoplasty"), ("thu_thuat", "rach", "Abscess"),
           ("rach", "end_ax"), ("nho", "dan_do"), ("cat_loi", "dan_do"), ("dan_do", "end_done"),
           ("s2", "cat_chi"), ("cat_chi", "lanh"), ("lanh", "bien_chung", "Inflamed / pain"),
           ("lanh", "phuc_hinh", "Yes"), ("bien_chung", "end_bc"),
           ("phuc_hinh", "end_d", "Yes"), ("phuc_hinh", "end_ok", "No"))
    out.append(d)

    # D — prosthodontics and implants; stack cross-lane Labo handoffs vertically
    d = Diagram("swimlane-d-phuc-hinh-implant.drawio", "D", ["CA", "DE", "SY"], "")
    d.n("s", "DE", 0, "Item due (from 02)", "start", row=1)
    d.n("loai", "DE", 1, "Prosthesis<br>type?", "dec", row=1)
    d.n("cbct", "DE", 2, "Review CBCT scan; scaling / perio prerequisite done", uc="UC-29")
    d.n("cay", "DE", 3, "Place Implant (~60 min), suture, prescribe", uc=("UC-32", "UC-38"))
    d.n("cho", "DE", 4, "Wait osseointegration (lower ~3, upper ~6 mo)", "wait")
    d.n("tich_hop", "DE", 5, "Implant<br>integrated?", "dec")
    d.n("end_cho", "DE", 5, "Recheck & wait longer", "end", row=1, outcome="next")
    d.n("abut", "DE", 6, "Place abutment", uc="UC-32")
    d.n("mai", "DE", 2, "Prep tooth / remove old crown, fit temporary", row=1, uc="UC-32")
    d.n("dau_ham", "DE", 2, "Primary & custom impression, bite registration", row=2, uc="UC-32")
    d.n("lay_dau", "DE", 7, "Take impression, create Lab order (teeth, shade, material, warranty)", row=1,
        uc=("UC-32", "UC-35"))
    d.n("labo", "SY", 8, "Save Lab order as NotSent (with warranty); auto-flag overdue", uc="UC-35")
    d.n("gui", "CA", 8, "Send to lab,<br>mark Sent", uc="UC-36")
    d.n("xuong", "CA", 9, "Wait for lab fabrication", "wait")
    d.n("nhan", "CA", 10, "Receive from lab,<br>mark Received", uc="UC-36")
    d.n("thu", "DE", 10, "Try-in framework / porcelain / wax denture (new visit)", row=1, uc="UC-32")
    d.n("dat", "DE", 11, "Fit & shade<br>OK?", "dec", row=1)
    d.n("rework", "CA", 11, "Mark Rework", uc="UC-36")
    d.n("gan", "DE", 12, "Cement / deliver prosthesis, adjust bite; mark Delivered", row=1, uc=("UC-32", "UC-36"))
    d.n("giao_sy", "SY", 12, "Set Lab order Delivered, record date & status log", uc="UC-36")
    d.n("end_done", "SY", 13, "Completed; recheck 1–2 weeks", "end", outcome="done")
    d.flow(("s", "loai"), ("loai", "cbct", "Implant"), ("loai", "mai", "Crown / bridge /<br>inlay / veneer"),
           ("loai", "dau_ham", "Removable denture"), ("cbct", "cay"), ("cay", "cho"), ("cho", "tich_hop"),
           ("tich_hop", "abut", "Yes"), ("tich_hop", "end_cho", "No"), ("abut", "lay_dau"),
           ("mai", "lay_dau"), ("dau_ham", "lay_dau"), ("lay_dau", "labo"), ("labo", "gui"),
           ("gui", "xuong"), ("xuong", "nhan"), ("nhan", "thu"), ("thu", "dat"),
           ("dat", "gan", "Yes"), ("dat", "rework", "No"), ("gan", "giao_sy"), ("giao_sy", "end_done"))
    d.e("rework", "gui", "Resend to lab", dashed=True)
    out.append(d)

    # E — basic orthodontics; stack cross-lane Labo handoffs vertically
    d = Diagram("swimlane-e-chinh-nha.drawio", "E", ["CA", "DE", "SY"], "")
    d.n("s", "DE", 0, "Ortho item due (from 02)", "start")
    d.n("tien_de", "DE", 1, "Prereqs done? scaling<br>(A), fillings (B),<br>ortho extraction (C)", "dec")
    d.n("end_td", "DE", 1, "Do prerequisite items first", "end", row=1, outcome="switch")
    d.n("gan", "DE", 2, "Bond brackets (~90 min), oral hygiene & elastics guide", uc="UC-32")
    d.n("end_n1", "DE", 3, "Book tightening every 4–6 wks", "end", outcome="next")
    d.n("s2", "DE", 0, "Ortho adjustment item", "start", row=2)
    d.n("siet", "DE", 1, "Check, adjust wire, change ties; rebond loose brackets", row=2, uc="UC-32")
    d.n("ket_qua", "DE", 2, "Ortho goal<br>achieved?", "dec", row=2)
    d.n("end_n2", "DE", 2, "Book next tightening, collect installment", "end", row=3, outcome="next")
    d.n("thao", "DE", 3, "Debond brackets, take impression, create retainer Lab order", row=2, uc=("UC-32", "UC-35"))
    d.n("labo", "SY", 3, "Save Lab order as NotSent; auto-flag overdue", uc="UC-35")
    d.n("gui", "CA", 4, "Send to lab,<br>mark Sent", uc="UC-36")
    d.n("cho", "CA", 5, "Wait for retainer lab", "wait")
    d.n("nhan", "CA", 6, "Receive from lab,<br>mark Received", uc="UC-36")
    d.n("giao", "DE", 6, "Deliver retainer, wear instructions; mark Delivered", row=2, uc=("UC-32", "UC-36"))
    d.n("giao_sy", "SY", 6, "Set Lab order Delivered, record date & status log", uc="UC-36")
    d.n("end_done", "SY", 7, "Completed; CareTask retention recall (02)", "end", outcome="done")
    d.flow(("s", "tien_de"), ("tien_de", "gan", "Yes"), ("tien_de", "end_td", "No"), ("gan", "end_n1"),
           ("s2", "siet"), ("siet", "ket_qua"), ("ket_qua", "thao", "Yes"), ("ket_qua", "end_n2", "No"),
           ("thao", "labo"), ("labo", "gui"), ("gui", "cho"), ("cho", "nhan"), ("nhan", "giao"), ("giao", "giao_sy"),
           ("giao_sy", "end_done"))
    out.append(d)
    return out


def main():
    n_services, n_plans = check_coverage()
    diagrams = build()
    if {d.group for d in diagrams} != set(GROUPS):
        sys.exit("every group needs exactly one diagram")
    n_steps = 0
    for d in diagrams:
        check_flow(d)
        n_steps += check_actors(d)
        layout(d)
        route_all(d)
    for d in diagrams:
        write(d)
        print(f"wrote {d.file}: {len(d.nodes)} nodes, {len(d.edges)} edges ({int(d.lane_w)}x{int(d.total_h)} px)")
    print(f"coverage ok: {n_services} seeder services in {len(GROUPS)} groups, {n_plans} plans checked")
    print(f"actors ok: lanes are USE-CASE-CATALOG actors or the system; {n_steps} steps match their use cases")
    print("flow ok; drawing ok: no edge crosses a node or overlaps another edge")


if __name__ == "__main__":
    main()
