#!/usr/bin/env python3
"""Draws Dustlife's Workshop cover: the war on one day of a simulated run, in the style of PZA's Supply Lines' cover. Author: PZA. GPLv3+.

  python tools/make_cover.py <snapshots.jsonl> <edges.tsv> <day> <out.jpg>
(needs Pillow + numpy; the snapshots come from Dustlife.Balance --snapshots, the map files stay outside the repo)
"""
import json
import math
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

snap, edges, day, out = sys.argv[1], sys.argv[2], int(sys.argv[3]), sys.argv[4]
S, W, H = 3, 1280, 720                                   # drawn at 3x, then scaled down
BG, INK, DIM, ROAD = (36, 31, 27), (240, 226, 203), (184, 172, 154), (84, 72, 66)
# the colours of the game map (Dustlife/Game/DustlifeMapUi.cs)
SIDES = {"defaultEmpireFactionSID": ("United Cities", (82, 148, 226)), "1083-gamedata.base": ("Holy Nation", (236, 196, 92)),
         "11624-Dialogue (10).mod": ("Shek Kingdom", (212, 104, 70))}
OTHER = (128, 116, 104)
d = next(x for x in map(json.loads, open(snap, encoding="utf-8")) if x["day"] == day)
P = d["places"]
side = lambda f: SIDES[f][1] if f in SIDES else OTHER

SCALE, CX, CY = 652 / 284000, 926, 356                   # the world is about 280,000 units across; north is -Z
px = lambda x, z: (S * (CX + x * SCALE), S * (CY + z * SCALE))
im = Image.new("RGB", (W * S, H * S), BG)

# each major's ground: tinted round the places it holds, nearest holder wins, soft edges
gx, gy = np.meshgrid(np.arange(0, W, 2), np.arange(0, H, 2))
near = np.full(gx.shape, 1e9)
tint = np.zeros(gx.shape + (3,))
for p in P:
    if not p["Owner"]:
        continue
    x, y = CX + p["X"] * SCALE, CY + p["Z"] * SCALE
    dist = np.hypot(gx - x, gy - y)
    m = dist < near
    near[m] = dist[m]
    tint[m] = side(p["Owner"]) if p["Owner"] in SIDES else BG
a = np.clip((34 - near) / 14, 0, 1)[..., None] * 0.34
ground = Image.fromarray(np.uint8(np.array(BG) * (1 - a) + tint * a)).filter(ImageFilter.GaussianBlur(3)).resize(im.size, Image.LANCZOS)
im.paste(ground)
dr = ImageDraw.Draw(im)
font = lambda n, bold=False: ImageFont.truetype("segoeuib.ttf" if bold else "segoeui.ttf", int(n * S))

for line in open(edges, encoding="utf-8"):
    c = line.rstrip("\n").split("\t")
    if c[0] == "E":
        dr.line([px(float(c[2]), float(c[3])), px(float(c[5]), float(c[6]))], fill=ROAD, width=S)

for p in P:
    x, y = px(p["X"], p["Z"])
    major, base = p["Owner"] in SIDES, p["Kind"] == "Base"
    r = S * ((5.5 if base else 3.6) if major else 2.2)
    dr.ellipse([x - r, y - r, x + r, y + r], fill=side(p["Owner"]), outline=BG, width=S)


def arrow(a, b, col, w, dash=0.0, head=11.0, bend=0.12, stop=13.0):
    """A curved arrow from a to b, stopping short of b; dashed for a plan or a column."""
    (x0, y0), (x1, y1) = a, b
    L = math.hypot(x1 - x0, y1 - y0)
    if L < S * 24:
        return
    mx, my = (x0 + x1) / 2 - (y1 - y0) * bend, (y0 + y1) / 2 + (x1 - x0) * bend
    pts = [((1 - t) ** 2 * x0 + 2 * t * (1 - t) * mx + t * t * x1, (1 - t) ** 2 * y0 + 2 * t * (1 - t) * my + t * t * y1) for t in np.linspace(0, 1, 400)]
    pts = [q for q in pts if math.hypot(q[0] - x1, q[1] - y1) > S * stop]
    tip = pts[-1]
    back = next(q for q in reversed(pts) if math.hypot(q[0] - tip[0], q[1] - tip[1]) > S * head * 0.9)
    run, body = 0.0, [q for q in pts if math.hypot(q[0] - tip[0], q[1] - tip[1]) > S * head * 0.7]
    for q, n in zip(body, body[1:]):
        run += math.hypot(n[0] - q[0], n[1] - q[1])
        if not dash or (run / (S * dash)) % 2 < 1.15:
            dr.line([q, n], fill=col, width=int(S * w))
    an = math.atan2(tip[1] - back[1], tip[0] - back[0])
    dr.polygon([tip] + [(tip[0] - S * head * math.cos(an + k), tip[1] - S * head * math.sin(an + k)) for k in (0.46, -0.46)], fill=col)


light = lambda c: tuple(int(v + (255 - v) * 0.35) for v in c)
at = lambda i: px(P[i]["X"], P[i]["Z"])
for p in d["plans"]:
    if p["Faction"] in SIDES:
        arrow(at(p["From"]), at(p["Target"]), light(side(p["Faction"])), 2.0, dash=5, head=9)
seen = set()
for m in d["marches"]:
    if m["Faction"] not in SIDES or (m["Role"], m["Home"], m["Target"]) in seen:
        continue
    seen.add((m["Role"], m["Home"], m["Target"]))
    start = at(m["Home"]) if m["Home"] >= 0 else px(m["X"], m["Z"])
    arrow(start, at(m["Target"]), side(m["Faction"]) if m["Role"] == "Invader" else (160, 206, 110), 3.6 if m["Role"] == "Invader" else 2.6,
          dash=0 if m["Role"] == "Invader" else 3, head=13 if m["Role"] == "Invader" else 10, bend=0.12 if m["Role"] == "Invader" else -0.18)

SIEGE = (255, 92, 60)
taken = [(at(s["Target"])[0] - S * 13, at(s["Target"])[1] - S * 13, at(s["Target"])[0] + S * 13, at(s["Target"])[1] + S * 13) for s in d["sieges"]]
for t in sorted({s["Target"] for s in d["sieges"]}):
    x, y = at(t)
    glow = Image.new("L", im.size, 0)
    ImageDraw.Draw(glow).ellipse([x - S * 24, y - S * 24, x + S * 24, y + S * 24], fill=150)
    im.paste(SIEGE, (0, 0), glow.filter(ImageFilter.GaussianBlur(S * 9)))
    dr.ellipse([x - S * 11, y - S * 11, x + S * 11, y + S * 11], outline=SIEGE, width=int(S * 2.6))
    f, name = font(17, True), P[t]["Name"]
    w, h = dr.textlength(name, font=f), S * 22
    for bx, by in ((x - w / 2, y - S * 37), (x + S * 17, y - h / 2), (x - w - S * 17, y - h / 2), (x - w / 2, y + S * 14)):
        if all(bx > c or bx + w < b or by > e or by + h < q for b, q, c, e in taken):
            break
    taken.append((bx, by, bx + w, by + h))
    dr.text((bx, by), name, font=f, fill=INK, stroke_width=S * 2, stroke_fill=BG)

dr.text((S * 50, S * 40), "Dustlife", font=font(76, True), fill=INK)
dr.text((S * 54, S * 142), "Kenshi's factions at war,\nwith or without you", font=font(27), fill=DIM, spacing=S * 4)
y = 292
for key, (name, col) in SIDES.items():
    dr.ellipse([S * 56, S * (y + 4), S * 74, S * (y + 22)], fill=col)
    dr.text((S * 90, S * (y - 3)), name, font=font(21), fill=INK)
    y += 36
y += 22
rows = [("siege", "a town under siege"), ("march", "warbands on the march"), ("plan", "an attack being planned"), ("food", "supplies for a siege")]
for kind, text in rows:
    if kind == "siege":
        dr.ellipse([S * 58, S * (y + 3), S * 78, S * (y + 23)], outline=SIEGE, width=int(S * 2.6))
    else:
        col, w, dash, head = {"march": (SIDES["11624-Dialogue (10).mod"][1], 3.6, 0, 13), "plan": (light(SIDES["defaultEmpireFactionSID"][1]), 2.0, 5, 9),
                              "food": ((160, 206, 110), 2.6, 3, 10)}[kind]
        arrow((S * 54, S * (y + 13)), (S * 102, S * (y + 13)), col, w, dash, head, bend=0, stop=8)
    dr.text((S * 110, S * (y - 3)), text, font=font(21), fill=DIM)
    y += 36
dr.text((S * 54, S * 652), "Meitou code mod  |  Beta", font=font(20), fill=DIM)
im.resize((W, H), Image.LANCZOS).save(out, quality=93)
print(out, sorted({P[s["Target"]]["Name"] for s in d["sieges"]}))
