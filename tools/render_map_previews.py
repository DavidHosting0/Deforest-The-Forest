#!/usr/bin/env python3
"""
Render real 3D flat-shaded relief previews & GarageUiKit UI mockups using headless Chrome WebGL2
with PCF soft shadow mapping, reading the exact runtime assets:
  - Assets/_Project/Resources/Map/world_relief_257.bytes
  - Assets/_Project/Resources/Map/world_tree_clusters.bytes
  - Assets/_Project/Resources/Map/world_map_config.json
  - Assets/_Project/Art/UI/Map/WorldMap_Minimap_512.png

Produces in media/map-ui/:
  - map-3d-tilted.png       (1600x1000, ~54 deg tilted 3D diorama relief)
  - map-3d-topdown.png      (1200x1200, top-down 3D relief render)
  - map-ui-screen-mockup.png (1920x1080, full GarageUiKit UI with crisp text & live 3D WebGL viewport)
  - map-ui-minimap-mockup.png (1920x1080, HUD with updated minimap-relief & crisp text)
"""

import base64
import json
import os
import subprocess
import tempfile

CHROME_BIN = "/usr/bin/google-chrome-stable"
DEFAULT_MEDIA_DIR = "/cursor/stores/bc-ac40aeae-6584-4e92-9ac3-8548fcc5d254/media/map-ui"


def load_assets_b64(repo_root: str) -> dict:
    res_dir = os.path.join(repo_root, "Assets/_Project/Resources/Map")
    with open(os.path.join(res_dir, "world_relief_257.bytes"), "rb") as f:
        relief_b64 = base64.b64encode(f.read()).decode("ascii")
    with open(os.path.join(res_dir, "world_tree_clusters.bytes"), "rb") as f:
        trees_b64 = base64.b64encode(f.read()).decode("ascii")
    with open(os.path.join(res_dir, "world_map_config.json"), "r", encoding="utf-8") as f:
        cfg_json = f.read()
    with open(os.path.join(repo_root, "Assets/_Project/Art/UI/Map/WorldMap_Minimap_512.png"), "rb") as f:
        minimap_b64 = base64.b64encode(f.read()).decode("ascii")

    # Also load biome_id_rows if available from origin/cursor/world-terrain-heightmap
    biome_rows = None
    try:
        sp_raw = subprocess.check_output(
            ["git", "show", "origin/cursor/world-terrain-heightmap:Art/Blender/Export/world_forest_species.json"],
            cwd=repo_root,
            stderr=subprocess.PIPE,
        )
        sp_data = json.loads(sp_raw)
        biome_rows = sp_data["cell_grid"]["biome_id_rows"]
    except Exception:
        biome_rows = None

    return {
        "relief_b64": relief_b64,
        "trees_b64": trees_b64,
        "cfg_json": cfg_json,
        "minimap_b64": minimap_b64,
        "biome_rows": biome_rows,
    }


WEBGL_ENGINE_JS = r"""
// Minimal WebGL2 3D Diorama Relief Engine with 2048x2048 PCF Soft Directional Shadows
function b64ToUint8(b64) {
  const bin = atob(b64);
  const out = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) out[i] = bin.charCodeAt(i);
  return out;
}

const Mat4 = {
  ident() {
    return new Float32Array([1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1]);
  },
  mul(a, b) {
    const out = new Float32Array(16);
    for (let c = 0; c < 4; c++) {
      for (let r = 0; r < 4; r++) {
        out[c*4+r] = a[0*4+r]*b[c*4+0] + a[1*4+r]*b[c*4+1] + a[2*4+r]*b[c*4+2] + a[3*4+r]*b[c*4+3];
      }
    }
    return out;
  },
  perspective(fovyRad, aspect, near, far) {
    const f = 1.0 / Math.tan(fovyRad * 0.5);
    const nf = 1.0 / (near - far);
    return new Float32Array([
      f / aspect, 0, 0, 0,
      0, f, 0, 0,
      0, 0, (far + near) * nf, -1,
      0, 0, (2 * far * near) * nf, 0
    ]);
  },
  ortho(l, r, b, t, n, f) {
    return new Float32Array([
      2/(r-l), 0, 0, 0,
      0, 2/(t-b), 0, 0,
      0, 0, -2/(f-n), 0,
      -(r+l)/(r-l), -(t+b)/(t-b), -(f+n)/(f-n), 1
    ]);
  },
  lookAt(eye, target, up) {
    let zx = eye[0]-target[0], zy = eye[1]-target[1], zz = eye[2]-target[2];
    let zl = Math.hypot(zx, zy, zz) || 1;
    zx /= zl; zy /= zl; zz /= zl;
    let xx = up[1]*zz - up[2]*zy, xy = up[2]*zx - up[0]*zz, xz = up[0]*zy - up[1]*zx;
    let xl = Math.hypot(xx, xy, xz);
    if (xl < 1e-6) { xx = 1; xy = 0; xz = 0; xl = 1; }
    xx /= xl; xy /= xl; xz /= xl;
    const yx = zy*xz - zz*xy, yy = zz*xx - zx*xz, yz = zx*xy - zy*xx;
    return new Float32Array([
      xx, yx, zx, 0,
      xy, yy, zy, 0,
      xz, yz, zz, 0,
      -(xx*eye[0]+xy*eye[1]+xz*eye[2]),
      -(yx*eye[0]+yy*eye[1]+yz*eye[2]),
      -(zx*eye[0]+zy*eye[1]+zz*eye[2]),
      1
    ]);
  }
};

function distSegSq(px, pz, ax, az, bx, bz) {
  const vx = bx - ax, vz = bz - az;
  const len2 = vx*vx + vz*vz;
  if (len2 < 1e-6) return (px-ax)*(px-ax) + (pz-az)*(pz-az);
  let t = ((px-ax)*vx + (pz-az)*vz) / len2;
  if (t < 0) t = 0; else if (t > 1) t = 1;
  const dx = px - (ax + t*vx), dz = pz - (az + t*vz);
  return dx*dx + dz*dz;
}

function buildDioramaScene(canvas, assets, opts) {
  const gl = canvas.getContext("webgl2", { antialias: true, preserveDrawingBuffer: true, alpha: false });
  if (!gl) throw new Error("WebGL2 unavailable");

  const cfg = assets.cfg.bakedMap6144;
  const worldSize = cfg.worldSize || 6144;
  const half = worldSize * 0.5;
  const waterY = cfg.waterY !== undefined ? cfg.waterY : -4.5;
  const heightRange = 320.0;
  const baseOffset = 40.0;
  const vertExag = opts.vertExag || 3.2;
  // Normalize world XY to [-50..+50] diorama units so shadows & camera math are crisp
  const scaleXZ = 100.0 / worldSize;
  const scaleY = scaleXZ * vertExag;

  // Decode 257x257 heightmap (row 0 = south -3072, col 0 = west -3072)
  // Optional stride (e.g. step=2 -> 129x129 chunky low-poly facets like stylized diorama reference)
  const rawBytes = b64ToUint8(assets.reliefBytesB64);
  const u16 = new Uint16Array(rawBytes.buffer, rawBytes.byteOffset, rawBytes.byteLength / 2);
  const srcRes = 257;
  const gridStep = opts.gridStep || 2; // 129x129 chunky facets by default (or 1 for 257x257)
  const res = Math.floor((srcRes - 1) / gridStep) + 1;
  const heights = new Float32Array(res * res);
  for (let r = 0; r < res; r++) {
    for (let c = 0; c < res; c++) {
      const sr = r * gridStep, sc = c * gridStep;
      heights[r * res + c] = (u16[sr * srcRes + sc] / 65535.0) * heightRange - baseOffset;
    }
  }

  function sampleH(r, c) {
    r = Math.max(0, Math.min(res - 1, r));
    c = Math.max(0, Math.min(res - 1, c));
    return heights[r * res + c];
  }

  // Distance helpers for road, rivers, lakes
  const roadPts = cfg.forestRoadXZ || [];
  const rivers = cfg.rivers || [];
  const lakes = cfg.lakes || [];
  const biomeRows = assets.biomeRows;

  function sampleBiome(wx, wz) {
    if (!biomeRows) return 1;
    const gx = Math.max(0, Math.min(95, Math.floor((wx + half) / worldSize * 95.999)));
    const gz = Math.max(0, Math.min(95, Math.floor((wz + half) / worldSize * 95.999)));
    return parseInt(biomeRows[gz][gx], 10) || 1;
  }

  function distToRiver(wx, wz) {
    let best = 1e9;
    let isUpper = false;
    for (let ri = 0; ri < rivers.length; ri++) {
      const rv = rivers[ri];
      const pts = rv.ptsXZ;
      const n = pts.length / 2;
      for (let i = 0; i < n - 1; i++) {
        const t = i / Math.max(1, n - 2);
        const w = (rv.w0 + (rv.w1 - rv.w0) * t) * 1.15;
        const d = Math.sqrt(distSegSq(wx, wz, pts[i*2], pts[i*2+1], pts[(i+1)*2], pts[(i+1)*2+1])) - w * 0.5;
        if (d < best) { best = d; isUpper = rv.kind === "upper"; }
      }
    }
    for (let li = 0; li < lakes.length; li++) {
      const lk = lakes[li];
      const dx = wx - lk.cx, dz = wz - lk.cz;
      const a = lk.angleDeg * Math.PI / 180.0;
      const ca = Math.cos(a), sa = Math.sin(a);
      const lx = dx * ca - dz * sa;
      const lz = dx * sa + dz * ca;
      const rn = Math.hypot(lx / Math.max(1, lk.rx), lz / Math.max(1, lk.rz));
      const d = (rn - 1.0) * Math.sqrt(lk.rx * lk.rz);
      if (d < best) { best = d; }
    }
    return [best, isUpper];
  }

  function distToRoad(wx, wz) {
    let best = 1e9;
    const n = roadPts.length / 2;
    for (let i = 0; i < n - 1; i++) {
      const d = distSegSq(wx, wz, roadPts[i*2], roadPts[i*2+1], roadPts[(i+1)*2], roadPts[(i+1)*2+1]);
      if (d < best) best = d;
    }
    return Math.sqrt(best);
  }

  // Compute terrain mesh vertices + diorama skirt + water plane
  const vertStride = 6; // x, y, z, r, g, b
  const terrainVerts = new Float32Array(res * res * vertStride);
  const stepM = worldSize / (res - 1);

  for (let r = 0; r < res; r++) {
    const wz = -half + (r / (res - 1)) * worldSize;
    for (let c = 0; c < res; c++) {
      const wx = -half + (c / (res - 1)) * worldSize;
      const h = sampleH(r, c);
      const hx0 = sampleH(r, c - 1), hx1 = sampleH(r, c + 1);
      const hz0 = sampleH(r - 1, c), hz1 = sampleH(r + 1, c);
      const dx = (hx1 - hx0) / (2 * stepM);
      const dz = (hz1 - hz0) / (2 * stepM);
      const slopeDeg = Math.atan(Math.hypot(dx, dz)) * 180.0 / Math.PI;

      // Ground palette matching reference diorama (bright lime-olive grass, cool blue-grey rock, white snow)
      let cr, cg, cb;
      if (h <= waterY + 0.4) {
        // Seafloor under water plane
        cr = 0.18; cg = 0.44; cb = 0.56;
      } else {
        const biome = sampleBiome(wx, wz);
        // Bright sunlit warm lime-olive grass
        if (h < 28) {
          const t = Math.max(0, Math.min(1, (h - waterY) / 32.0));
          cr = 0.56*(1-t) + 0.48*t;
          cg = 0.66*(1-t) + 0.70*t;
          cb = 0.34*(1-t) + 0.27*t;
        } else if (h < 94) {
          const t = (h - 28) / 66.0;
          cr = 0.48*(1-t) + 0.44*t;
          cg = 0.70*(1-t) + 0.62*t;
          cb = 0.27*(1-t) + 0.30*t;
        } else {
          const t = Math.min(1, (h - 94) / 34.0);
          cr = 0.44*(1-t) + 0.40*t;
          cg = 0.62*(1-t) + 0.50*t;
          cb = 0.30*(1-t) + 0.57*t;
        }

        if (biome === 3) { // Swamp/moor sage
          cr = cr*0.64 + 0.32*0.36; cg = cg*0.64 + 0.52*0.36; cb = cb*0.64 + 0.31*0.36;
        } else if (biome === 5) { // Old growth moss
          cr = cr*0.65 + 0.28*0.35; cg = cg*0.65 + 0.52*0.35; cb = cb*0.65 + 0.28*0.35;
        } else if (biome === 6) { // Burnt ridge muted olive-slate
          cr = cr*0.42 + 0.28*0.58; cg = cg*0.42 + 0.32*0.58; cb = cb*0.42 + 0.28*0.58;
        }

        // Clearing warm sandy meadow
        const cd = Math.hypot(wx - cfg.clearingCenterX, wz - cfg.clearingCenterZ);
        if (cd < 75) {
          const cw = Math.max(0, Math.min(1, 1.0 - (cd - 32) / 43));
          cr = cr*(1-cw*0.58) + 0.78*(cw*0.58);
          cg = cg*(1-cw*0.58) + 0.68*(cw*0.58);
          cb = cb*(1-cw*0.58) + 0.44*(cw*0.58);
        }

        // Road ribbon
        const rd = distToRoad(wx, wz);
        if (rd < 16) {
          const rw = Math.max(0, Math.min(1, 1.0 - rd / 16));
          cr = cr*(1-rw*0.68) + 0.79*(rw*0.68);
          cg = cg*(1-rw*0.68) + 0.68*(rw*0.68);
          cb = cb*(1-rw*0.68) + 0.46*(rw*0.68);
        }

        // Cool blue-grey slate rock on steep slopes & mountain flanks
        const rock = Math.max(
          Math.max(0, Math.min(1, (slopeDeg - 16.0) / 11.0)),
          Math.max(0, Math.min(1, (h - 98.0) / 22.0)) * 0.92
        );
        const rockAlt = Math.max(0, Math.min(1, (h - 98.0) / 115.0));
        const rCol = [0.44 + rockAlt*0.14, 0.54 + rockAlt*0.13, 0.63 + rockAlt*0.12];
        cr = cr*(1-rock) + rCol[0]*rock;
        cg = cg*(1-rock) + rCol[1]*rock;
        cb = cb*(1-rock) + rCol[2]*rock;

        // Crisp white-ice snow caps on peaks and high ridges
        const snow = Math.max(0, Math.min(1, (h - 130.0) / 18.0)) *
                     (1.0 - Math.max(0, Math.min(1, (slopeDeg - 46.0) / 12.0)));
        cr = cr*(1-snow) + 0.95*snow;
        cg = cg*(1-snow) + 0.97*snow;
        cb = cb*(1-snow) + 1.00*snow;

        // Inland rivers & lakes embedded on mesh
        const [rvd, isUpper] = distToRiver(wx, wz);
        if (rvd < 10.0) {
          const wAlpha = Math.max(0, Math.min(1, 1.0 - rvd / 10.0));
          const wr = isUpper ? 0.34 : 0.20;
          const wg = isUpper ? 0.78 : 0.56;
          const wb = isUpper ? 0.88 : 0.74;
          cr = cr*(1-wAlpha*0.92) + wr*(wAlpha*0.92);
          cg = cg*(1-wAlpha*0.92) + wg*(wAlpha*0.92);
          cb = cb*(1-wAlpha*0.92) + wb*(wAlpha*0.92);
        }
      }

      const idx = (r * res + c) * vertStride;
      terrainVerts[idx+0] = wx * scaleXZ;
      terrainVerts[idx+1] = h * scaleY;
      // Note: WebGL uses +Y up, -Z forward. Map world +Z (North) to -Z in 3D view so North is up/away!
      terrainVerts[idx+2] = -wz * scaleXZ;
      terrainVerts[idx+3] = cr;
      terrainVerts[idx+4] = cg;
      terrainVerts[idx+5] = cb;
    }
  }

  // Terrain indices (alternating diagonal per cell gives crisp organic low-poly facets!)
  const terrainIndices = new Uint32Array((res - 1) * (res - 1) * 6);
  let ip = 0;
  for (let r = 0; r < res - 1; r++) {
    for (let c = 0; c < res - 1; c++) {
      const i00 = r * res + c;
      const i10 = i00 + 1;
      const i01 = (r + 1) * res + c;
      const i11 = i01 + 1;
      if (((r + c) & 1) === 0) {
        terrainIndices[ip++] = i00; terrainIndices[ip++] = i10; terrainIndices[ip++] = i11;
        terrainIndices[ip++] = i00; terrainIndices[ip++] = i11; terrainIndices[ip++] = i01;
      } else {
        terrainIndices[ip++] = i00; terrainIndices[ip++] = i10; terrainIndices[ip++] = i01;
        terrainIndices[ip++] = i10; terrainIndices[ip++] = i11; terrainIndices[ip++] = i01;
      }
    }
  }

  // Diorama Slab Skirt around all 4 edges (from edge terrain height down to baseY)
  const baseY = -125.0 * scaleY;
  const skirtVerts = [];
  function pushSkirtQuad(x0, y0, z0, x1, y1, z1) {
    const topR = 0.22, topG = 0.29, topB = 0.36;
    const botR = 0.08, botG = 0.11, botB = 0.16;
    const y0s = Math.max(y0, waterY * scaleY);
    const y1s = Math.max(y1, waterY * scaleY);
    skirtVerts.push(
      x0, y0s, z0, topR, topG, topB,
      x1, y1s, z1, topR, topG, topB,
      x1, baseY, z1, botR, botG, botB,
      x0, y0s, z0, topR, topG, topB,
      x1, baseY, z1, botR, botG, botB,
      x0, baseY, z0, botR, botG, botB
    );
  }
  for (let c = 0; c < res - 1; c++) {
    const a = (0 * res + c) * vertStride, b = (0 * res + c + 1) * vertStride;
    pushSkirtQuad(terrainVerts[b], terrainVerts[b+1], terrainVerts[b+2], terrainVerts[a], terrainVerts[a+1], terrainVerts[a+2]);
    const a2 = ((res-1) * res + c) * vertStride, b2 = ((res-1) * res + c + 1) * vertStride;
    pushSkirtQuad(terrainVerts[a2], terrainVerts[a2+1], terrainVerts[a2+2], terrainVerts[b2], terrainVerts[b2+1], terrainVerts[b2+2]);
  }
  for (let r = 0; r < res - 1; r++) {
    const a = (r * res + 0) * vertStride, b = ((r+1) * res + 0) * vertStride;
    pushSkirtQuad(terrainVerts[a], terrainVerts[a+1], terrainVerts[a+2], terrainVerts[b], terrainVerts[b+1], terrainVerts[b+2]);
    const a2 = (r * res + (res-1)) * vertStride, b2 = ((r+1) * res + (res-1)) * vertStride;
    pushSkirtQuad(terrainVerts[b2], terrainVerts[b2+1], terrainVerts[b2+2], terrainVerts[a2], terrainVerts[a2+1], terrainVerts[a2+2]);
  }
  const skirtArr = new Float32Array(skirtVerts);

  // Water Grid (257x257 so every water vertex knows shallow depth -> crisp turquoise shore!)
  const waterVerts = new Float32Array(res * res * vertStride);
  const wy3d = waterY * scaleY;
  for (let i = 0; i < res * res; i++) {
    const h = heights[i];
    const depth = Math.max(0, Math.min(1, (waterY - h) / 10.0));
    const shallow = [0.36, 0.74, 0.84];
    const deep = [0.14, 0.36, 0.54];
    // Push water slightly below dry land so no z-fighting occurs
    const yOff = h > waterY + 0.15 ? wy3d - 0.18 : wy3d;
    waterVerts[i*6+0] = terrainVerts[i*6+0];
    waterVerts[i*6+1] = yOff;
    waterVerts[i*6+2] = terrainVerts[i*6+2];
    waterVerts[i*6+3] = shallow[0]*(1-depth) + deep[0]*depth;
    waterVerts[i*6+4] = shallow[1]*(1-depth) + deep[1]*depth;
    waterVerts[i*6+5] = shallow[2]*(1-depth) + deep[2]*depth;
  }

  // Build plump low-poly tree dome/cone geometry so trees read as crisp dark-green dot clusters on lit grass
  const coneVerts = [];
  function addCone(yBot, yTop, rad, sides, shadeMul) {
    for (let s = 0; s < sides; s++) {
      const a0 = (s / sides) * Math.PI * 2;
      const a1 = ((s + 1) / sides) * Math.PI * 2;
      const x0 = Math.cos(a0)*rad, z0 = Math.sin(a0)*rad;
      const x1 = Math.cos(a1)*rad, z1 = Math.sin(a1)*rad;
      coneVerts.push(
        0, yTop, 0, shadeMul * 1.08,
        x0, yBot, z0, shadeMul * 0.88,
        x1, yBot, z1, shadeMul * 0.88
      );
    }
  }
  addCone(0.0, 0.72, 1.02, 7, 0.86);
  addCone(0.32, 1.18, 0.76, 7, 1.05);
  const coneArr = new Float32Array(coneVerts);

  // Decode world_tree_clusters.bytes (header: "WTCL", uint32 ver, uint32 count; 8B/item)
  const treeBytes = b64ToUint8(assets.treesBytesB64);
  const dv = new DataView(treeBytes.buffer, treeBytes.byteOffset, treeBytes.byteLength);
  const tCount = dv.getUint32(8, true);
  const speciesColors = [
    [0.09, 0.27, 0.13], // 0
    [0.14, 0.24, 0.15], // 1 burnt edge muted evergreen
    [0.08, 0.26, 0.12], // 2 softwood
    [0.11, 0.31, 0.14], // 3 resin
    [0.13, 0.33, 0.15], // 4 hardwood
    [0.10, 0.28, 0.16], // 5 cypress
    [0.17, 0.35, 0.15], // 6 warm olive-green maple
    [0.07, 0.23, 0.15], // 7 sequoia
    [0.09, 0.27, 0.17], // 8 ironwood
  ];
  const treeInst = new Float32Array(tCount * 7);
  let validTrees = 0;
  for (let i = 0; i < tCount; i++) {
    const off = 12 + i * 8;
    const tx = dv.getInt16(off, true);
    const tz = dv.getInt16(off + 2, true);
    const yu = dv.getUint16(off + 4, true);
    const rdm = dv.getUint8(off + 6);
    const sp = dv.getUint8(off + 7);
    const ty = (yu / 65535.0) * heightRange - baseOffset;
    if (ty <= waterY + 0.6 || ty >= 126.0) continue;
    const radM = (rdm / 10.0) * 1.95;
    const sc = radM * scaleXZ;
    const col = speciesColors[Math.min(8, sp)];
    // Subtle deterministic tonal jitter per cluster
    const jit = 0.90 + (((i * 73) % 19) / 19.0) * 0.22;
    const p = validTrees * 7;
    treeInst[p+0] = tx * scaleXZ;
    treeInst[p+1] = (ty - 0.5) * scaleY;
    treeInst[p+2] = -tz * scaleXZ;
    treeInst[p+3] = sc;
    treeInst[p+4] = col[0] * jit;
    treeInst[p+5] = col[1] * jit;
    treeInst[p+6] = col[2] * jit;
    validTrees++;
  }

  // Compile shaders
  function compile(type, src) {
    const s = gl.createShader(type);
    gl.shaderSource(s, src);
    gl.compileShader(s);
    if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s));
    return s;
  }
  function link(vsSrc, fsSrc) {
    const p = gl.createProgram();
    gl.attachShader(p, compile(gl.VERTEX_SHADER, vsSrc));
    gl.attachShader(p, compile(gl.FRAGMENT_SHADER, fsSrc));
    gl.linkProgram(p);
    if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(p));
    return p;
  }

  const shadowTerrainProg = link(
    `#version 300 es
    layout(location=0) in vec3 aPos;
    uniform mat4 uLightVP;
    void main() { gl_Position = uLightVP * vec4(aPos, 1.0); }`,
    `#version 300 es
    precision highp float;
    out vec4 fragColor;
    void main() { fragColor = vec4(1.0); }`
  );

  const shadowTreeProg = link(
    `#version 300 es
    layout(location=0) in vec3 aPos;
    layout(location=2) in vec4 aInstPosScale;
    uniform mat4 uLightVP;
    void main() {
      vec3 wp = aPos * vec3(aInstPosScale.w, aInstPosScale.w * 1.45, aInstPosScale.w) + aInstPosScale.xyz;
      gl_Position = uLightVP * vec4(wp, 1.0);
    }`,
    `#version 300 es
    precision highp float;
    out vec4 fragColor;
    void main() { fragColor = vec4(1.0); }`
  );

  const mainTerrainProg = link(
    `#version 300 es
    layout(location=0) in vec3 aPos;
    layout(location=1) in vec3 aCol;
    uniform mat4 uVP;
    uniform mat4 uLightVP;
    out vec3 vWorldPos;
    out vec3 vCol;
    out vec4 vShadowCoord;
    void main() {
      vWorldPos = aPos;
      vCol = aCol;
      vShadowCoord = uLightVP * vec4(aPos, 1.0);
      gl_Position = uVP * vec4(aPos, 1.0);
    }`,
    `#version 300 es
    precision highp float;
    precision highp sampler2DShadow;
    in vec3 vWorldPos;
    in vec3 vCol;
    in vec4 vShadowCoord;
    uniform sampler2DShadow uShadowMap;
    uniform vec3 uSunDir;
    uniform float uIsWater;
    out vec4 fragColor;

    float sampleShadow(vec4 sc, float bias) {
      vec3 p = sc.xyz / sc.w * 0.5 + 0.5;
      if (p.x < 0.0 || p.x > 1.0 || p.y < 0.0 || p.y > 1.0 || p.z > 1.0) return 1.0;
      float sum = 0.0;
      float texel = 1.0 / 2048.0;
      for (int y = -2; y <= 2; y++) {
        for (int x = -2; x <= 2; x++) {
          sum += texture(uShadowMap, vec3(p.xy + vec2(x, y) * texel * 1.6, p.z - bias));
        }
      }
      return sum / 25.0;
    }

    void main() {
      vec3 n = normalize(cross(dFdx(vWorldPos), dFdy(vWorldPos)));
      if (n.y < 0.0) n = -n;
      float ndotl = max(0.0, dot(n, uSunDir));
      float bias = mix(0.0068, 0.0022, ndotl);
      float vis = uIsWater > 0.5 ? (0.62 + 0.38 * sampleShadow(vShadowCoord, 0.0020)) : sampleShadow(vShadowCoord, bias);
      vec3 ambient = vec3(0.45, 0.55, 0.67);
      vec3 sunCol = vec3(1.10, 1.05, 0.93);
      vec3 lit = vCol * (ambient + sunCol * ndotl * vis);
      if (uIsWater > 0.5) {
        lit += vec3(0.06, 0.11, 0.14) * vis;
      }
      float altGlow = smoothstep(2.0, 14.0, vWorldPos.y) * 0.04;
      fragColor = vec4(pow(clamp(lit + altGlow, 0.0, 1.0), vec3(1.0 / 1.08)), 1.0);
    }`
  );

  const mainTreeProg = link(
    `#version 300 es
    layout(location=0) in vec3 aPos;
    layout(location=1) in float aShade;
    layout(location=2) in vec4 aInstPosScale;
    layout(location=3) in vec3 aInstCol;
    uniform mat4 uVP;
    uniform mat4 uLightVP;
    out vec3 vWorldPos;
    out vec3 vCol;
    out vec4 vShadowCoord;
    void main() {
      vec3 wp = aPos * vec3(aInstPosScale.w, aInstPosScale.w * 1.45, aInstPosScale.w) + aInstPosScale.xyz;
      vWorldPos = wp;
      vCol = aInstCol * aShade;
      vShadowCoord = uLightVP * vec4(wp, 1.0);
      gl_Position = uVP * vec4(wp, 1.0);
    }`,
    `#version 300 es
    precision highp float;
    precision highp sampler2DShadow;
    in vec3 vWorldPos;
    in vec3 vCol;
    in vec4 vShadowCoord;
    uniform sampler2DShadow uShadowMap;
    uniform vec3 uSunDir;
    out vec4 fragColor;
    void main() {
      vec3 n = normalize(cross(dFdx(vWorldPos), dFdy(vWorldPos)));
      float ndotl = max(0.0, dot(n, uSunDir));
      vec3 p = vShadowCoord.xyz / vShadowCoord.w * 0.5 + 0.5;
      float vis = (p.x >= 0.0 && p.x <= 1.0 && p.y >= 0.0 && p.y <= 1.0)
        ? texture(uShadowMap, vec3(p.xy, p.z - 0.0022)) : 1.0;
      vec3 ambient = vec3(0.30, 0.38, 0.46);
      vec3 sunCol = vec3(1.08, 1.02, 0.92);
      vec3 lit = vCol * (ambient + sunCol * (0.25 + 0.75 * ndotl * vis));
      fragColor = vec4(clamp(lit, 0.0, 1.0), 1.0);
    }`
  );

  // Create Buffers & VAOs
  function makeVAO(verts, indices) {
    const vao = gl.createVertexArray();
    gl.bindVertexArray(vao);
    const vbo = gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, vbo);
    gl.bufferData(gl.ARRAY_BUFFER, verts, gl.STATIC_DRAW);
    gl.enableVertexAttribArray(0);
    gl.vertexAttribPointer(0, 3, gl.FLOAT, false, 24, 0);
    gl.enableVertexAttribArray(1);
    gl.vertexAttribPointer(1, 3, gl.FLOAT, false, 24, 12);
    if (indices) {
      const ibo = gl.createBuffer();
      gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER, ibo);
      gl.bufferData(gl.ELEMENT_ARRAY_BUFFER, indices, gl.STATIC_DRAW);
    }
    gl.bindVertexArray(null);
    return vao;
  }

  const terrainVao = makeVAO(terrainVerts, terrainIndices);
  const waterVao = makeVAO(waterVerts, terrainIndices);
  const skirtVao = makeVAO(skirtArr, null);

  // Instanced Tree VAO
  const treeVao = gl.createVertexArray();
  gl.bindVertexArray(treeVao);
  const coneVbo = gl.createBuffer();
  gl.bindBuffer(gl.ARRAY_BUFFER, coneVbo);
  gl.bufferData(gl.ARRAY_BUFFER, coneArr, gl.STATIC_DRAW);
  gl.enableVertexAttribArray(0);
  gl.vertexAttribPointer(0, 3, gl.FLOAT, false, 16, 0);
  gl.enableVertexAttribArray(1);
  gl.vertexAttribPointer(1, 1, gl.FLOAT, false, 16, 12);

  const instVbo = gl.createBuffer();
  gl.bindBuffer(gl.ARRAY_BUFFER, instVbo);
  gl.bufferData(gl.ARRAY_BUFFER, treeInst.subarray(0, validTrees * 7), gl.STATIC_DRAW);
  gl.enableVertexAttribArray(2);
  gl.vertexAttribPointer(2, 4, gl.FLOAT, false, 28, 0);
  gl.vertexAttribDivisor(2, 1);
  gl.enableVertexAttribArray(3);
  gl.vertexAttribPointer(3, 3, gl.FLOAT, false, 28, 16);
  gl.vertexAttribDivisor(3, 1);
  gl.bindVertexArray(null);

  // Shadow Map FBO (2048x2048 depth texture)
  const smSize = 2048;
  const smTex = gl.createTexture();
  gl.bindTexture(gl.TEXTURE_2D, smTex);
  gl.texImage2D(gl.TEXTURE_2D, 0, gl.DEPTH_COMPONENT24, smSize, smSize, 0, gl.DEPTH_COMPONENT, gl.UNSIGNED_INT, null);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_COMPARE_MODE, gl.COMPARE_REF_TO_TEXTURE);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_COMPARE_FUNC, gl.LEQUAL);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);

  const smFbo = gl.createFramebuffer();
  gl.bindFramebuffer(gl.FRAMEBUFFER, smFbo);
  gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.DEPTH_ATTACHMENT, gl.TEXTURE_2D, smTex, 0);
  gl.bindFramebuffer(gl.FRAMEBUFFER, null);

  // NW sun direction (azimuth ~312 deg, elevation ~38 deg) -> in WebGL +X=East, -Z=North
  const sunDir = [-0.60, 0.62, -0.50];
  const sl = Math.hypot(sunDir[0], sunDir[1], sunDir[2]);
  sunDir[0] /= sl; sunDir[1] /= sl; sunDir[2] /= sl;

  const lightView = Mat4.lookAt([sunDir[0]*120, sunDir[1]*120, sunDir[2]*120], [0, 0, 0], [0, 1, 0]);
  const lightProj = Mat4.ortho(-76, 76, -76, 76, 10, 260);
  const lightVP = Mat4.mul(lightProj, lightView);

  // 1) Shadow Pass
  gl.enable(gl.DEPTH_TEST);
  gl.bindFramebuffer(gl.FRAMEBUFFER, smFbo);
  gl.viewport(0, 0, smSize, smSize);
  gl.clear(gl.DEPTH_BUFFER_BIT);
  gl.enable(gl.CULL_FACE);
  gl.cullFace(gl.BACK);

  gl.useProgram(shadowTerrainProg);
  gl.uniformMatrix4fv(gl.getUniformLocation(shadowTerrainProg, "uLightVP"), false, lightVP);
  gl.bindVertexArray(terrainVao);
  gl.drawElements(gl.TRIANGLES, terrainIndices.length, gl.UNSIGNED_INT, 0);

  gl.useProgram(shadowTreeProg);
  gl.uniformMatrix4fv(gl.getUniformLocation(shadowTreeProg, "uLightVP"), false, lightVP);
  gl.bindVertexArray(treeVao);
  gl.drawArraysInstanced(gl.TRIANGLES, 0, coneArr.length / 4, validTrees);

  // 2) Main Camera Render Pass
  const w = canvas.width, h = canvas.height;
  const tiltDeg = opts.tiltDeg !== undefined ? opts.tiltDeg : 54.0;
  const yawDeg = opts.yawDeg !== undefined ? opts.yawDeg : -14.0;
  const dist = opts.dist !== undefined ? opts.dist : 168.0;
  const fovDeg = opts.fovDeg !== undefined ? opts.fovDeg : 34.0;
  const target = opts.target || [0, 1.5, 0];

  const pitchRad = (90.0 - tiltDeg) * Math.PI / 180.0; // angle from vertical down? wait: tiltDeg=54 means 54 deg elevation above horizon!
  const elevRad = tiltDeg * Math.PI / 180.0;
  const yawRad = yawDeg * Math.PI / 180.0;
  const horiz = dist * Math.cos(elevRad);
  const eye = [
    target[0] + Math.sin(yawRad) * horiz,
    target[1] + dist * Math.sin(elevRad),
    target[2] + Math.cos(yawRad) * horiz
  ];
  const up = tiltDeg > 86.0 ? [Math.sin(yawRad), 0, -Math.cos(yawRad)] : [0, 1, 0];
  const view = Mat4.lookAt(eye, target, up);
  const proj = Mat4.perspective(fovDeg * Math.PI / 180.0, w / h, 2.0, 520.0);
  const vp = Mat4.mul(proj, view);

  gl.bindFramebuffer(gl.FRAMEBUFFER, null);
  gl.viewport(0, 0, w, h);
  gl.clearColor(0.050, 0.082, 0.114, 1.0); // #0d151e dark slate-navy void
  gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);

  gl.useProgram(mainTerrainProg);
  gl.uniformMatrix4fv(gl.getUniformLocation(mainTerrainProg, "uVP"), false, vp);
  gl.uniformMatrix4fv(gl.getUniformLocation(mainTerrainProg, "uLightVP"), false, lightVP);
  gl.uniform3fv(gl.getUniformLocation(mainTerrainProg, "uSunDir"), sunDir);
  gl.activeTexture(gl.TEXTURE0);
  gl.bindTexture(gl.TEXTURE_2D, smTex);
  gl.uniform1i(gl.getUniformLocation(mainTerrainProg, "uShadowMap"), 0);

  // Terrain
  gl.uniform1f(gl.getUniformLocation(mainTerrainProg, "uIsWater"), 0.0);
  gl.bindVertexArray(terrainVao);
  gl.drawElements(gl.TRIANGLES, terrainIndices.length, gl.UNSIGNED_INT, 0);

  // Diorama Skirt
  gl.disable(gl.CULL_FACE);
  gl.bindVertexArray(skirtVao);
  gl.drawArrays(gl.TRIANGLES, 0, skirtArr.length / 6);
  gl.enable(gl.CULL_FACE);

  // Water
  gl.uniform1f(gl.getUniformLocation(mainTerrainProg, "uIsWater"), 1.0);
  gl.bindVertexArray(waterVao);
  gl.drawElements(gl.TRIANGLES, terrainIndices.length, gl.UNSIGNED_INT, 0);

  // Trees
  gl.useProgram(mainTreeProg);
  gl.uniformMatrix4fv(gl.getUniformLocation(mainTreeProg, "uVP"), false, vp);
  gl.uniformMatrix4fv(gl.getUniformLocation(mainTreeProg, "uLightVP"), false, lightVP);
  gl.uniform3fv(gl.getUniformLocation(mainTreeProg, "uSunDir"), sunDir);
  gl.activeTexture(gl.TEXTURE0);
  gl.bindTexture(gl.TEXTURE_2D, smTex);
  gl.uniform1i(gl.getUniformLocation(mainTreeProg, "uShadowMap"), 0);
  gl.bindVertexArray(treeVao);
  gl.drawArraysInstanced(gl.TRIANGLES, 0, coneArr.length / 4, validTrees);

  return {
    projectWorld(wx, wy, wz) {
      const px = wx * scaleXZ;
      const py = wy * scaleY;
      const pz = -wz * scaleXZ;
      const cx = vp[0]*px + vp[4]*py + vp[8]*pz + vp[12];
      const cy = vp[1]*px + vp[5]*py + vp[9]*pz + vp[13];
      const cw = vp[3]*px + vp[7]*py + vp[11]*pz + vp[15];
      if (cw <= 0.001) return null;
      const ndcX = cx / cw, ndcY = cy / cw;
      return [(ndcX * 0.5 + 0.5) * w, (0.5 - ndcY * 0.5) * h];
    }
  };
}
"""


def run_chrome_screenshot(html_path: str, out_png: str, width: int, height: int) -> None:
    cmd = [
        CHROME_BIN,
        "--headless=new",
        "--no-sandbox",
        "--disable-dev-shm-usage",
        "--use-gl=angle",
        "--use-angle=swiftshader-webgl",
        "--enable-unsafe-swiftshader",
        "--user-data-dir=/tmp/chrome-map-render",
        "--enable-logging=stderr",
        "--v=0",
        "--virtual-time-budget=2500",
        f"--window-size={width},{height}",
        f"--screenshot={out_png}",
        f"file://{html_path}",
    ]
    res = subprocess.run(cmd, check=True, capture_output=True, text=True)
    if "Uncaught" in res.stderr or "Compiler log: ERROR" in res.stderr:
        raise RuntimeError(f"Chrome JS/WebGL error while rendering {out_png}:\n{res.stderr[-2000:]}")
    if not os.path.exists(out_png) or os.path.getsize(out_png) < 25000:
        raise RuntimeError(f"Rendered output {out_png} is suspiciously small ({os.path.getsize(out_png) if os.path.exists(out_png) else 0} bytes)")


def make_standalone_3d_html(assets: dict, width: int, height: int, opts: dict) -> str:
    payload = json.dumps({
        "reliefBytesB64": assets["relief_b64"],
        "treesBytesB64": assets["trees_b64"],
        "cfg": json.loads(assets["cfg_json"]),
        "biomeRows": assets["biome_rows"],
    })
    return f"""<!DOCTYPE html>
<html>
<head><meta charset="utf-8"><style>
html, body {{ margin: 0; padding: 0; overflow: hidden; background: #0d151e; }}
canvas {{ display: block; width: {width}px; height: {height}px; }}
</style></head>
<body>
<canvas id="c" width="{width}" height="{height}"></canvas>
<script>
{WEBGL_ENGINE_JS}
const ASSETS = {payload};
const OPTS = {json.dumps(opts)};
buildDioramaScene(document.getElementById("c"), ASSETS, OPTS);
</script>
</body>
</html>
"""


def make_ui_screen_mockup_html(assets: dict) -> str:
    cfg_obj = json.loads(assets["cfg_json"])
    payload = json.dumps({
        "reliefBytesB64": assets["relief_b64"],
        "treesBytesB64": assets["trees_b64"],
        "cfg": cfg_obj,
        "biomeRows": assets["biome_rows"],
    })
    landmarks = cfg_obj["bakedMap6144"]["landmarks"]
    waterfalls = cfg_obj["bakedMap6144"]["waterfalls"]
    peaks = cfg_obj["bakedMap6144"]["peaks"]

    # Build POI rows matching WorldMapScreenUI
    poi_items = [
        {"id": "camp_hub", "label": "Base Camp", "sub": "Starter Clearing", "color": "#fad652", "x": -6, "y": 14, "z": 4, "kind": "camp"},
        {"id": "garage_main", "label": "Main Garage", "sub": "Unlocked · Repairs & Upgrades", "color": "#5cdb8f", "x": 22, "y": 14, "z": -4, "kind": "garage"},
        {"id": "fuel_1", "label": "Fuel Station", "sub": "Diesel & BioFuel", "color": "#fa9e38", "x": 14, "y": 14, "z": 24, "kind": "fuel"},
        {"id": "sell_1", "label": "Timber Depot", "sub": "Stems sold: 42", "color": "#facc42", "x": -18, "y": 14, "z": -16, "kind": "sell"},
        {"id": "veh_1", "label": "Timber Skidder #1", "sub": "Driving · 148/160 L", "color": "#6bfab0", "x": 180, "y": 16, "z": -120, "kind": "vehicle"},
        {"id": "veh_2", "label": "Heavy Log Truck", "sub": "210/240 L", "color": "#fac242", "x": -420, "y": 18, "z": 260, "kind": "vehicle"},
    ]
    type_colors = {
        "lookout_tower": "#fad157",
        "hunter_cabin": "#e0994d",
        "ruined_watchtower": "#c2b38f",
        "charcoal_kiln_shed": "#f27a3d",
        "stone_cairn": "#c7d6e0",
        "wooden_footbridge": "#52ebf5",
        "stone_bridge": "#52ebf5",
    }
    for lm in landmarks:
        poi_items.append({
            "id": lm["id"],
            "label": lm["name"],
            "sub": f"{lm['type'].replace('_', ' ').title()} · {lm['groundY']:+.0f} m",
            "color": type_colors.get(lm["type"], "#dcebe0"),
            "x": lm["x"], "y": lm["groundY"], "z": lm["z"],
            "kind": lm["type"],
        })
    for wf in waterfalls:
        poi_items.append({
            "id": wf["id"],
            "label": wf["name"],
            "sub": f"Waterfall · {wf['dropM']:.0f} m drop",
            "color": "#4de0ff",
            "x": wf["x"], "y": 95, "z": wf["z"],
            "kind": "waterfall",
        })
    for i, pk in enumerate(peaks):
        poi_items.append({
            "id": f"peak_{i}",
            "label": pk["name"],
            "sub": f"Summit · +{pk['peakM']:.0f} m",
            "color": "#e6f2ff",
            "x": pk["x"], "y": pk["peakM"], "z": pk["z"],
            "kind": "peak",
        })

    poi_json = json.dumps(poi_items)

    return f"""<!DOCTYPE html>
<html>
<head>
<meta charset="utf-8">
<style>
* {{ box-sizing: border-box; margin: 0; padding: 0; }}
html, body {{
  width: 1920px; height: 1080px; overflow: hidden;
  background: #020604;
  font-family: 'Inter', 'Liberation Sans', 'DejaVu Sans', sans-serif;
  color: #f3f2ea;
}}
.backdrop {{
  width: 1920px; height: 1080px;
  display: flex; align-items: center; justify-content: center;
  background: radial-gradient(circle at 50% 50%, rgba(16,32,24,0.85), rgba(2,6,4,0.96));
}}
.modal {{
  width: 1740px; height: 980px;
  background: #0d1612;
  border: 2px solid rgba(158, 224, 184, 0.24);
  border-radius: 20px;
  padding: 12px 16px;
  display: flex; flex-direction: column; gap: 10px;
  box-shadow: 0 24px 70px rgba(0,0,0,0.75);
}}
.header {{
  height: 68px; flex-shrink: 0;
  background: #060c09;
  border: 1.5px solid #db9f3d;
  border-radius: 14px;
  padding: 0 18px;
  display: flex; align-items: center; justify-content: space-between;
}}
.title-col {{ display: flex; flex-direction: column; gap: 2px; }}
.title {{ font-size: 24px; font-weight: 800; color: #faca52; letter-spacing: 1px; }}
.subtitle {{ font-size: 13px; color: #9db4a6; font-weight: 500; }}
.header-right {{ display: flex; align-items: center; gap: 14px; }}
.money-pill {{
  height: 44px; min-width: 204px; padding: 0 14px;
  background: #14221b; border: 1.5px solid #db9f3d; border-radius: 12px;
  display: flex; align-items: center; justify-content: space-between;
}}
.coin {{
  width: 24px; height: 24px; border-radius: 50%;
  background: radial-gradient(circle at 35% 35%, #ffe680, #d49628);
  border: 2px solid #8a5e14;
  display: flex; align-items: center; justify-content: center;
  color: #3d2806; font-weight: 900; font-size: 13px;
}}
.money-val {{ font-size: 19px; font-weight: 800; color: #faca52; }}
.close-btn {{
  height: 44px; width: 146px;
  background: #2b1d10; border: 1.5px solid #916434; border-radius: 10px;
  display: flex; align-items: center; justify-content: center;
  font-size: 14px; font-weight: 800; color: #faca52; letter-spacing: 0.5px;
}}
.body {{
  flex: 1; display: flex; gap: 12px; min-height: 0;
}}
.viewport {{
  flex: 1; position: relative;
  background: #0d151e;
  border: 1.5px solid rgba(158, 224, 184, 0.24);
  border-radius: 12px; overflow: hidden;
}}
#reliefCanvas {{ width: 100%; height: 100%; display: block; }}
.toolbar {{
  position: absolute; top: 12px; left: 12px;
  height: 44px; padding: 0 8px;
  background: rgba(12, 20, 16, 0.90);
  border: 1.5px solid #db9f3d; border-radius: 10px;
  display: flex; align-items: center; gap: 6px;
}}
.tbtn {{
  height: 30px; padding: 0 12px; border-radius: 8px;
  background: #14221b; border: 1px solid rgba(255,240,184,0.22);
  color: #f3f2ea; font-size: 13px; font-weight: 700;
  display: flex; align-items: center; justify-content: center;
}}
.tbtn.gold {{ background: #faca52; color: #19241a; border-color: #ffe89e; }}
.tbtn.active {{ background: #264531; color: #faca52; border-color: #db9f3d; }}
.zoom-lbl {{ width: 52px; text-align: center; font-size: 14px; font-weight: 800; color: #faca52; }}
.compass {{
  position: absolute; top: 12px; right: 12px;
  width: 54px; height: 64px;
  background: rgba(12, 20, 16, 0.90);
  border: 1.5px solid #db9f3d; border-radius: 10px;
  display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 2px;
}}
.compass-n {{ font-size: 15px; font-weight: 800; color: #faca52; }}
.hint-chip {{
  position: absolute; bottom: 12px; left: 12px;
  padding: 6px 12px; border-radius: 8px;
  background: rgba(12, 20, 16, 0.84);
  border: 1px solid rgba(219, 159, 61, 0.45);
  font-size: 12px; color: #c4d6c8; font-weight: 600;
}}
.marker-layer {{
  position: absolute; inset: 0; pointer-events: none;
}}
.marker {{
  position: absolute; transform: translate(-50%, -50%);
  display: flex; flex-direction: column; align-items: center;
}}
.m-dot {{
  width: 22px; height: 22px; border-radius: 50%;
  background: rgba(14, 24, 18, 0.92);
  border: 2px solid currentColor;
  display: flex; align-items: center; justify-content: center;
  font-size: 11px; font-weight: 900;
  box-shadow: 0 3px 8px rgba(0,0,0,0.65);
}}
.m-dot.selected {{
  box-shadow: 0 0 0 3px #faca52, 0 4px 12px rgba(0,0,0,0.8);
}}
.m-lbl {{
  margin-top: 2px; padding: 1px 5px; border-radius: 4px;
  background: rgba(8, 14, 11, 0.78);
  font-size: 10px; font-weight: 700; color: #f4f2e8; white-space: nowrap;
  text-shadow: 0 1px 2px #000;
}}
.tooltip {{
  position: absolute;
  width: 244px; padding: 8px 11px;
  background: rgba(12, 22, 17, 0.96);
  border: 1.5px solid #faca52; border-radius: 10px;
  box-shadow: 0 10px 24px rgba(0,0,0,0.65);
}}
.tt-title {{ font-size: 13px; font-weight: 800; color: #f3f2ea; }}
.tt-sub {{ font-size: 11.5px; color: #9db4a6; margin-top: 2px; }}
.sidebar {{
  width: 316px; flex-shrink: 0;
  background: #060c09;
  border: 1.5px solid rgba(158, 224, 184, 0.24);
  border-radius: 14px; padding: 12px;
  display: flex; flex-direction: column; gap: 10px;
}}
.sec-head {{
  font-size: 13px; font-weight: 800; color: #faca52; letter-spacing: 0.7px;
}}
.layer-grid {{
  display: grid; grid-template-columns: 1fr 1fr; gap: 8px;
}}
.lbtn {{
  height: 32px; border-radius: 8px;
  display: flex; align-items: center; justify-content: center;
  font-size: 11.5px; font-weight: 800; letter-spacing: 0.4px;
  border: 1px solid rgba(255,240,184,0.20);
}}
.lbtn.on {{ background: #264531; color: #faca52; border-color: #db9f3d; }}
.lbtn.off {{ background: #14221b; color: #8da194; }}
.lbtn.span2 {{ grid-column: span 2; }}
.poi-list {{
  flex: 1; overflow: hidden;
  background: rgba(10, 16, 13, 0.72);
  border-radius: 10px; padding: 6px;
  display: flex; flex-direction: column; gap: 6px;
}}
.poi-row {{
  height: 38px; flex-shrink: 0;
  background: #14221b; border-radius: 9px;
  border: 1px solid rgba(158, 224, 184, 0.14);
  padding: 4px 8px 4px 14px; position: relative;
  display: flex; flex-direction: column; justify-content: center;
}}
.poi-row.sel {{
  background: #264531; border-color: #db9f3d;
}}
.poi-accent {{
  position: absolute; left: 5px; top: 7px; bottom: 7px; width: 4px; border-radius: 2px;
}}
.poi-title {{ font-size: 12.5px; font-weight: 700; color: #f3f2ea; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }}
.poi-sub {{ font-size: 11px; color: #9db4a6; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }}
.footer {{
  height: 40px; flex-shrink: 0;
  background: #060c09; border-radius: 10px; padding: 0 14px;
  display: flex; align-items: center; justify-content: space-between;
}}
.foot-left {{ font-size: 13px; color: #a7bcb0; font-weight: 500; }}
.foot-right {{ font-size: 13px; color: #faca52; font-weight: 700; }}
</style>
</head>
<body>
<div class="backdrop">
  <div class="modal">
    <div class="header">
      <div class="title-col">
        <div class="title">WORLD MAP</div>
        <div class="subtitle">6,144 m Open World · 3D Diorama Relief</div>
      </div>
      <div class="header-right">
        <div class="money-pill">
          <div class="coin">$</div>
          <div class="money-val">$14,850</div>
        </div>
        <div class="close-btn">CLOSE &nbsp;[M]</div>
      </div>
    </div>

    <div class="body">
      <div class="viewport" id="vp">
        <canvas id="reliefCanvas" width="1380" height="820"></canvas>
        <div class="marker-layer" id="markers"></div>

        <div class="toolbar">
          <div class="tbtn">-</div>
          <div class="zoom-lbl">1.4x</div>
          <div class="tbtn">+</div>
          <div class="tbtn gold">PLAYER</div>
          <div class="tbtn">FIT</div>
          <div class="tbtn active">3D [T]</div>
        </div>

        <div class="compass">
          <div class="compass-n">N</div>
          <svg width="20" height="22" viewBox="-10 -12 20 24">
            <polygon points="0,-10 7,9 0,4 -7,9" fill="#faca52" stroke="#0c140f" stroke-width="1.5"/>
          </svg>
        </div>

        <div class="hint-chip">Left-Drag: Pan · Right-Drag: Rotate/Tilt · Scroll: Zoom · [T]: 3D / Top-Down</div>
      </div>

      <div class="sidebar">
        <div class="sec-head">MAP LAYERS</div>
        <div class="layer-grid">
          <div class="lbtn on">3D RELIEF</div>
          <div class="lbtn on">CONTOURS</div>
          <div class="lbtn on">LANDMARKS</div>
          <div class="lbtn on">VEHICLES</div>
          <div class="lbtn on">GARAGES</div>
          <div class="lbtn off">FOG OF WAR</div>
        </div>
        <div class="sec-head" style="margin-top:4px;">POINTS OF INTEREST</div>
        <div class="poi-list" id="poiList"></div>
      </div>
    </div>

    <div class="footer">
      <div class="foot-left">Player: (3, -6) NE · Softwood Lowlands &nbsp;|&nbsp; Cursor: (1,340, 220) · +222m · Alpine Peaks</div>
      <div class="foot-right">Skywall Horn — Summit · +222 m &nbsp;(1340, 220)</div>
    </div>
  </div>
</div>

<script>
{WEBGL_ENGINE_JS}
const ASSETS = {payload};
const POIS = {poi_json};

const scene = buildDioramaScene(document.getElementById("reliefCanvas"), ASSETS, {{
  tiltDeg: 50.0,
  yawDeg: -15.0,
  dist: 192.0,
  fovDeg: 34.0,
  vertExag: 3.8,
  gridStep: 1,
  target: [0, 0.5, 0]
}});

// Project player arrow, view cone, and markers directly from 3D world coords
const markerLayer = document.getElementById("markers");
const pPos = scene.projectWorld(3, 16, -6);
if (pPos) {{
  const wrap = document.createElement("div");
  wrap.style.cssText = `position:absolute;left:${{pPos[0]}}px;top:${{pPos[1]}}px;transform:translate(-50%,-50%);pointer-events:none;`;
  wrap.innerHTML = `
    <svg width="120" height="120" viewBox="-60 -60 120 120" style="overflow:visible;">
      <g transform="rotate(35)">
        <path d="M0,0 L-36,-78 A84,84 0 0,1 36,-78 Z" fill="rgba(250,232,140,0.34)" stroke="rgba(250,232,140,0.45)" stroke-width="1"/>
        <polygon points="0,-13 9,9 0,4 -9,9" fill="#ffffff" stroke="#0f1b13" stroke-width="2.2"/>
      </g>
    </svg>`;
  markerLayer.appendChild(wrap);
}}

const glyphMap = {{
  camp: "★", garage: "G", fuel: "F", sell: "$", vehicle: "V",
  lookout_tower: "T", hunter_cabin: "C", ruined_watchtower: "R",
  charcoal_kiln_shed: "K", stone_cairn: "•", wooden_footbridge: "B",
  stone_bridge: "B", waterfall: "≈", peak: "▲"
}};

const selectedId = "peak_0"; // Skywall Horn selected & hovered for showcase
const placedLabels = [];
POIS.forEach((m) => {{
  const pt = scene.projectWorld(m.x, m.y + 8, m.z);
  if (!pt || pt[0] < 36 || pt[0] > 1344 || pt[1] < 36 || pt[1] > 784) return;
  const el = document.createElement("div");
  el.className = "marker";
  el.style.left = pt[0] + "px";
  el.style.top = pt[1] + "px";
  const selCls = m.id === selectedId ? "selected" : "";
  // De-crowd marker captions cleanly so camp-hub icons don't overlap each other
  const isPriority = m.id === selectedId || m.kind === "garage" || m.kind === "peak" || m.kind === "waterfall" || m.kind === "vehicle" || m.kind === "lookout_tower";
  const tooClose = placedLabels.some((p) => Math.abs(p[0] - pt[0]) < 110 && Math.abs(p[1] - pt[1]) < 34);
  const showLabel = isPriority && !tooClose;
  if (showLabel) placedLabels.push([pt[0], pt[1]]);

  el.innerHTML = `
    <div class="m-dot ${{selCls}}" style="color:${{m.color}}">${{glyphMap[m.kind] || "•"}}</div>
    ${{showLabel ? `<div class="m-lbl">${{m.label}}</div>` : ""}}
  `;
  markerLayer.appendChild(el);

  if (m.id === selectedId) {{
    const tt = document.createElement("div");
    tt.className = "tooltip";
    tt.style.left = (pt[0] + 18) + "px";
    tt.style.top = (pt[1] - 58) + "px";
    tt.innerHTML = `<div class="tt-title">${{m.label}}</div><div class="tt-sub">${{m.sub}}</div>`;
    markerLayer.appendChild(tt);
  }}
}});

// Populate POI sidebar list (ensure selected Skywall Horn + key POIs are visible)
const poiList = document.getElementById("poiList");
const sidebarPois = POIS.slice(0, 12);
const selPoi = POIS.find((p) => p.id === selectedId);
if (selPoi && !sidebarPois.some((p) => p.id === selectedId)) {{
  sidebarPois.splice(6, 0, selPoi);
}}
sidebarPois.slice(0, 13).forEach((m) => {{
  const row = document.createElement("div");
  row.className = "poi-row" + (m.id === selectedId ? " sel" : "");
  row.innerHTML = `
    <div class="poi-accent" style="background:${{m.color}}"></div>
    <div class="poi-title">${{m.label}}</div>
    <div class="poi-sub">${{m.sub}}</div>
  `;
  poiList.appendChild(row);
}});
</script>
</body>
</html>
"""


def make_minimap_hud_mockup_html(assets: dict) -> str:
    return f"""<!DOCTYPE html>
<html>
<head>
<meta charset="utf-8">
<style>
* {{ box-sizing: border-box; margin: 0; padding: 0; }}
html, body {{
  width: 1920px; height: 1080px; overflow: hidden;
  background: linear-gradient(160deg, #273e29 0%, #1d3121 55%, #16251a 100%);
  font-family: 'Inter', 'Liberation Sans', 'DejaVu Sans', sans-serif;
  color: #f3f2ea;
}}
.card {{
  position: absolute;
  background: rgba(13, 22, 18, 0.94);
  border: 1.5px solid #c79438;
  border-radius: 14px;
  box-shadow: 0 12px 28px rgba(0,0,0,0.45);
}}
.cash {{ left: 24px; top: 20px; width: 416px; height: 184px; padding: 18px 22px; display: flex; flex-direction: column; justify-content: space-between; }}
.cash-lbl {{ font-size: 13px; font-weight: 700; color: #9db4a6; letter-spacing: 1px; }}
.cash-val {{ font-size: 40px; font-weight: 800; color: #faca52; }}
.cash-sub {{ font-size: 13px; color: #b9cdbe; }}
.topmid {{ left: 680px; top: 20px; width: 560px; height: 64px; padding: 12px 20px; display: flex; align-items: center; justify-content: space-between; }}
.bar-bg {{ width: 320px; height: 12px; background: #182b20; border-radius: 6px; overflow: hidden; }}
.bar-fill {{ width: 42%; height: 100%; background: linear-gradient(90deg, #54b86a, #faca52); }}
.save-ind {{ right: 24px; top: 22px; width: 152px; height: 40px; display: flex; align-items: center; justify-content: center; font-size: 13px; font-weight: 700; color: #a7d9b2; }}
.stamina {{ left: 740px; bottom: 32px; width: 440px; height: 56px; padding: 0 20px; display: flex; align-items: center; justify-content: space-between; }}
.tool {{ right: 24px; bottom: 28px; width: 320px; height: 82px; padding: 12px 18px; display: flex; flex-direction: column; justify-content: center; gap: 4px; }}
.minimap {{
  left: 24px; top: 222px; width: 236px; height: 264px;
  padding: 6px 8px;
  display: flex; flex-direction: column; gap: 5px;
}}
.m-top {{
  height: 26px; display: flex; align-items: center; justify-content: space-between;
}}
.m-btn {{
  height: 24px; padding: 0 10px; border-radius: 7px;
  background: #14221b; border: 1px solid rgba(255,240,184,0.22);
  font-size: 11px; font-weight: 800; color: #faca52;
  display: flex; align-items: center; justify-content: center;
}}
.m-btn.wood {{ background: #2b1d10; border-color: #916434; color: #f3f2ea; }}
.m-vp {{
  flex: 1; position: relative; border-radius: 10px; overflow: hidden;
  border: 1.5px solid #c79438; background: #0d151e;
}}
.m-vp img {{
  position: absolute; width: 1170px; height: 1170px;
  left: -475px; top: -487px;
  image-rendering: auto;
}}
.m-foot {{
  height: 22px; display: flex; align-items: center; justify-content: center;
  font-size: 11px; font-weight: 600; color: #a7bcb0;
}}
</style>
</head>
<body>
  <div class="card cash">
    <div class="cash-lbl">AVAILABLE FUNDS</div>
    <div class="cash-val">$14,850</div>
    <div class="cash-sub">Today: +$2,400 · 42 Stems Sold</div>
  </div>
  <div class="card topmid">
    <div style="font-size:14px;font-weight:800;color:#faca52;">FOREST CLEARANCE</div>
    <div class="bar-bg"><div class="bar-fill"></div></div>
    <div style="font-size:13px;font-weight:700;">42%</div>
  </div>
  <div class="card save-ind">● AUTO-SAVED</div>
  <div class="card stamina">
    <div style="font-size:13px;font-weight:700;color:#9db4a6;">STAMINA</div>
    <div class="bar-bg" style="width:280px;"><div class="bar-fill" style="width:88%;background:#5cd482;"></div></div>
  </div>
  <div class="card tool">
    <div style="font-size:12px;font-weight:700;color:#9db4a6;">EQUIPPED TOOL</div>
    <div style="font-size:17px;font-weight:800;color:#faca52;">Iron Felling Axe</div>
  </div>

  <div class="card minimap">
    <div class="m-top">
      <div class="m-btn">N-UP [N]</div>
      <svg width="16" height="18" viewBox="-10 -12 20 24">
        <polygon points="0,-10 7,9 0,4 -7,9" fill="#faca52"/>
      </svg>
      <div class="m-btn wood">MAP [M]</div>
    </div>
    <div class="m-vp">
      <img src="data:image/png;base64,{assets['minimap_b64']}"/>
      <svg width="220" height="196" style="position:absolute;inset:0;">
        <g transform="translate(110,98) rotate(35)">
          <path d="M0,0 L-28,-62 A68,68 0 0,1 28,-62 Z" fill="rgba(250,232,140,0.36)"/>
          <polygon points="0,-10 7,7 0,3 -7,7" fill="#ffffff" stroke="#0d1710" stroke-width="2"/>
        </g>
        <circle cx="116" cy="96" r="5.5" fill="#5cdb8f" stroke="#0d1710" stroke-width="1.5"/>
        <circle cx="145" cy="118" r="5" fill="#6bfab0" stroke="#0d1710" stroke-width="1.5"/>
        <circle cx="72" cy="138" r="5" fill="#f27a3d" stroke="#0d1710" stroke-width="1.5"/>
      </svg>
    </div>
    <div class="m-foot">Softwood Lowlands · (3, -6)</div>
  </div>
</body>
</html>
"""


def main() -> int:
    repo_root = subprocess.check_output(["git", "rev-parse", "--show-toplevel"], text=True).strip()
    os.makedirs(DEFAULT_MEDIA_DIR, exist_ok=True)
    assets = load_assets_b64(repo_root)

    with tempfile.TemporaryDirectory() as tmp:
        # 1. Tilted 3D relief preview (~48 deg tilt, full chunky diorama slab floating in dark void)
        tilted_html = os.path.join(tmp, "tilted.html")
        with open(tilted_html, "w", encoding="utf-8") as f:
            f.write(make_standalone_3d_html(assets, 1600, 1000, {
                "tiltDeg": 48.0,
                "yawDeg": -16.0,
                "dist": 208.0,
                "fovDeg": 34.0,
                "vertExag": 3.8,
                "gridStep": 1,
                "target": [0, 0.0, 0],
            }))
        tilted_out = os.path.join(DEFAULT_MEDIA_DIR, "map-3d-tilted.png")
        run_chrome_screenshot(tilted_html, tilted_out, 1600, 1000)
        print("Wrote", tilted_out)

        # 2. Top-down 3D relief preview
        topdown_html = os.path.join(tmp, "topdown.html")
        with open(topdown_html, "w", encoding="utf-8") as f:
            f.write(make_standalone_3d_html(assets, 1200, 1200, {
                "tiltDeg": 89.2,
                "yawDeg": 0.0,
                "dist": 248.0,
                "fovDeg": 24.0,
                "vertExag": 3.8,
                "gridStep": 1,
                "target": [0, 0, 0],
            }))
        topdown_out = os.path.join(DEFAULT_MEDIA_DIR, "map-3d-topdown.png")
        run_chrome_screenshot(topdown_html, topdown_out, 1200, 1200)
        print("Wrote", topdown_out)

        # 3. Full GarageUiKit UI Screen Mockup with crisp typography + live 3D WebGL relief
        ui_html = os.path.join(tmp, "ui_screen.html")
        with open(ui_html, "w", encoding="utf-8") as f:
            f.write(make_ui_screen_mockup_html(assets))
        ui_out = os.path.join(DEFAULT_MEDIA_DIR, "map-ui-screen-mockup.png")
        run_chrome_screenshot(ui_html, ui_out, 1920, 1080)
        print("Wrote", ui_out)

        # 4. Minimap HUD placement mockup with crisp text & minimap-relief
        mini_html = os.path.join(tmp, "minimap_hud.html")
        with open(mini_html, "w", encoding="utf-8") as f:
            f.write(make_minimap_hud_mockup_html(assets))
        mini_out = os.path.join(DEFAULT_MEDIA_DIR, "map-ui-minimap-mockup.png")
        run_chrome_screenshot(mini_html, mini_out, 1920, 1080)
        print("Wrote", mini_out)

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
