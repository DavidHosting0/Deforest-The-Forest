#!/usr/bin/env python3
"""
Tree species layout for terrain v3 (numpy only). Maps the 7 forest biomes of docs/world-map-design.md and the 8 wood
species of docs/tree-wood-economy-design.md (section 1.2) onto the 6144 m open-world map.

Biome ids follow world-map-design.md section 2.3 (0 = no forest cell). Species ids follow the numbering of the table in
tree-wood-economy-design.md section 1.2. Imported by tools/generate_terrain_heightmap.py; the species map is written to
Art/Blender/Export/world_forest_species.json.
"""

import json
import math

import numpy as np

from terrain_landmarks import _box_max, _box_mean, smoothstep

SPECIES = {
    1: dict(key="charred_dead", name="Verkohltes Brandholz", tree_def="TreeDef_CharredDead", group="CharredDead",
            color=(0.30, 0.29, 0.31), height_m=8.0, crown=0.30),
    2: dict(key="softwood", name="Tiefland-Fichte", tree_def="TreeDef_Softwood", group="Softwood",
            color=(0.10, 0.42, 0.14), height_m=10.0, crown=0.42),
    3: dict(key="resin_tree", name="Harz-Kiefer", tree_def="TreeDef_ResinTree", group="ResinTree",
            color=(0.66, 0.20, 0.10), height_m=13.0, crown=0.40),
    4: dict(key="hardwood", name="Huegel-Eiche", tree_def="TreeDef_Hardwood", group="Hardwood",
            color=(0.90, 0.50, 0.08), height_m=14.0, crown=0.50),
    5: dict(key="swamp_cypress", name="Moor-Zypresse", tree_def="TreeDef_SwampCypress", group="SwampCypress",
            color=(0.50, 0.46, 0.14), height_m=15.0, crown=0.45),
    6: dict(key="golden_maple", name="Gold-Ahorn", tree_def="TreeDef_GoldenMaple", group="Hardwood",
            color=(1.00, 0.86, 0.06), height_m=16.5, crown=0.50),
    7: dict(key="ancient_sequoia", name="Urwald-Mammutbaum", tree_def="TreeDef_AncientSequoia", group="AncientSequoia",
            color=(0.02, 0.26, 0.30), height_m=28.0, crown=0.30),
    8: dict(key="ironwood", name="Urwald-Eisenholz", tree_def="TreeDef_Ironwood", group="AncientSequoia",
            color=(0.62, 0.20, 0.78), height_m=21.0, crown=0.40),
}

BIOMES = {
    1: dict(name="Softwood Lowlands (Biome 1)", short="Lowland"),
    2: dict(name="Hilly Hardwood Terrain (Biome 2)", short="Hill country"),
    3: dict(name="Swamp / Moor (Biome 3)", short="Moor"),
    4: dict(name="Stony / Rocky edge (Biome 4)", short="Rock edge"),
    5: dict(name="Ancient Old-Growth Forest, southwest (Biome 5)", short="Old-growth SW"),
    6: dict(name="Burnt / Dead Forest scars (Biome 6)", short="Burnt"),
    7: dict(name="Elevated Plateaus, rim and top (Biome 7)", short="Plateau"),
}

BIOME_COLORS = {1: (110, 200, 90), 2: (235, 150, 60), 3: (140, 170, 60), 4: (170, 170, 190), 5: (20, 140, 150),
                6: (150, 140, 150), 7: (230, 90, 90)}

BURNT_PATCHES = [
    dict(id="6A", name="East Ash Scar", x=1050.0, z=620.0, r=260.0, soft=70.0),
    dict(id="6B", name="SE Cinder Hollow", x=1500.0, z=-1300.0, r=300.0, soft=80.0),
]

OLD_GROWTH = dict(cx=-800.0, cz=-1100.0, rx=950.0, rz=900.0)
GRID_CELL_M = 64.0

BIOME_RULES = {
    1: "lowland tier (ground below +26 m) outside every other biome: 100% Softwood",
    2: "hill country (+26 m and above, not plateau/rock/moor/old-growth/burnt): Hardwood base, ResinTree ~22-40% "
       "(more on the lower hill edge), GoldenMaple on the upper ridges (ground above +60 m) and around the Cascade Highland "
       "plateau (v3 stand-in for the design's north overlook P2)",
    3: "moor basin (generator moor weight > 0.45): 100% SwampCypress",
    4: "rock edge: within ~40 m of steep rock (slope > 32 deg) or non-plateau ground above +110 m: 60% Softwood, 40% ResinTree",
    5: "southwest old-growth ellipse around (-800, -1100): 95% AncientSequoia, 5% Ironwood",
    6: "two ash scars 6A (1050, 620) r=260 m and 6B (1500, -1300) r=300 m: 100% CharredDead",
    7: "plateau top and rim (plateau mask > 0.35, plus the two flat playable mesas): 100% Softwood",
}


def build_biome_map(ctx):
    """Returns (biome int8 grid, fields dict). ctx: h, gx, gz, slope, plateau_masks, moor_basin, mesas, step."""
    h, gx, gz, slope = ctx["h"], ctx["gx"], ctx["gz"], ctx["slope"]
    pms = ctx["plateau_masks"]
    pm_any = np.maximum.reduce(pms)
    plateau = pm_any > 0.35
    for _, _, mx, mz, mr, *_ in ctx["mesas"]:
        plateau |= np.hypot(gx - mx, gz - mz) < mr + 35.0

    burnt = np.zeros(h.shape, dtype=bool)
    for bp in BURNT_PATCHES:
        burnt |= np.hypot(gx - bp["x"], gz - bp["z"]) < bp["r"]

    moor = ctx["moor_basin"] > 0.45

    og = OLD_GROWTH
    edge_noise = 1.0 + 0.12 * ctx["noise"](gx, gz, 0.0016, 2, 1771)
    old = (((gx - og["cx"]) / og["rx"]) ** 2 + ((gz - og["cz"]) / og["rz"]) ** 2) * edge_noise < 1.0

    steep = (slope > 32.0).astype(np.float64)
    rock_prox = _box_mean(_box_max(steep, 12), 8) > 0.40
    rocky = rock_prox | ((h >= 110.0) & ~plateau)

    biome = np.where(h < 26.0, 1, 2).astype(np.int8)
    biome[rocky] = 4
    biome[old] = 5
    biome[moor] = 3
    biome[burnt] = 6
    biome[plateau] = 7

    ridge_w = smoothstep(60.0, 88.0, h) * (~plateau)
    p2_blur = _box_mean(pms[0].astype(np.float64), 120)
    p2_w = smoothstep(0.02, 0.25, p2_blur) * (~plateau)
    return biome, dict(ridge_w=ridge_w, p2_w=p2_w)


TREE_TARGET = 100000
MIN_TREE_SPACING_M = 6.0
CANDIDATE_SPACING_M = 8.0
MIN_FOREST_DENSITY = 0.08
BIOME_DENSITY_BOOST = {1: 1.18, 2: 1.18, 3: 1.0, 4: 1.0, 5: 1.0, 6: 1.0, 7: 1.18}


def _spaced_pick(px, pz, order, min_dist, half):
    """Greedy blue-noise rejection in the given order; returns the boolean mask of kept candidates."""
    cell = min_dist / math.sqrt(2.0)
    nc = int(math.ceil(2.0 * half / cell)) + 5
    occx = [[None] * nc for _ in range(nc)]
    keep = np.zeros(px.shape[0], dtype=bool)
    d2 = min_dist * min_dist
    cx = ((px + half) / cell).astype(int) + 2
    cz = ((pz + half) / cell).astype(int) + 2
    xs, zs = px.tolist(), pz.tolist()
    cxl, czl = cx.tolist(), cz.tolist()
    for i in order.tolist():
        x, z, a, b = xs[i], zs[i], cxl[i], czl[i]
        ok = True
        for da in range(-2, 3):
            row = occx[a + da]
            for db in range(-2, 3):
                q = row[b + db]
                if q is not None and (q[0] - x) ** 2 + (q[1] - z) ** 2 < d2:
                    ok = False
                    break
            if not ok:
                break
        if ok:
            occx[a][b] = (x, z)
            keep[i] = True
    return keep


def densify_forest(h, forest, biome, step, half, target=TREE_TARGET, seed=4242, report=None):
    """Forest placeholder sampler: jittered candidates, per-biome density boost, blue-noise minimum spacing, exact target count.

    Uses the same forest-density field as before (already zero on water, cliffs, rock, summits, landmark pads, start clearing,
    road), so placement rules are unchanged; only the number of trees and the spacing rule differ.
    """
    rng = np.random.default_rng(seed)
    nn = h.shape[0]
    xs = np.arange(-half + CANDIDATE_SPACING_M * 0.5, half, CANDIDATE_SPACING_M)
    gx, gz = np.meshgrid(xs, xs)
    jit = CANDIDATE_SPACING_M * 0.95
    px = np.clip(gx + (rng.random(gx.shape) - 0.5) * jit, -half + 4.0, half - 4.0).ravel()
    pz = np.clip(gz + (rng.random(gx.shape) - 0.5) * jit, -half + 4.0, half - 4.0).ravel()
    ix = np.clip(np.round((px + half) / step).astype(int), 0, nn - 1)
    iz = np.clip(np.round((pz + half) / step).astype(int), 0, nn - 1)
    dens = forest[iz, ix]
    boost = np.array([1.0] + [BIOME_DENSITY_BOOST[i] for i in range(1, 8)])[biome[iz, ix].astype(int).clip(0, 7)]
    ok = dens > MIN_FOREST_DENSITY
    px, pz, ix, iz, dens, boost = px[ok], pz[ok], ix[ok], iz[ok], dens[ok], boost[ok]
    u = rng.random(px.shape[0])
    order_key = rng.random(px.shape[0])

    scale = 0.55
    best = None
    for _ in range(6):
        pick = u < np.clip(dens * boost * scale, 0.0, 1.0)
        idx = np.where(pick)[0]
        idx = idx[np.argsort(order_key[idx])]
        kept = _spaced_pick(px, pz, idx, MIN_TREE_SPACING_M, half)
        n = int(kept.sum())
        best = kept
        if report is not None:
            report.append((scale, n))
        if target <= n <= target * 1.03:
            break
        scale *= (target * 1.015 / max(n, 1)) ** 1.1
    sel = np.where(best)[0]
    if sel.shape[0] > target:
        sel = np.sort(rng.choice(sel, size=target, replace=False))
    px, pz, ix, iz = px[sel], pz[sel], ix[sel], iz[sel]
    py = h[iz, ix]
    n = px.shape[0]
    return dict(x=px, z=pz, y=py, height=np.full(n, 12.0), radius=np.full(n, 5.0), high=np.zeros(n), rot=rng.random(n) * 6.2831853)


def pick_species(b, y, ridge_w, p2_w, u, v):
    """Species id per tree from biome id, ground height and two uniform randoms (the rules of BIOME_RULES)."""
    sp = np.zeros(b.shape[0], dtype=np.int8)
    sp[b == 1] = 2
    sp[b == 3] = 5
    sp[b == 6] = 1
    sp[b == 7] = 2
    m4 = b == 4
    sp[m4] = np.where(u[m4] < 0.60, 2, 3)
    m5 = b == 5
    sp[m5] = np.where(u[m5] < 0.95, 7, 8)
    m2 = b == 2
    p_maple = np.clip(0.50 * ridge_w + 0.45 * p2_w, 0.0, 0.60) + 0.03
    p_resin = 0.22 + 0.18 * (1.0 - smoothstep(26.0, 48.0, y))
    pick = np.where(u < p_maple, 6, np.where(v < p_resin, 3, 4))
    sp[m2] = pick[m2]
    return sp


def assign_species(trees, biome, fields, step, half, seed=9917):
    """Adds species/biome per cone and re-sizes the cones by species height. Returns counts per biome and species."""
    n = trees["x"].shape[0]
    rng = np.random.default_rng(seed)
    nn = biome.shape[0]
    ix = np.clip(np.round((trees["x"] + half) / step).astype(int), 0, nn - 1)
    iz = np.clip(np.round((trees["z"] + half) / step).astype(int), 0, nn - 1)
    b = biome[iz, ix].astype(np.int8)
    y = trees["y"]
    u = rng.random(n)
    v = rng.random(n)
    sp = pick_species(b, y, fields["ridge_w"][iz, ix], fields["p2_w"][iz, ix], u, v)

    species_h = np.array([0.0] + [SPECIES[i]["height_m"] for i in range(1, 9)])
    crown = np.array([0.0] + [SPECIES[i]["crown"] for i in range(1, 9)])
    scale = 0.85 + 0.40 * rng.random(n)
    hgt = species_h[sp] * scale
    trees["species"] = sp
    trees["biome"] = b
    trees["height"] = hgt
    trees["radius"] = hgt * crown[sp]
    trees["high"] = np.zeros(n)

    counts = {}
    for bi in BIOMES:
        sel = b == bi
        counts[bi] = {i: int(np.count_nonzero(sel & (sp == i))) for i in SPECIES}
    return counts


def species_colors_array(sp):
    tab = np.zeros((9, 3))
    for i, s in SPECIES.items():
        tab[i] = s["color"]
    return tab[sp]


def export_species_json(path, trees, biome, counts, step, half, burnt=BURNT_PATCHES):
    n = trees["x"].shape[0]
    cells = int(round(2.0 * half / GRID_CELL_M))
    bi_rows, sp_rows = [], []
    ix_cell = np.clip(((trees["x"] + half) / GRID_CELL_M).astype(int), 0, cells - 1)
    iz_cell = np.clip(((trees["z"] + half) / GRID_CELL_M).astype(int), 0, cells - 1)
    tally = np.zeros((cells, cells, 9), dtype=np.int32)
    np.add.at(tally, (iz_cell, ix_cell, trees["species"].astype(int)), 1)
    centre = (np.arange(cells) + 0.5) * GRID_CELL_M - half
    nn = biome.shape[0]
    for r in range(cells):
        ri = min(max(int(round((centre[r] + half) / step)), 0), nn - 1)
        brow, srow = [], []
        for c in range(cells):
            ci = min(max(int(round((centre[c] + half) / step)), 0), nn - 1)
            t = tally[r, c]
            srow.append(str(int(np.argmax(t[1:]) + 1)) if t[1:].sum() > 0 else "0")
            brow.append(str(int(biome[ri, ci])))
        bi_rows.append("".join(brow))
        sp_rows.append("".join(srow))

    cid = iz_cell * cells + ix_cell
    order = np.argsort(cid, kind="stable")
    cell_start = np.searchsorted(cid[order], np.arange(cells * cells + 1)).tolist()

    def col(a, nd):
        return [round(float(v), nd) for v in np.asarray(a)[order]]

    data = {
        "version": 1,
        "coordinate_system": "Same as world_terrain_meta.json / world_landmarks.json: x = east, z = north in metres, origin = map "
                             "centre (range -3072..+3072), y = ground height in metres (0 m = start clearing).",
        "source_docs": ["tree-wood-economy-design.md section 1.2 (8 species)", "world-map-design.md section 2.3 (biomes)"],
        "species": [dict(id=i, key=s["key"], name_de=s["name"], tree_def=s["tree_def"], biome_tree_group=s["group"],
                         cone_color_rgb=[round(c, 3) for c in s["color"]], reference_height_m=s["height_m"])
                    for i, s in SPECIES.items()],
        "biomes": [dict(id=i, name=b["name"], rule=BIOME_RULES[i]) for i, b in BIOMES.items()],
        "burnt_patches": [dict(p) for p in burnt],
        "old_growth_ellipse": dict(OLD_GROWTH),
        "counts_by_biome": {BIOMES[bi]["name"]: {SPECIES[i]["key"]: c for i, c in cs.items() if c} for bi, cs in counts.items()},
        "counts_total": {SPECIES[i]["key"]: int(sum(counts[bi][i] for bi in BIOMES)) for i in SPECIES},
        "tree_count": int(n),
        "cell_grid": {
            "cell_size_m": GRID_CELL_M, "cells_per_side": cells, "origin_x_m": -half, "origin_z_m": -half,
            "row_order": "row 0 = z -3072 (south), ascending z; column 0 = x -3072 (west)",
            "biome_id_rows": bi_rows, "dominant_species_id_rows": sp_rows,
            "note": "digits: biome id (1..7) per cell centre / dominant tree species id (1..8, 0 = no trees in the cell)",
        },
        "cell_start": cell_start,
        "trees": {
            "note": "Per-tree columnar arrays of equal length: one entry per forest cone placeholder (finite, no regrowth). Sorted by 64 m cell "
                    "(cell index = row * 96 + col): cell_start[i]..cell_start[i+1] slices the arrays for cell i.",
            "x": col(trees["x"], 1), "z": col(trees["z"], 1), "y": col(trees["y"], 1),
            "species_id": [int(v) for v in trees["species"][order]], "biome_id": [int(v) for v in trees["biome"][order]],
            "height_m": col(trees["height"], 1), "crown_radius_m": col(trees["radius"], 1),
            "yaw_deg": [int(round(math.degrees(float(v)))) % 360 for v in trees["rot"][order]],
        },
    }
    with open(path, "w", encoding="utf-8") as f:
        json.dump(data, f, separators=(",", ":"))
    return data
