#!/usr/bin/env python3
"""
Forest understory and deadwood for terrain v3: bushes, ferns, boulders, stumps (clear-cuts and old stumps), fallen logs,
swamp reeds, mushroom/moss clusters and debris piles. numpy placement + export (Art/Blender/Export/world_forest_understory.json)
and flat-shaded low-poly stand-in meshes for the Blender renders (Unity uses the Tripo props listed in UNDERSTORY).

Placement rules: no items in water (reeds excepted), on cliffs, on trails, on landmark pads, or within 2 m of a tree trunk.
Clear-cuts get dense stumps, glades get a ring of bushes, burnt forest gets charred logs and ash piles.
"""

import json
import math
import os

import numpy as np

from terrain_landmarks import smoothstep
from terrain_species import GRID_CELL_M, SPECIES, _spaced_pick, pick_species

try:
    import bpy  # noqa: F401
    HAVE_BPY = True
except ImportError:
    HAVE_BPY = False

UNDERSTORY = {
    1: dict(key="undergrowth_bush", name_de="Unterholz-Busch", unity_prop="UndergrowthBush", model_hint="Assets/_Project/Art/Models/Environment/Props/UndergrowthBush",
            variants=["SummerGreen", "AutumnDry", "SwampDark"], harvest="branches_bark", sym=(70, 190, 70)),
    2: dict(key="fern_cluster", name_de="Farn", unity_prop="UndergrowthBush", model_hint="no dedicated fern prop yet: use UndergrowthBush scaled 0.55 flat, or a new Tripo FernCluster (variants Green, Dry)",
            variants=["Green", "Dry"], harvest="none", sym=(150, 235, 90)),
    3: dict(key="boulder", name_de="Felsbrocken", unity_prop="RockBoulderCluster", model_hint="Assets/_Project/Art/Models/Environment/Props/RockBoulderCluster",
            variants=["GreyGranite", "MossyForest", "CharredBasalt"], harvest="stone", sym=(170, 170, 185)),
    4: dict(key="tree_stump", name_de="Baumstumpf", unity_prop="Stump_LowPoly", model_hint="Art/Blender/Export/Stump_LowPoly.fbx (tree_species_id picks the bark tint)",
            variants=["FreshCut", "Weathered", "Burnt"], harvest="none", sym=(235, 200, 140)),
    5: dict(key="fallen_log", name_de="Totholz-Stamm", unity_prop="FallenDeadLog", model_hint="Assets/_Project/Art/Models/Environment/Props/FallenDeadLog",
            variants=["WeatheredBrown", "MossySwamp", "CharredBlack"], harvest="raw_log + wood_chips", sym=(200, 120, 60)),
    6: dict(key="swamp_reeds", name_de="Moor-Schilf", unity_prop="SwampStumpReeds", model_hint="Assets/_Project/Art/Models/Environment/Props/SwampStumpReeds",
            variants=["MoorGreen", "DryReed"], harvest="peat_biomass", sym=(120, 200, 170)),
    7: dict(key="mushroom_moss", name_de="Pilz-Moos-Gruppe", unity_prop="MushroomMossCluster", model_hint="Assets/_Project/Art/Models/Environment/Props/MushroomMossCluster",
            variants=["RedCap", "AmberCap", "GlowSwamp"], harvest="mushrooms_moss", sym=(230, 70, 120)),
    8: dict(key="debris_pile", name_de="Rinden-Trümmerhaufen", unity_prop="DebrisBarkPile", model_hint="Assets/_Project/Art/Models/Environment/Props/DebrisBarkPile",
            variants=["FreshChips", "BurntAsh", "PeatMulch"], harvest="wood_chips + branches_bark", sym=(255, 150, 40)),
}

BIOME_FACTORS = {
    "bush": {1: 1.0, 2: 1.0, 3: 0.5, 4: 0.35, 5: 0.9, 6: 0.1, 7: 0.7},
    "fern": {1: 0.4, 2: 0.8, 3: 1.0, 4: 0.2, 5: 2.0, 6: 0.0, 7: 0.5},
    "stump": {1: 1.0, 2: 1.0, 3: 0.2, 4: 0.5, 5: 0.3, 6: 2.0, 7: 1.0},
    "log": {1: 0.7, 2: 0.8, 3: 1.4, 4: 0.4, 5: 2.4, 6: 3.0, 7: 0.5},
    "mushroom": {1: 0.15, 2: 0.5, 3: 1.6, 4: 0.1, 5: 3.0, 6: 0.0, 7: 0.2},
    "debris": {1: 1.0, 2: 1.0, 3: 1.0, 4: 1.0, 5: 1.0, 6: 6.0, 7: 1.0},
}

DENSITY_RULES = [
    "candidates: 4 m jittered grid; acceptance = density_per_ha / 10000 * 16; all densities use the forest density after clearings (fo)",
    "bush: 16/ha * fo * biomeFactor * (1 + 1.2 * gladeRim); fern: 14/ha * fo * biomeFactor (B5 x2); boulder: 2/ha * (0.3 + 5 * slopeBand(14-26 deg up, 38-52 down) + 2.5 * riverbank(1.5-18 m) + 1.5 * biome4)",
    "stump: 1/ha * fo * biomeFactor (B6 x2) + 420/ha * cutMask^2 + 6/ha * gladeMask; log: 1.6/ha * fo * biomeFactor + 6/ha * cutMask; mushroom: 3/ha * fo * biomeFactor; "
    "debris: 0.4/ha * fo * biomeFactor (B6 x6) + 12/ha * cutMask; reeds: 80/ha * shore(-0.5..16 m from water) * (1 for moor, 0.5 elsewhere)",
    "rejections: water (reeds allowed down to the water line), slope > 42 deg (boulders 55 deg), trail > 0.35, landmark pad padMask > 0.05, within 1.8 m of a tree trunk, stumps >= 2.4 m apart",
]


def _tree_occupancy(trees, half, res=4096):
    cell = 2.0 * half / res
    occ = np.zeros((res, res), dtype=bool)
    ci = np.clip(((trees["x"] + half) / cell).astype(int), 1, res - 2)
    ri = np.clip(((trees["z"] + half) / cell).astype(int), 1, res - 2)
    for dr in (-1, 0, 1):
        for dc in (-1, 0, 1):
            occ[ri + dr, ci + dc] = True
    return occ


def _node(f, ix, iz):
    return f[iz, ix]


def place_understory(h, forest, slope, biome, bfields, feats, trees, step, half, seed=5150, scale_all=1.0):
    rng = np.random.default_rng(seed)
    nn = h.shape[0]
    cs = 4.0
    xs = np.arange(-half + 6.0, half - 6.0, cs)
    gx, gz = np.meshgrid(xs, xs)
    px = (gx + (rng.random(gx.shape) - 0.5) * cs * 0.95).ravel()
    pz = (gz + (rng.random(gx.shape) - 0.5) * cs * 0.95).ravel()
    ix = np.clip(np.round((px + half) / step).astype(int), 0, nn - 1)
    iz = np.clip(np.round((pz + half) / step).astype(int), 0, nn - 1)
    fo = np.clip(forest * (1.0 - feats["tree_clear"]), 0.0, 1.0)[iz, ix]
    hh, sl, bb = h[iz, ix], slope[iz, ix], biome[iz, ix].astype(int)
    dw = np.clip(feats["dwater"], -60.0, 400.0)[iz, ix]
    cut, gl, pad = feats["cut_w"][iz, ix], feats["glade_w"][iz, ix], feats["pad_w"][iz, ix]
    res = feats["trail_w"].shape[0]
    cell = 2.0 * half / res
    tr = feats["trail_w"][np.clip(((pz + half) / cell).astype(int), 0, res - 1), np.clip(((px + half) / cell).astype(int), 0, res - 1)] / 255.0
    occ = _tree_occupancy(trees, half, res)
    occupied = occ[np.clip(((pz + half) / cell).astype(int), 0, res - 1), np.clip(((px + half) / cell).astype(int), 0, res - 1)]
    sea = feats["sea"][iz, ix]

    land = (hh > -4.5 + 0.4) & ~sea
    base_ok = land & (tr < 0.35) & (pad < 0.05) & ~occupied
    fo_u = np.clip(fo * 1.4, 0.0, 1.0)
    rim = gl * (1.0 - gl) * 4.0
    cut_edge = cut * (1.0 - cut) * 4.0
    area = cs * cs / 10000.0

    def bf(name):
        t = np.zeros(8)
        for k, v in BIOME_FACTORS[name].items():
            t[k] = v
        return t[bb]

    slope_band = smoothstep(14.0, 26.0, sl) * (1.0 - smoothstep(38.0, 52.0, sl))
    bank = (1.0 - smoothstep(1.5, 18.0, dw)) * (dw > 1.5)
    dens = {
        1: 16.0 * fo_u * bf("bush") * (1.0 + 1.2 * rim) * (sl < 30.0),
        2: 14.0 * fo_u * bf("fern") * (sl < 30.0),
        3: 2.0 * (0.3 + 5.0 * slope_band + 2.5 * bank + 1.5 * (bb == 4)),
        5: (1.6 * fo_u * bf("log") + 6.0 * cut) * (sl < 28.0),
        6: 80.0 * smoothstep(-0.5, 1.5, dw) * (1.0 - smoothstep(5.0, 16.0, dw)) * np.where(bb == 3, 1.0, 0.5) * (sl < 30.0),
        7: 3.0 * fo_u * bf("mushroom") * (sl < 30.0),
        8: (0.4 * fo_u * bf("debris") + 12.0 * cut) * (sl < 30.0),
    }
    stump_d = 1.0 * fo_u * bf("stump") * (sl < 30.0) + 420.0 * cut * cut + 6.0 * gl
    dens[4] = stump_d

    out = {k: [] for k in ("x", "z", "y", "species_id", "variant_id", "tree_species_id", "biome_id", "yaw_deg", "scale")}

    def emit(tid, sel, yaw=None, scale=None, variant=None, tree_sp=None):
        n = int(sel.sum()) if sel.dtype == bool else sel.size
        idx = np.where(sel)[0] if sel.dtype == bool else sel
        out["x"].append(px[idx]); out["z"].append(pz[idx]); out["y"].append(hh[idx])
        out["species_id"].append(np.full(idx.size, tid, dtype=np.int8))
        out["variant_id"].append(variant[idx] if variant is not None and variant.shape[0] == px.shape[0] else (variant if variant is not None else np.zeros(idx.size, dtype=np.int8)))
        out["tree_species_id"].append(tree_sp if tree_sp is not None else np.zeros(idx.size, dtype=np.int8))
        out["biome_id"].append(bb[idx].astype(np.int8))
        out["yaw_deg"].append(np.round(rng.random(idx.size) * 360.0, 0).astype(np.int16) if yaw is None else yaw)
        out["scale"].append(scale if scale is not None else np.ones(idx.size, dtype=np.float32))

    for tid in (1, 2, 3, 5, 6, 7, 8, 4):
        p = np.clip(dens[tid] * area * scale_all, 0.0, 1.0)
        ok = base_ok.copy()
        if tid == 6:
            ok = land & (hh > -4.5 - 0.2) & (tr < 0.35) & (pad < 0.05) & (dw > -0.5)
        if tid == 3:
            ok = base_ok & (sl < 55.0)
        else:
            ok = ok & (sl < 42.0)
        sel = ok & (rng.random(px.shape[0]) < p)
        idx = np.where(sel)[0]
        if tid == 4 and idx.size:
            order = rng.permutation(idx.size)
            keep = _spaced_pick(px[idx], pz[idx], order, 2.4, half)
            idx = idx[keep]
        n = idx.size
        if n == 0:
            continue
        u = rng.random(n)
        if tid == 1:
            var = np.where(bb[idx] == 3, 2, np.where(((bb[idx] == 2) & (hh[idx] > 60.0) & (u < 0.5)) | (bb[idx] == 6) | (u > 0.9), 1, 0)).astype(np.int8)
            sc = (0.8 + 0.7 * rng.random(n)).astype(np.float32)
            emit(tid, idx, variant=var, scale=sc)
        elif tid == 2:
            var = np.where((bb[idx] == 6) | (u > 0.85), 1, 0).astype(np.int8)
            sc = (0.7 + 0.6 * rng.random(n)).astype(np.float32)
            emit(tid, idx, variant=var, scale=sc)
        elif tid == 3:
            var = np.where(bb[idx] == 6, 2, np.where((np.isin(bb[idx], (1, 3, 5)) | (dw[idx] < 12.0)) & (u < 0.45), 1, 0)).astype(np.int8)
            sc = (0.6 + 1.4 * rng.random(n) * (0.6 + 0.8 * slope_band[idx])).astype(np.float32)
            emit(tid, idx, variant=var, scale=sc)
        elif tid == 4:
            vv = rng.random(n)
            ts = pick_species(bb[idx].astype(np.int8), hh[idx], bfields["ridge_w"][iz[idx], ix[idx]], bfields["p2_w"][iz[idx], ix[idx]], u, vv)
            var = np.where(bb[idx] == 6, 2, np.where(cut[idx] > 0.3, 0, 1)).astype(np.int8)
            sp_h = np.array([0.0] + [SPECIES[i]["height_m"] for i in range(1, 9)])[ts]
            sc = np.clip(0.55 + 0.04 * sp_h * (0.85 + 0.4 * rng.random(n)), 0.7, 1.9).astype(np.float32)
            emit(tid, idx, variant=var, scale=sc, tree_sp=ts.astype(np.int8))
        elif tid == 5:
            var = np.where(bb[idx] == 6, 2, np.where(np.isin(bb[idx], (3, 5)), 1, 0)).astype(np.int8)
            sc = (0.8 + 0.6 * rng.random(n)).astype(np.float32)
            emit(tid, idx, variant=var, scale=sc)
        elif tid == 6:
            var = (u > 0.7).astype(np.int8)
            sc = (0.8 + 0.5 * rng.random(n)).astype(np.float32)
            emit(tid, idx, variant=var, scale=sc)
        elif tid == 7:
            var = np.where(bb[idx] == 3, np.where(u < 0.5, 2, 0), np.where(u < 0.55, 0, 1)).astype(np.int8)
            sc = (0.7 + 0.7 * rng.random(n)).astype(np.float32)
            emit(tid, idx, variant=var, scale=sc)
        elif tid == 8:
            var = np.where(bb[idx] == 6, 1, np.where(bb[idx] == 3, 2, 0)).astype(np.int8)
            sc = (0.8 + 0.8 * rng.random(n)).astype(np.float32)
            emit(tid, idx, variant=var, scale=sc)

    items = {k: np.concatenate(v) for k, v in out.items()}
    return items


def cell_index(items, half):
    cells = int(round(2.0 * half / GRID_CELL_M))
    cx = np.clip(((items["x"] + half) / GRID_CELL_M).astype(int), 0, cells - 1)
    cz = np.clip(((items["z"] + half) / GRID_CELL_M).astype(int), 0, cells - 1)
    return cz * cells + cx, cells


def export_understory_json(path, items, feats, biome, step, half, tree_count):
    cid, cells = cell_index(items, half)
    order = np.argsort(cid, kind="stable")
    for k in items:
        items[k] = items[k][order]
    cid = cid[order]
    cell_start = np.searchsorted(cid, np.arange(cells * cells + 1)).tolist()

    ids = sorted(UNDERSTORY)
    tally = np.zeros((cells, cells, 9), dtype=np.int32)
    np.add.at(tally, (cid // cells, cid % cells, items["species_id"].astype(int)), 1)
    total_rows = [[int(v) for v in row] for row in tally.sum(axis=2)]
    dom_rows = ["".join(str(int(np.argmax(tally[r, c, 1:]) + 1)) if tally[r, c, 1:].sum() else "0" for c in range(cells)) for r in range(cells)]

    n = int(items["x"].shape[0])
    nb = biome.shape[0]
    bix = np.clip(np.round((items["x"] + half) / step).astype(int), 0, nb - 1)
    biz = np.clip(np.round((items["z"] + half) / step).astype(int), 0, nb - 1)
    counts_by_biome = {}
    for b in range(1, 8):
        sel = items["biome_id"] == b
        counts_by_biome[str(b)] = {UNDERSTORY[i]["key"]: int(np.count_nonzero(sel & (items["species_id"] == i))) for i in ids if np.count_nonzero(sel & (items["species_id"] == i))}
    counts_total = {UNDERSTORY[i]["key"]: int(np.count_nonzero(items["species_id"] == i)) for i in ids}

    cell_open = np.zeros((cells, cells), dtype=np.int8)
    fac = int(round(GRID_CELL_M / step))
    gl, cu = feats["glade_w"], feats["cut_w"]
    tw = feats["trail_w"]
    tcell = tw.shape[0] // cells
    for r in range(cells):
        for c in range(cells):
            r0, c0 = int(r * GRID_CELL_M / step), int(c * GRID_CELL_M / step)
            if cu[r0:r0 + fac + 1, c0:c0 + fac + 1].mean() > 0.25:
                cell_open[r, c] = 2
            elif gl[r0:r0 + fac + 1, c0:c0 + fac + 1].mean() > 0.25:
                cell_open[r, c] = 1
            elif (tw[r * tcell:(r + 1) * tcell, c * tcell:(c + 1) * tcell] > 128).mean() > 0.02:
                cell_open[r, c] = 3
    open_rows = ["".join(str(int(v)) for v in row) for row in cell_open]

    cuts = []
    for c in feats["cuts"]:
        d = np.hypot(items["x"] - c["x"], items["z"] - c["z"])
        k = int(np.count_nonzero((items["species_id"] == 4) & (d < c["radius_m"] * 2.4) & (items["variant_id"] == 0)))
        cuts.append(dict(c, stump_count=k))

    def col(a, nd=None):
        if nd is None:
            return [int(v) for v in a]
        return [round(float(v), nd) for v in a]

    data = {
        "version": 1,
        "coordinate_system": "Same as world_forest_species.json: x = east, z = north in metres, origin = map centre (-3072..+3072), "
                             "y = ground height in metres (0 m = start clearing).",
        "source_docs": ["world-map-design.md sections 4.2 / 5 (resource nodes and Tripo props)", "tree-wood-economy-design.md (stumps, deadwood)"],
        "ordering": "items are sorted by 64 m cell (cell index = cell_row * 96 + cell_col, row 0 = z -3072); cell_start has 96*96+1 offsets into the arrays "
                    "so Unity can stream a cell with one slice",
        "species": [dict(id=i, key=UNDERSTORY[i]["key"], name_de=UNDERSTORY[i]["name_de"], unity_prop=UNDERSTORY[i]["unity_prop"],
                         model_hint=UNDERSTORY[i]["model_hint"], variants=UNDERSTORY[i]["variants"], harvest=UNDERSTORY[i]["harvest"]) for i in ids],
        "columns": "x,z,y metres; species_id = understory species id of the table above; variant_id index into that species' variants; "
                   "tree_species_id = tree species (world_forest_species.json ids) a stump belongs to (0 for other items); biome_id 1..7; "
                   "yaw_deg Unity convention (clockwise from above, 0 = +z); scale = uniform multiplier of the prop's authored size",
        "density_rules": DENSITY_RULES,
        "counts_total": counts_total,
        "counts_by_biome": counts_by_biome,
        "deadwood": dict(fallen_logs=counts_total["fallen_log"], debris_piles=counts_total["debris_pile"],
                         burnt_stumps=int(np.count_nonzero((items["species_id"] == 4) & (items["variant_id"] == 2))),
                         standing_dead_snags="the CharredDead trees (species_id 1, biome 6) of world_forest_species.json"),
        "openings": {
            "note": "Trees were suppressed (density x (1 - treeClear)) in glades, clear-cuts and along trails; the 100,000 tree total is kept by re-solving the density scale.",
            "glades": feats["glades"],
            "clear_cuts": cuts,
            "trails": [dict(id=t["id"], to=t["to"], kind=t["kind"], width_m=t["width_m"],
                            polyline=[round(float(v), 1) for p in t["pts"][::7] + [t["pts"][-1]] for v in p]) for t in feats["trails"]],
            "polyline_format": "flat [x0, z0, x1, z1, ...] in metres",
        },
        "tree_count": int(tree_count),
        "item_count": n,
        "cell_grid": {
            "cell_m": GRID_CELL_M, "cells": cells,
            "layout": "row 0 = z -3072 (south), col 0 = x -3072 (west)",
            "item_count_rows": total_rows,
            "dominant_species_id_rows": dom_rows,
            "opening_rows": open_rows,
            "opening_legend": "0 none, 1 glade, 2 clear-cut, 3 trail",
            "max_items_per_cell": int(np.max(tally.sum(axis=2))),
        },
        "cell_start": cell_start,
        "items": {
            "x": col(items["x"], 1), "z": col(items["z"], 1), "y": col(items["y"], 1),
            "species_id": col(items["species_id"]), "variant_id": col(items["variant_id"]),
            "tree_species_id": col(items["tree_species_id"]), "biome_id": col(items["biome_id"]),
            "yaw_deg": col(items["yaw_deg"]), "scale": col(items["scale"], 2),
        },
    }
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as f:
        json.dump(data, f, separators=(",", ":"))
    return data["counts_total"], counts_by_biome, data["cell_grid"]["max_items_per_cell"], cuts


# ---------------------------------------------------------------------------
# Blender stand-in meshes (flat shaded, per-vertex colours, one object per call)
# ---------------------------------------------------------------------------
def _ico():
    t = (1.0 + 5 ** 0.5) / 2.0
    v = np.array([[-1, t, 0], [1, t, 0], [-1, -t, 0], [1, -t, 0], [0, -1, t], [0, 1, t], [0, -1, -t], [0, 1, -t],
                  [t, 0, -1], [t, 0, 1], [-t, 0, -1], [-t, 0, 1]], dtype=np.float64)
    v /= np.linalg.norm(v, axis=1)[:, None]
    f = np.array([[0, 11, 5], [0, 5, 1], [0, 1, 7], [0, 7, 10], [0, 10, 11], [1, 5, 9], [5, 11, 4], [11, 10, 2], [10, 7, 6], [7, 1, 8],
                  [3, 9, 4], [3, 4, 2], [3, 2, 6], [3, 6, 8], [3, 8, 9], [4, 9, 5], [2, 4, 11], [6, 2, 10], [8, 6, 7], [9, 8, 1]])
    return v, f


def _prism(sides, r, z0, z1, side_col, cap_col):
    ang = np.arange(sides) * (2 * math.pi / sides)
    ring = np.stack([np.cos(ang) * r, np.sin(ang) * r], axis=1)
    verts, faces, cols = [], [], []
    b = np.column_stack([ring, np.full(sides, z0)])
    t = np.column_stack([ring, np.full(sides, z1)])
    verts += list(b) + list(t)
    cols += [side_col * 0.8] * sides + [side_col] * sides
    for i in range(sides):
        j = (i + 1) % sides
        faces += [[i, j, sides + j], [i, sides + j, sides + i]]
    o = len(verts)
    verts += list(t) + [np.array([0.0, 0.0, z1])]
    cols += [cap_col] * (sides + 1)
    for i in range(sides):
        faces.append([o + i, o + (i + 1) % sides, o + sides])
    o2 = len(verts)
    verts += list(b) + [np.array([0.0, 0.0, z0])]
    cols += [cap_col * 0.8] * (sides + 1)
    for i in range(sides):
        faces.append([o2 + (i + 1) % sides, o2 + i, o2 + sides])
    return np.array(verts), np.array(faces), np.array(cols)


def _cone(sides, r, z0, z1, col, col_top=None):
    ang = np.arange(sides) * (2 * math.pi / sides)
    v = np.column_stack([np.cos(ang) * r, np.sin(ang) * r, np.full(sides, z0)])
    v = np.vstack([v, [0.0, 0.0, z1]])
    f = np.array([[i, (i + 1) % sides, sides] for i in range(sides)])
    c = np.vstack([np.tile(col * 0.8, (sides, 1)), (col_top if col_top is not None else col)[None, :]])
    return v, f, c


def _merge(parts):
    verts, faces, cols, off = [], [], [], 0
    for v, f, c in parts:
        verts.append(v)
        faces.append(f + off)
        cols.append(c)
        off += v.shape[0]
    return np.vstack(verts), np.vstack(faces), np.vstack(cols)


C = np.array

TEMPLATES = {}


def _templates():
    if TEMPLATES:
        return TEMPLATES
    rng = np.random.default_rng(3)
    # one template per (species, variant); colours baked in per vertex
    bush_cols = [C([0.14, 0.38, 0.10]), C([0.48, 0.32, 0.08]), C([0.09, 0.22, 0.11])]
    for vi, col in enumerate(bush_cols):
        v, f = _ico()
        v = v * [0.95, 0.95, 0.72] + [0, 0, 0.5]
        v[:, 2] = np.maximum(v[:, 2], 0.0)
        cols = np.where((v[:, 2] < 0.45)[:, None], col * 0.7, col)
        TEMPLATES[(1, vi)] = (v, f, cols)
    for vi, col in enumerate([C([0.24, 0.55, 0.14]), C([0.48, 0.38, 0.12])]):
        parts = []
        for k in range(7):
            a = k * 2 * math.pi / 7 + 0.2
            d = np.array([math.cos(a), math.sin(a)])
            p = np.array([-d[1], d[0]]) * 0.09
            base_l = np.array([p[0] * 0.5, p[1] * 0.5, 0.05])
            base_r = np.array([-p[0] * 0.5, -p[1] * 0.5, 0.05])
            mid = np.array([d[0] * 0.55 + p[0] * 2.4, d[1] * 0.55 + p[1] * 2.4, 0.48])
            tip = np.array([d[0] * 1.05, d[1] * 1.05, 0.32])
            midr = np.array([d[0] * 0.55 - p[0] * 2.4, d[1] * 0.55 - p[1] * 2.4, 0.48])
            verts = np.array([base_l, base_r, mid, midr, tip])
            faces = np.array([[0, 2, 1], [1, 2, 3], [2, 4, 3]])
            cc = np.array([col * 0.7, col * 0.7, col, col, col * 1.1])
            parts.append((verts, faces, cc))
        TEMPLATES[(2, vi)] = _merge(parts)
    for vi, col in enumerate([C([0.32, 0.32, 0.35]), C([0.22, 0.34, 0.20]), C([0.11, 0.10, 0.11])]):
        v, f = _ico()
        v = v * (1.0 + 0.16 * rng.standard_normal(v.shape)) * [1.0, 0.85, 0.68]
        v[:, 2] += 0.42
        v[:, 2] = np.maximum(v[:, 2], 0.0)
        cols = np.tile(col, (v.shape[0], 1)) * (0.85 + 0.3 * (v[:, 2:3] > 0.5))
        TEMPLATES[(3, vi)] = (v, f, cols)
    stump_cols = [(C([0.32, 0.21, 0.11]), C([0.64, 0.47, 0.26])), (C([0.30, 0.26, 0.21]), C([0.46, 0.39, 0.29])), (C([0.08, 0.07, 0.07]), C([0.14, 0.11, 0.09]))]
    for vi, (s, c) in enumerate(stump_cols):
        TEMPLATES[(4, vi)] = _prism(6, 0.46, 0.0, 0.55, s, c)
    log_cols = [(C([0.32, 0.23, 0.14]), C([0.60, 0.44, 0.26])), (C([0.20, 0.30, 0.15]), C([0.42, 0.38, 0.22])), (C([0.08, 0.07, 0.07]), C([0.15, 0.12, 0.10]))]
    for vi, (s, c) in enumerate(log_cols):
        v, f, cl = _prism(6, 0.36, -2.1, 2.1, s, c)
        v = np.stack([v[:, 0], v[:, 2], v[:, 1] + 0.36], axis=1)
        TEMPLATES[(5, vi)] = (v, f, cl)
    for vi, col in enumerate([C([0.30, 0.44, 0.14]), C([0.58, 0.46, 0.18])]):
        parts = []
        for (ox, oy, hgt) in ((0.0, 0.0, 1.5), (0.35, 0.2, 1.1), (-0.3, 0.3, 1.3), (0.1, -0.35, 0.9), (-0.25, -0.25, 1.2)):
            v, f, c = _cone(3, 0.07, 0.0, hgt, col)
            parts.append((v + [ox, oy, 0.0], f, c))
        TEMPLATES[(6, vi)] = _merge(parts)
    for vi, cap in enumerate([C([0.78, 0.12, 0.08]), C([0.82, 0.52, 0.10]), C([0.36, 0.82, 0.58])]):
        parts = []
        for (ox, oy, s) in ((0.0, 0.0, 1.0), (0.32, 0.12, 0.7), (-0.2, 0.3, 0.8)):
            sv, sf, sc = _cone(5, 0.06 * s, 0.0, 0.3 * s, C([0.86, 0.82, 0.70]))
            cv, cf, cc = _cone(6, 0.3 * s, 0.27 * s, 0.5 * s, cap)
            parts.append((sv + [ox, oy, 0.0], sf, sc))
            parts.append((cv + [ox, oy, 0.0], cf, cc))
        v, f, c = _merge(parts)
        TEMPLATES[(7, vi)] = (v, f, c)
    deb = [C([0.58, 0.42, 0.24]), C([0.16, 0.15, 0.15]), C([0.22, 0.15, 0.10])]
    for vi, col in enumerate(deb):
        v1, f1, c1 = _cone(7, 0.95, 0.0, 0.34, col)
        TEMPLATES[(8, vi)] = (v1, f1, c1)
    return TEMPLATES


def add_understory_to_scene(scene, items, zs, mat, color_name="UnderCol"):
    """One mesh object from instanced templates. zs = ground z (Blender surface) per item."""
    tpl = _templates()
    n = items["x"].shape[0]
    verts_all, faces_all, cols_all = [], [], []
    off = 0
    rng = np.random.default_rng(11)
    for (sid, vid), (v, f, c) in tpl.items():
        sel = np.where((items["species_id"] == sid) & (items["variant_id"] == vid))[0]
        if sel.size == 0:
            continue
        m = sel.size
        th = -np.radians(items["yaw_deg"][sel].astype(np.float64))
        sc = items["scale"][sel].astype(np.float64)[:, None, None]
        vv = v[None, :, :] * sc
        if sid == 3:
            vv = vv * (0.8 + 0.4 * rng.random((m, 1, 3)))
        ca, sa = np.cos(th)[:, None], np.sin(th)[:, None]
        xr = vv[:, :, 0] * ca - vv[:, :, 1] * sa
        yr = vv[:, :, 0] * sa + vv[:, :, 1] * ca
        zr = vv[:, :, 2]
        wv = np.stack([xr + items["x"][sel][:, None], yr + items["z"][sel][:, None], zr + zs[sel][:, None] - 0.06], axis=2)
        verts_all.append(wv.reshape(-1, 3).astype(np.float32))
        fo = (np.arange(m) * v.shape[0] + off)[:, None, None]
        faces_all.append((fo + f[None, :, :]).reshape(-1, 3))
        jit = (0.88 + 0.24 * rng.random((m, 1, 1)))
        cols_all.append(np.clip(c[None, :, :] * jit * 0.8, 0, 1).reshape(-1, 3))
        off += m * v.shape[0]
    verts = np.vstack(verts_all)
    faces = np.vstack(faces_all)
    cols = np.vstack(cols_all)
    mesh = bpy.data.meshes.new("ForestUnderstoryMesh")
    mesh.from_pydata(verts.tolist(), [], faces.tolist())
    mesh.polygons.foreach_set("use_smooth", [False] * len(mesh.polygons))
    attr = mesh.color_attributes.new(name=color_name, type="FLOAT_COLOR", domain="POINT")
    attr.data.foreach_set("color", np.concatenate([cols, np.ones((cols.shape[0], 1))], axis=1).astype(np.float32).ravel())
    mesh.materials.append(mat)
    o = bpy.data.objects.new("ForestUnderstory", mesh)
    scene.collection.objects.link(o)
    return o
