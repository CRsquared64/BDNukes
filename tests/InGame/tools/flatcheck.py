#!/usr/bin/env python3
"""
Screenshot screen for the hard-edged / flat / washed-out look that recurring effect bugs produce (issue #26).
  python3 tests/InGame/tools/flatcheck.py <dir or files...> [--strict]
For every image it reports:
  vline / hline : the longest unbroken straight edge (as a share of the frame height / width) with a sharp step across it.
                  A real scene rarely has a long perfectly vertical step; a screen-filling sprite or wedge does. Horizontal lines
                  are common (horizon, a ribbon), so they only count when they are also very sharp and very long.
  slab          : the share of the frame covered by the biggest rectangle-like region of one flat colour with a hard edge against a lit surround.
  black         : the share of the frame covered by the biggest solid-black region that is NOT outer space (surrounded by lit pixels),
                  i.e. a sprite that went opaque black.
  pink          : the share of pixels in the washed-out pink/white range of the old 1 Tt bug.
A row is flagged SUSPECT when a metric passes its limit; review those frames by eye. Exit status 1 with --strict if any are flagged.
"""
import sys, os, glob
import numpy as np
from PIL import Image
from scipy import ndimage as ndi

LIM = dict(vline=0.45, hline=0.80, slab=0.08, black=0.08, pink=0.35)

def longest_run(mask, axis):
    """longest run of True along `axis` for each line, as a fraction of that length; returns the best fraction."""
    m = mask if axis == 0 else mask.T
    best = 0
    for col in m.T:                       # each column (axis 0) is a vertical line
        if not col.any(): continue
        d = np.diff(np.concatenate(([0], col.view(np.int8), [0])))
        s, e = np.where(d == 1)[0], np.where(d == -1)[0]
        if len(s): best = max(best, int((e - s).max()))
    return best / m.shape[0]

def analyse(path):
    im = Image.open(path).convert("RGB")
    w = 640; h = int(im.height * w / im.width)
    a = np.asarray(im.resize((w, h), Image.BILINEAR), dtype=np.float32) / 255.0
    L = 0.2126 * a[..., 0] + 0.7152 * a[..., 1] + 0.0722 * a[..., 2]
    gx = np.abs(np.diff(L, axis=1))[:-1, :]
    gy = np.abs(np.diff(L, axis=0))[:, :-1]
    # a hard step that persists over a window both sides (not a texture edge): compare 3-px means
    k = ndi.uniform_filter(L, size=(1, 5))
    stepx = np.abs(k[:, 6:] - k[:, :-6])
    k2 = ndi.uniform_filter(L, size=(5, 1))
    stepy = np.abs(k2[6:, :] - k2[:-6, :])
    v = longest_run(stepx > 0.10, 0)
    hz = longest_run((stepy > 0.18).T, 0)
    # flat, not-black regions
    sd = ndi.generic_filter(L[::2, ::2], np.std, size=5) if False else np.sqrt(np.maximum(ndi.uniform_filter(L ** 2, 7) - ndi.uniform_filter(L, 7) ** 2, 0))
    flat = (sd < 0.004) & (L > 0.12)
    lab, n = ndi.label(flat); slab = 0.0
    if n:
        sizes = np.bincount(lab.ravel()); sizes[0] = 0
        for i in np.argsort(sizes)[::-1][:4]:
            if i == 0 or sizes[i] < 0.04 * flat.size: break
            reg = lab == i
            ys, xs = np.where(reg)
            if reg.sum() / float((ys.max() - ys.min() + 1) * (xs.max() - xs.min() + 1)) < 0.85: continue      # ragged shapes (clouds, glows) are fine; slabs are rectangles
            outer = ndi.binary_dilation(reg, iterations=3) & ~reg
            inner = reg & ~ndi.binary_erosion(reg, iterations=3)
            if not outer.any() or not inner.any(): continue
            # the neighbourhood must be lit (a planet's limb against black space is a legitimate hard edge) and the step across the edge sharp
            ol = ndi.uniform_filter(L, 5)[outer]; il = ndi.uniform_filter(L, 5)[inner]
            n_out = min(len(ol), len(il))
            lit = ol > 0.08
            if lit.mean() < 0.6: continue
            sharp = (np.abs(np.sort(ol)[:n_out] - np.sort(il)[:n_out]) > 0.12).mean()
            if sharp > 0.5: slab = max(slab, sizes[i] / flat.size)
    # solid black regions that are not space: black pixels whose region touches no frame border and has lit pixels around it
    blk = L < 0.02
    lab, n = ndi.label(blk); black = 0.0
    if n:
        sizes = np.bincount(lab.ravel()); sizes[0] = 0
        border = set(np.unique(np.concatenate([lab[0], lab[-1], lab[:, 0], lab[:, -1]])))
        for i in np.argsort(sizes)[::-1][:6]:
            if i == 0 or i in border: continue
            ring = ndi.binary_dilation(lab == i, iterations=6) & ~(lab == i)
            if ring.any() and L[ring].mean() > 0.12: black = max(black, sizes[i] / blk.size)
    pink = float(((a[..., 0] > 0.82) & (a[..., 1] > 0.55) & (a[..., 1] < 0.85) & (a[..., 2] > 0.62) & (a[..., 2] < 0.9)).mean())
    return dict(vline=v, hline=hz, slab=slab, black=black, pink=pink)

def main():
    args = [x for x in sys.argv[1:] if not x.startswith("--")]
    files = []
    for x in args:
        files += sorted(glob.glob(os.path.join(x, "*.png")) + glob.glob(os.path.join(x, "*.jpg"))) if os.path.isdir(x) else [x]
    bad = 0
    print("%-48s %6s %6s %6s %6s %6s" % ("image", "vline", "hline", "slab", "black", "pink"))
    for f in files:
        try: r = analyse(f)
        except Exception as e: print(f, "failed:", e); continue
        flags = [k for k in LIM if r[k] > LIM[k]]
        bad += bool(flags)
        print("%-48s %6.2f %6.2f %6.2f %6.2f %6.2f %s" % (os.path.basename(f)[:48], r["vline"], r["hline"], r["slab"], r["black"], r["pink"], ("SUSPECT " + ",".join(flags)) if flags else ""))
    print("%d of %d suspect" % (bad, len(files)))
    if bad and "--strict" in sys.argv: sys.exit(1)

if __name__ == "__main__": main()
