#!/usr/bin/env python3
"""Builds Ships/VAB/O.D.I.N. Trainer.craft: a small orbital station from stock parts, BDArmory-free except the BDNukes railgun and
defence controller. Part blocks (modules, resources) are taken from two reference craft files so the format is the game's own:
  python3 tools/dev/make-odin-trainer.py <craft with railgun/battery/sas/rtg/dish> <craft with probeStackLarge> <out.craft>
"""
import random, re, sys

def blocks(path):
    L = open(path, encoding="utf-8").read().split("\n")
    out = {}; i = 0
    while i < len(L):
        if L[i] == "PART" and L[i + 1] == "{":
            j = i + 2; depth = 1; seg = [L[i], L[i + 1]]
            while depth > 0:
                t = L[j].strip()
                if t == "{": depth += 1
                elif t == "}": depth -= 1
                seg.append(L[j]); j += 1
            m = re.match(r"\tpart = (.+)_\d+$", seg[2])
            out.setdefault(m.group(1), seg)
            i = j
        else: i += 1
    return out

def fmt(v): return "%.9g" % v
def vec(*a): return ",".join(fmt(x) for x in a)
def nodev(p, d): return "%s_%s" % ("|".join(fmt(x) for x in p), "|".join(fmt(x) for x in d))

A, B, OUT = sys.argv[1:4]
ref = blocks(A); ref.update({k: v for k, v in blocks(B).items() if k not in ref})
random.seed(21)
UP, DOWN = (0, 1, 0), (0, -1, 0)
# name: (own nodes {id: (pos, dir)}, rotation quaternion, offset of the part origin from the previous node it hangs on)
Q0 = (0, 0, 0, 1); QR = (-0.70710678, 0, 0, 0.70710678); QF = (1, 0, 0, 0)
parts = [
    # name, parent index, parent node, own node, rot, nodes
    ("probeStackLarge", None, None, None, Q0, {"top": ((0, .19, 0), UP), "bottom": ((0, -.19, 0), DOWN)}),
    ("asasmodule1-2", 0, "top", "bottom", Q0, {"top": ((0, .25, 0), UP), "bottom": ((0, -.25, 0), DOWN)}),
    ("batteryBankLarge", 1, "top", "bottom", Q0, {"top": ((0, .11, 0), UP), "bottom": ((0, -.142, 0), DOWN)}),
    ("bdnukesODINController", 2, "top", "bottom", Q0, {"top": ((0, .4, 0), UP), "bottom": ((0, -.4, 0), DOWN)}),
    ("bdnukesNuclearRailgun", 3, "top", "bottom", QR, {"bottom": ((0, 0, 0), (0, 0, -1))}),
    ("rtg", 0, "bottom", "top", Q0, {"top": ((0, .3268025, 0), UP), "bottom": ((0, -.3268025, 0), DOWN)}),
    ("rtg", 5, "bottom", "top", Q0, {"top": ((0, .3268025, 0), UP), "bottom": ((0, -.3268025, 0), DOWN)}),
    ("rtg", 6, "bottom", "top", Q0, {"top": ((0, .3268025, 0), UP), "bottom": ((0, -.3268025, 0), DOWN)}),
    ("commDish", 7, "bottom", "bottom", QF, {"bottom": ((0, -.13, 0), DOWN)}),
]
Y0 = 20.0
pos = []; ids = []
for k, (name, par, pn, on, q, nodes) in enumerate(parts):
    ids.append("%s_%d" % (name, 4293000000 + random.randint(1, 900000000)))
    if par is None: pos.append((0.0, Y0, 0.0)); continue
    pp = pos[par]; pnode = parts[par][5][pn][0]
    node_world = (pp[0] + pnode[0], pp[1] + pnode[1], pp[2] + pnode[2])
    own = nodes[on][0]
    if q == QF: own = (own[0], -own[1], own[2])           # flipped 180 degrees about X
    if q == QR: own = (own[0], 0.0, 0.0)                    # the barrel's breech is its origin
    pos.append((node_world[0] - own[0], node_world[1] - own[1], node_world[2] - own[2]))

def ctrl_block():
    b = list(ref["bdnukesNuclearRailgun"])
    head = [l for l in b if True]
    # keep the railgun block's header lines, drop its modules, add the controller's own
    cut = next(i for i, l in enumerate(b) if l == "\tMODULE")
    return b[:cut] + ["\tMODULE", "\t{", "\t\tname = ModuleNukeDefenceController", "\t\tisEnabled = True", "\t\tarmed = True", "\t\tstagingEnabled = True", "\t\tEVENTS", "\t\t{", "\t\t}", "\t\tACTIONS", "\t\t{", "\t\t}", "\t\tUPGRADESAPPLIED", "\t\t{", "\t\t}", "\t}", "\t}"]

out = ["ship = O.D.I.N. Trainer", "version = 1.12.5",
       "description = A small orbital defence station for learning O.D.I.N.: stock probe core and SAS module, a big battery, RTGs and a dish, topped with the O.D.I.N. defence controller and one nuclear railgun. Launch it as one stack (it needs a lifter that can carry about 15 tonnes to orbit)\\nthen open the strike planner (railgun) or arm the controller in its part menu (asteroids).",
       "type = VAB", "size = 2.5,18.2,2.5", "steamPublishedFileId = 0", "persistentId = 2718281828", "rot = 0,0,0,0",
       "missionFlag = Squad/Flags/default", "vesselType = Station", "OverrideDefault = False,False,False,False",
       "OverrideActionControl = 0,0,0,0", "OverrideAxisControl = 0,0,0,0", "OverrideGroupNames = ,,,"]
for k, (name, par, pn, on, q, nodes) in enumerate(parts):
    src = ctrl_block() if name == "bdnukesODINController" else list(ref[name])
    # header = everything before the first EVENTS/MODULE/RESOURCE-level block; rebuilt, the rest kept
    cut = next(i for i, l in enumerate(src) if l in ("\tEVENTS", "\tMODULE", "\tRESOURCE", "\tACTIONS"))
    tail = src[cut:]
    h = ["PART", "{", "\tpart = " + ids[k], "\tpartName = Part", "\tpersistentId = %d" % random.randint(1000000000, 4200000000)]
    p = pos[k]; rel = (0, 0, 0) if par is None else tuple(a - b for a, b in zip(p, pos[par]))
    h += ["\tpos = " + vec(*p), "\tattPos = 0,0,0", "\tattPos0 = " + vec(*(p if par is None else rel)),
          "\trot = " + vec(*q), "\tattRot = " + vec(*(q if par is None else Q0)), "\tattRot0 = " + vec(*(Q0 if par is None else q)),
          "\tmir = 1,1,1", "\tsymMethod = Radial", "\tautostrutMode = Off", "\trigidAttachment = False",
          "\tistg = -1", "\tresPri = 0", "\tdstg = 0", "\tsidx = -1", "\tsqor = -1", "\tsepI = -1", "\tattm = 0",
          "\tsameVesselCollision = False", "\tmodCost = 0", "\tmodMass = 0", "\tmodSize = 0,0,0"]
    for c, (n2, par2, pn2, on2, q2, nodes2) in enumerate(parts):
        if par2 == k: h.append("\tlink = " + ids[c])
    for nid, (np_, nd) in nodes.items():
        other = None
        for c, (n2, par2, pn2, on2, q2, nodes2) in enumerate(parts):
            if par2 == k and pn2 == nid: other = ids[c]
        if par is not None and par == par and nid == on and k != 0: other = ids[par]
        # a node can also be the child's own node joined to the parent
        if other: h.append("\tattN = %s,%s_%s_%s" % (nid, other, nodev(np_, nd), nodev(np_, nd)))
        else: h.append("\tattN = %s,Null_0_%s_%s" % (nid, nodev(np_, nd), nodev(np_, nd)))
    out += h + tail
open(OUT, "w", encoding="utf-8", newline="\n").write("\n".join(out) + "\n")
print("wrote", OUT, len(parts), "parts")
