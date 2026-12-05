#!/usr/bin/env python3
"""
Top-down images for the ground textures and forest details of terrain v3 (numpy + PIL only).

Inputs (written by generate_terrain_heightmap.py): Art/Blender/Export/world_ground_*.png, world_ground_layers.json,
world_forest_species.json, world_forest_understory.json, world_terrain_meta.json and /tmp/world_height_grid.npy.

Outputs (TERRAIN_PREVIEW_DIR): terrain-ground-splat-topdown.png, terrain-ground-layer-weights.png,
terrain-ground-biome-id-topdown.png, terrain-forest-detail-topdown.png, terrain-forest-detail-zoom-*.png
"""

import json
import math
import os
import sys

import numpy as np
from PIL import Image, ImageDraw

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from render_terrain_heatmap import compute_hillshade, load_font  # noqa: E402
from terrain_ground import DETAIL, LAYERS, composite_rgb, downsample_maps  # noqa: E402
from terrain_species import BIOME_COLORS, BIOMES, SPECIES  # noqa: E402
from terrain_understory import UNDERSTORY  # noqa: E402

PREVIEW_DIR = os.environ.get("TERRAIN_PREVIEW_DIR", "/cursor/stores/bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254/media/terrain")
BG = (22, 25, 31)
HALF = 3072.0


def load_json(p):
    with open(p, "r", encoding="utf-8") as f:
        return json.load(f)


def load_ground(export_dir):
    out = {}
    for key, fn in (("ctrl0", "world_ground_splat0_4096.png"), ("ctrl1", "world_ground_splat1_4096.png"), ("detail", "world_ground_detail_4096.png")):
        out[key] = np.asarray(Image.open(os.path.join(export_dir, fn)).convert("RGBA"))
    out["biome_id"] = np.asarray(Image.open(os.path.join(export_dir, "world_biome_id_4096.png")))
    return out


class View:
    """World box (x0, z0 south-west corner, size metres) mapped to a square pixel image at (pad_l, pad_t)."""

    def __init__(self, x0, z0, size, px, pad_l=70, pad_t=72):
        self.x0, self.z0, self.size, self.px, self.pad_l, self.pad_t = x0, z0, size, px, pad_l, pad_t

    def w2p(self, x, z):
        return (self.pad_l + (x - self.x0) / self.size * self.px, self.pad_t + (self.z0 + self.size - z) / self.size * self.px)

    def w2i(self, x, z):
        return ((x - self.x0) / self.size * self.px, (self.z0 + self.size - z) / self.size * self.px)

    @property
    def ppm(self):
        return self.px / self.size


def shade(rgb01, hs):
    return np.clip(rgb01 * (0.62 + 0.45 * (hs[..., None] - 0.4)) * 255.0 * 1.3, 0, 255).astype(np.uint8)


def hillshade_north_up(h, size_px):
    hs, _ = compute_hillshade(np.flipud(h), 3.0)
    hs = hs[:2048, :2048]
    if size_px != 2048:
        hs = np.asarray(Image.fromarray(hs.astype(np.float32)).resize((size_px, size_px), Image.BILINEAR))
    return hs


def water_layer(img_rgb, view, h, meta):
    n = h.shape[0]
    xs = view.x0 + (np.arange(view.px) + 0.5) / view.px * view.size
    zs = view.z0 + view.size - (np.arange(view.px) + 0.5) / view.px * view.size
    ix = np.clip(np.round((xs + HALF) / 3.0).astype(int), 0, n - 1)
    iz = np.clip(np.round((zs + HALF) / 3.0).astype(int), 0, n - 1)
    wm = h[iz][:, ix] <= meta["water_y_m"] + 0.02
    img_rgb[wm] = (img_rgb[wm].astype(np.float32) * 0.25 + np.array([40, 110, 170]) * 0.75).astype(np.uint8)
    return img_rgb


def ground_crop(gr, view, h, meta, with_hs=True):
    """Ground composite for a view box, from the 4096 maps (1.5 m/px) resampled to view.px, shaded and with water."""
    res = 4096
    c0 = int(round((view.x0 + HALF) / 1.5))
    c1 = int(round((view.x0 + view.size + HALF) / 1.5))
    r0 = int(round((HALF - (view.z0 + view.size)) / 1.5))
    r1 = int(round((HALF - view.z0) / 1.5))
    c0, c1, r0, r1 = max(c0, 0), min(c1, res), max(r0, 0), min(r1, res)
    sub = {k: gr[k][r0:r1, c0:c1] for k in ("ctrl0", "ctrl1", "detail")}
    f = max((c1 - c0) // view.px, 1)
    if f > 1:
        rr, cc = (r1 - r0) // f * f, (c1 - c0) // f * f
        sub = downsample_maps({k: v[:rr, :cc] for k, v in sub.items()}, f)
    else:
        sub = {k: v.astype(np.float32) for k, v in sub.items()}
    rgb = composite_rgb(sub["ctrl0"], sub["ctrl1"], sub["detail"])
    im = Image.fromarray((rgb * 255).astype(np.uint8)).resize((view.px, view.px), Image.BILINEAR if f > 1 else Image.BICUBIC)
    rgb = np.asarray(im).astype(np.float32) / 255.0
    if with_hs:
        hh = h
        n = hh.shape[0]
        ixs = np.clip(np.round((view.x0 + (np.arange(view.px) + 0.5) / view.px * view.size + HALF) / 3.0).astype(int), 0, n - 1)
        izs = np.clip(np.round((view.z0 + view.size - (np.arange(view.px) + 0.5) / view.px * view.size + HALF) / 3.0).astype(int), 0, n - 1)
        hs_full, _ = compute_hillshade(h, 3.0)
        hs = hs_full[izs][:, ixs]
        rgb8 = shade(rgb, hs)
    else:
        rgb8 = (rgb * 255).astype(np.uint8)
    rgb8 = water_layer(rgb8, view, h, meta)
    img = Image.fromarray(rgb8).convert("RGBA")
    over = Image.new("RGBA", img.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(over)
    vf = View(view.x0, view.z0, view.size, view.px, pad_l=0, pad_t=0)
    for rv in meta["rivers"].values():
        pts = [vf.w2p(x, z) for x, z in rv["pts"]]
        wpx = max(2, int(round((rv["w0"] + rv["w1"]) * vf.ppm)))
        col = (150, 235, 255, 190) if rv["kind"] == "upper" else (60, 150, 230, 190)
        d.line(pts, fill=col, width=min(wpx, 160), joint="curve")
    return np.asarray(Image.alpha_composite(img, over).convert("RGB"))


def draw_frame(view, title, sub, meta, legend, notes, rivers=True, grid=None, pad_r=390, map_img=None, tick_fmt="{:+d}m"):
    pad_b = 60
    cw = view.pad_l + view.px + pad_r
    ch = view.pad_t + view.px + pad_b
    canvas = Image.new("RGB", (cw, max(ch, 760 if legend else ch)), BG)
    if map_img is not None:
        canvas.paste(map_img, (view.pad_l, view.pad_t))
    d = ImageDraw.Draw(canvas)
    ft, fs, fl, fm = load_font(20), load_font(13), load_font(12), load_font(11)
    d.text((view.pad_l, 16), title, fill=(242, 246, 252), font=ft)
    d.text((view.pad_l, 45), sub, fill=(165, 180, 200), font=fs)
    d.rectangle([view.pad_l, view.pad_t, view.pad_l + view.px - 1, view.pad_t + view.px - 1], outline=(140, 155, 175), width=2)
    if grid:
        c = math.ceil(view.x0 / grid) * grid
        while c <= view.x0 + view.size:
            px, _ = view.w2p(c, view.z0)
            d.line([(px, view.pad_t), (px, view.pad_t + view.px)], fill=(70, 78, 90), width=1)
            d.text((px - 18, view.pad_t + view.px + 8), tick_fmt.format(int(c)), fill=(185, 195, 210), font=fm)
            c += grid
        c = math.ceil(view.z0 / grid) * grid
        while c <= view.z0 + view.size:
            _, py = view.w2p(view.x0, c)
            d.line([(view.pad_l, py), (view.pad_l + view.px, py)], fill=(70, 78, 90), width=1)
            d.text((6, py - 7), tick_fmt.format(int(c)), fill=(185, 195, 210), font=fm)
            c += grid
    lx0 = view.pad_l + view.px + 24
    y = view.pad_t
    for head, items in legend:
        d.text((lx0, y), head, fill=(235, 240, 248), font=fs)
        y += 22
        for kind, col, text in items:
            if kind == "box":
                d.rectangle([lx0, y + 1, lx0 + 22, y + 16], fill=col, outline=(200, 210, 225))
            elif kind == "dot":
                d.ellipse([lx0 + 5, y + 3, lx0 + 17, y + 15], fill=col, outline=(15, 18, 22))
            elif kind == "line":
                d.line([(lx0, y + 9), (lx0 + 24, y + 9)], fill=col, width=3)
            elif kind == "sq":
                d.rectangle([lx0 + 4, y + 3, lx0 + 18, y + 15], fill=col, outline=(15, 18, 22))
            elif kind == "tri":
                d.polygon([(lx0 + 11, y + 2), (lx0 + 4, y + 16), (lx0 + 18, y + 16)], fill=col, outline=(15, 18, 22))
            d.text((lx0 + 30, y + 2), text, fill=(220, 228, 240), font=fm)
            y += 19
        y += 10
    for i, ln in enumerate(notes):
        d.text((lx0, y + i * 17), ln, fill=(240, 245, 255) if i == 0 else (185, 198, 215), font=fs if i == 0 else fm)
    return canvas, d


LAYER_SW = [("box", tuple(int(c * 255) for c in l["rgb"]), "L%d %s" % (l["index"], l["key"])) for l in LAYERS]
DETAIL_SW = [("box", tuple(int(c * 255) for c in dd["rgb"]), "%s: %s" % (dd["channel"], dd["key"])) for dd in DETAIL]


def img_ground_topdown(gr, h, meta, trail_json, out):
    view = View(-HALF, -HALF, 2 * HALF, 2048)
    base = ground_crop(gr, view, h, meta)
    legend = [
        ("TERRAIN LAYERS (2 control maps)", LAYER_SW),
        ("DETAIL OVERLAYS (independent map)", DETAIL_SW),
    ]
    notes = ["GROUND TEXTURE EXPORT", "world_ground_splat0/1_4096.png: 8 weights", "world_ground_detail_4096.png: 4 overlays",
             "4096 px = 1.5 m per pixel", "blue = water surface, rivers drawn on top", "dark clearings = packed earth / mud"]
    canvas, d = draw_frame(view, "DEFOREST THE FOREST v3 - GROUND TEXTURES (splat map composite, %d x %d m)" % (2 * HALF, 2 * HALF),
                           "Per-biome base mix + slope rock + riverbank gravel + mud on trails, clearings and clear-cuts | snow / scree / needle litter / moss overlays",
                           meta, legend, notes, grid=800, map_img=Image.fromarray(base))
    canvas.save(out)


def img_layer_sheet(gr, out):
    cols, rows, ps = 4, 3, 512
    f = 4096 // ps
    f0 = downsample_maps({k: gr[k] for k in ("ctrl0", "ctrl1", "detail")}, f)
    chans = [(f0["ctrl0"][..., k], "L%d %s" % (k, LAYERS[k]["key"])) for k in range(4)] + [(f0["ctrl1"][..., k], "L%d %s" % (4 + k, LAYERS[4 + k]["key"])) for k in range(4)]
    chans += [(f0["detail"][..., k], "detail %s: %s" % (DETAIL[k]["channel"], DETAIL[k]["key"])) for k in range(4)]
    canvas = Image.new("RGB", (cols * ps + (cols + 1) * 12, rows * (ps + 30) + 70), BG)
    d = ImageDraw.Draw(canvas)
    d.text((12, 12), "GROUND WEIGHT MAPS - one channel per panel (white = weight 1), north up, %d px panels (from the 4096 export)" % ps, fill=(242, 246, 252), font=load_font(18))
    fl = load_font(13)
    for i, (arr, name) in enumerate(chans):
        r, c = divmod(i, cols)
        x = 12 + c * (ps + 12)
        y = 52 + r * (ps + 30)
        g = np.clip(255.0 * (np.clip(arr, 0, 255) / 255.0) ** 0.7, 0, 255).astype(np.uint8)
        rgb = np.stack([g, g, g], axis=-1)
        canvas.paste(Image.fromarray(rgb), (x, y + 24))
        d.text((x, y + 4), name + "  (mean %.1f%%)" % (100.0 * float(arr.mean()) / 255.0), fill=(225, 232, 244), font=fl)
    canvas.save(out)


def img_biome_ids(gr, h, meta, out):
    view = View(-HALF, -HALF, 2 * HALF, 2048)
    b = gr["biome_id"][::2, ::2].astype(np.int32)
    bc = np.zeros((9, 3), dtype=np.float32)
    bc[0] = (40, 110, 170)
    for i in range(1, 8):
        bc[i] = np.array(BIOME_COLORS[i]) if not isinstance(BIOME_COLORS, dict) else np.array(BIOME_COLORS[i])
    hs = hillshade_north_up(h, 2048)
    rgb = bc[b] / 255.0
    base = shade(rgb, hs)
    legend = [("BIOME ID MAP (R8 PNG)", [("box", tuple(int(c) for c in bc[0]), "0 open sea")] +
                                        [("box", tuple(int(c) for c in bc[i]), "%d %s" % (i, BIOMES[i]["name"])) for i in range(1, 8)])]
    canvas, d = draw_frame(view, "DEFOREST THE FOREST v3 - BIOME ID MAP (world_biome_id_4096.png)", "Same biome ids as world_forest_species.json; Unity uses it to pick the base ground mix",
                           meta, legend, ["Per-biome base mix", "see world_ground_layers.json"], grid=800, map_img=Image.fromarray(base))
    canvas.save(out)


TREE_RGB = {i: tuple(int(c * 255) for c in s["color"]) for i, s in SPECIES.items()}


def draw_openings(d, view, ujs, glade_w=2, only_box=True):
    op = ujs["openings"]
    for g in op["glades"]:
        cx, cy = view.w2p(g["x"], g["z"])
        rx, rz = g["radius_x_m"] * view.ppm, g["radius_z_m"] * view.ppm
        a = math.radians(g["angle_deg"])
        pts = []
        for t in np.linspace(0, 2 * math.pi, 40):
            ex, ez = rx * math.cos(t), rz * math.sin(t)
            pts.append((cx + ex * math.cos(a) + ez * math.sin(a), cy - (ex * math.sin(a) - ez * math.cos(a)) * 1.0))
        d.line(pts + [pts[0]], fill=(120, 255, 120, 255), width=glade_w)
    for c in op["clear_cuts"]:
        for lx, lz, lr in c["lobe_list"]:
            cx, cy = view.w2p(lx, lz)
            r = lr * view.ppm * 0.9
            d.ellipse([cx - r, cy - r, cx + r, cy + r], outline=(255, 150, 40, 255), width=glade_w)
    for t in op["trails"]:
        p = t["polyline"]
        pts = [view.w2p(p[i], p[i + 1]) for i in range(0, len(p), 2)]
        col = (255, 235, 150, 255) if t["kind"] == "road" else ((255, 190, 90, 255) if t["kind"] == "haul_trail" else (240, 240, 240, 255))
        d.line(pts, fill=col, width=max(1, int(round(t["width_m"] * view.ppm * (1.0 if view.ppm > 0.8 else 0.0) + (1 if view.ppm <= 0.8 else 0)))))


def draw_understory(d, view, us, box_pad=20.0):
    sel = np.where((us["x"] > view.x0 - box_pad) & (us["x"] < view.x0 + view.size + box_pad) & (us["z"] > view.z0 - box_pad) & (us["z"] < view.z0 + view.size + box_pad))[0]
    ppm = view.ppm
    order = np.argsort(us["species_id"][sel])
    for k in sel[order]:
        sid = int(us["species_id"][k])
        x, y = view.w2p(float(us["x"][k]), float(us["z"][k]))
        col = UNDERSTORY[sid]["sym"] + (235,)
        sc = float(us["scale"][k])
        if sid == 1:
            r = max(2.0, 1.1 * sc * ppm)
            d.ellipse([x - r, y - r, x + r, y + r], fill=col, outline=(15, 40, 15, 255))
        elif sid == 2:
            r = max(1.5, 0.8 * sc * ppm)
            d.ellipse([x - r, y - r, x + r, y + r], fill=col)
        elif sid == 3:
            r = max(2.5, 1.0 * sc * ppm)
            d.rectangle([x - r, y - r, x + r, y + r], fill=col, outline=(30, 30, 35, 255))
        elif sid == 4:
            r = max(2.0, 0.6 * sc * ppm)
            d.ellipse([x - r, y - r, x + r, y + r], fill=col, outline=(70, 40, 15, 255))
        elif sid == 5:
            a = math.radians(float(us["yaw_deg"][k]))
            L = 2.0 * sc * ppm
            d.line([(x - math.sin(a) * L, y + math.cos(a) * L), (x + math.sin(a) * L, y - math.cos(a) * L)], fill=col, width=max(2, int(0.7 * ppm)))
        elif sid == 6:
            d.ellipse([x - 2, y - 2, x + 2, y + 2], fill=col)
        elif sid == 7:
            d.ellipse([x - 2, y - 2, x + 2, y + 2], fill=col)
        elif sid == 8:
            r = max(3.0, 1.0 * sc * ppm)
            d.polygon([(x, y - r), (x - r, y + r), (x + r, y + r)], fill=col, outline=(40, 25, 10, 255))


def draw_trees(d, view, tr, filled=True):
    sel = np.where((tr["x"] > view.x0 - 12) & (tr["x"] < view.x0 + view.size + 12) & (tr["z"] > view.z0 - 12) & (tr["z"] < view.z0 + view.size + 12))[0]
    for k in sel:
        x, y = view.w2p(float(tr["x"][k]), float(tr["z"][k]))
        r = max(2.0, float(tr["crown_radius_m"][k]) * view.ppm * 0.75)
        c = TREE_RGB[int(tr["species_id"][k])]
        d.ellipse([x - r, y - r, x + r, y + r], fill=c + (118,), outline=c + (210,))


def forest_legend(us_counts):
    sp = [("dot", TREE_RGB[i], "%s (tree)" % s["name"]) for i, s in SPECIES.items()]
    items = []
    shapes = {1: "dot", 2: "dot", 3: "sq", 4: "dot", 5: "line", 6: "dot", 7: "dot", 8: "tri"}
    for i, u in UNDERSTORY.items():
        items.append((shapes[i], u["sym"], "%s (%d)" % (u["name_de"], us_counts.get(u["key"], 0))))
    open_items = [("line", (120, 255, 120), "Glade / Lichtung (tree-free)"), ("line", (255, 150, 40), "Clear-cut / Kahlschlag lobes"),
                  ("line", (255, 190, 90), "Haul trail"), ("line", (240, 240, 240), "Footpath"), ("line", (255, 235, 150), "Forest road")]
    return [("TREES (crown circles)", sp), ("UNDERSTORY & DEADWOOD", items), ("OPENINGS", open_items)]


def img_forest_topdown(gr, h, meta, tr, us, ujs, out):
    view = View(-HALF, -HALF, 2 * HALF, 2048)
    base = ground_crop(gr, view, h, meta)
    base = (base.astype(np.float32) * 0.62).astype(np.uint8)
    img = Image.fromarray(base).convert("RGBA")
    over = Image.new("RGBA", img.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(over)
    # trees: 1-2 px dots by species
    px = np.clip(((tr["x"] + HALF) / (2 * HALF) * 2047).astype(int), 1, 2045)
    pz = np.clip(((HALF - tr["z"]) / (2 * HALF) * 2047).astype(int), 1, 2045)
    arr = np.asarray(over).copy()
    cols = np.array([TREE_RGB[i] for i in range(1, 9)], dtype=np.uint8)[tr["species_id"] - 1]
    for dy, dx in ((0, 0), (0, 1), (1, 0)):
        arr[pz + dy, px + dx, :3] = cols
        arr[pz + dy, px + dx, 3] = 255
    over = Image.fromarray(arr)
    d = ImageDraw.Draw(over)
    # understory density as faint dots for non-tree understory classes (boulders, stumps, logs)
    for sid in (3, 4, 5, 8):
        s = np.where(us["species_id"] == sid)[0]
        ux = np.clip(((us["x"][s] + HALF) / (2 * HALF) * 2047).astype(int), 0, 2046)
        uz = np.clip(((HALF - us["z"][s]) / (2 * HALF) * 2047).astype(int), 0, 2046)
        a2 = np.asarray(over).copy()
        a2[uz, ux, :3] = UNDERSTORY[sid]["sym"]
        a2[uz, ux, 3] = 255
        over = Image.fromarray(a2)
    d = ImageDraw.Draw(over)
    draw_openings(d, view_frame(view), ujs, glade_w=2)
    img = Image.alpha_composite(img, over).convert("RGB")
    legend = forest_legend(ujs["counts_total"])
    notes = ["FOREST DETAIL (full map)", "%d trees, %d understory items" % (ujs["tree_count"], ujs["item_count"]),
             "%d glades, %d clear-cuts, %d trails" % (len(ujs["openings"]["glades"]), len(ujs["openings"]["clear_cuts"]), len(ujs["openings"]["trails"])),
             "boulders / stumps / logs / debris shown as 1px dots", "bushes, ferns, mushrooms: see zoom images"]
    canvas, dd = draw_frame(view, "DEFOREST THE FOREST v3 - FOREST DETAIL: TREES, CLEARINGS, CLEAR-CUTS, TRAILS, UNDERSTORY",
                            "100,000 trees (dots by species) with density cut-outs for glades, clear-cuts and trails over the ground textures; zoom images show every understory item",
                            meta, legend, notes, grid=800, map_img=img, rivers=True)
    canvas.save(out)


def view_frame(view):
    """The overlay layers are drawn on an image-sized RGBA, so use a view without padding offsets."""
    return View(view.x0, view.z0, view.size, view.px, pad_l=0, pad_t=0)


def img_zoom(gr, h, meta, tr, us, ujs, name, cx, cz, size, title, out, px=1500):
    view = View(cx - size / 2, cz - size / 2, size, px)
    base = ground_crop(gr, view, h, meta)
    img = Image.fromarray(base).convert("RGBA")
    over = Image.new("RGBA", img.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(over)
    vf = view_frame(view)
    draw_trees(d, vf, tr)
    draw_openings(d, vf, ujs, glade_w=3)
    draw_understory(d, vf, us)
    img = Image.alpha_composite(img, over).convert("RGB")
    legend = forest_legend(ujs["counts_total"])
    sel = (us["x"] > view.x0) & (us["x"] < view.x0 + size) & (us["z"] > view.z0) & (us["z"] < view.z0 + size)
    nt = int(np.count_nonzero((tr["x"] > view.x0) & (tr["x"] < view.x0 + size) & (tr["z"] > view.z0) & (tr["z"] < view.z0 + size)))
    notes = [title, "%d m x %d m window (%.1f px/m)" % (size, size, view.ppm), "%d trees, %d understory items in view" % (nt, int(sel.sum())),
             "centre x %+d, z %+d" % (cx, cz)]
    canvas, dd = draw_frame(view, "DEFOREST THE FOREST v3 - FOREST DETAIL ZOOM: %s" % title.upper(),
                            "Ground textures + tree crowns + understory / deadwood symbols | blue = water", meta, legend, notes, grid=100 if size <= 600 else 200, map_img=img, rivers=True)
    canvas.save(out)


def densest(us, tr, biome_id, bid, win=240.0):
    sel = np.where(tr["biome_id"] == bid)[0]
    if sel.size == 0:
        return None
    ci = np.floor((tr["x"][sel] + HALF) / win).astype(np.int64) * 100000 + np.floor((tr["z"][sel] + HALF) / win).astype(np.int64)
    u, inv, cnt = np.unique(ci, return_inverse=True, return_counts=True)
    m = sel[inv == int(np.argmax(cnt))]
    return float(np.mean(tr["x"][m])), float(np.mean(tr["z"][m]))


def main():
    repo = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
    ex = os.path.join(repo, "Art", "Blender", "Export")
    out_dir = PREVIEW_DIR
    os.makedirs(out_dir, exist_ok=True)
    meta = load_json(os.path.join(ex, "world_terrain_meta.json"))
    sj = load_json(os.path.join(ex, "world_forest_species.json"))
    ujs = load_json(os.path.join(ex, "world_forest_understory.json"))
    tr = {k: np.array(v) for k, v in sj["trees"].items() if k != "note"}
    us = {k: np.array(v) for k, v in ujs["items"].items()}
    h = np.load("/tmp/world_height_grid.npy").astype(np.float32)
    gr = load_ground(ex)

    img_ground_topdown(gr, h, meta, ujs, os.path.join(out_dir, "terrain-ground-splat-topdown.png"))
    img_layer_sheet(gr, os.path.join(out_dir, "terrain-ground-layer-weights.png"))
    img_biome_ids(gr, h, meta, os.path.join(out_dir, "terrain-ground-biome-id-topdown.png"))
    img_forest_topdown(gr, h, meta, tr, us, ujs, os.path.join(out_dir, "terrain-forest-detail-topdown.png"))

    op = ujs["openings"]
    cuts = sorted(op["clear_cuts"], key=lambda c: -c["approx_area_m2"])
    zooms = [("camp", 0.0, 0.0, 500, "start camp, forest road and first glades")]
    if cuts:
        zooms.append(("clearcut", cuts[0]["x"], cuts[0]["z"], 360, "clear-cut %s with stumps, slash piles and haul trail" % cuts[0]["id"]))
        if len(cuts) > 1:
            zooms.append(("clearcut-2", cuts[1]["x"], cuts[1]["z"], 360, "clear-cut %s" % cuts[1]["id"]))
    for bid, nm, ttl in ((5, "oldgrowth", "old-growth forest (biome 5): ferns, mushrooms, fallen logs"), (3, "moor", "moor (biome 3): reeds, dark bushes, logs"),
                         (6, "burnt", "burnt forest (biome 6): charred logs, ash piles"), (4, "rock-edge", "rock edge (biome 4): boulders and scree")):
        c = densest(us, tr, None, bid, 260.0)
        if c:
            zooms.append((nm, c[0], c[1], 360, ttl))
    sn = gr["detail"][..., 0][::8, ::8].astype(np.float32)
    win = 40
    if sn.shape[0] >= win:
        best, bi, bj = -1.0, 0, 0
        for i in range(0, sn.shape[0] - win, 10):
            for j in range(0, sn.shape[1] - win, 10):
                v = float(sn[i:i + win, j:j + win].mean())
                if v > best:
                    best, bi, bj = v, i, j
        cxs = -HALF + (bj + win / 2) * 8 * 1.5
        czs = HALF - (bi + win / 2) * 8 * 1.5
        zooms.append(("highland", cxs, czs, 480, "highland: snow, scree and rock (detail overlays)"))
    for nm, x, z, size, ttl in zooms:
        img_zoom(gr, h, meta, tr, us, ujs, nm, int(x), int(z), size, ttl, os.path.join(out_dir, "terrain-forest-detail-zoom-%s.png" % nm))
        print("[GroundMaps] zoom", nm, int(x), int(z))
    print("[GroundMaps] done ->", out_dir)


if __name__ == "__main__":
    main()
