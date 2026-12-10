"""export_preview_assets.py:
Export real Kenshi 3D head meshes (head + detached eyeball domes + exact eyelid weights matching
LivingEyesMath.cs!) and Before/After PNG textures for every Kenshi race into preview/assets/
so the interactive WebGL preview GUI renders authentic 3D Kenshi heads at 60 FPS in any browser.
"""

from __future__ import annotations

import json
import math
import os
import struct
import sys
import time
from collections import defaultdict, deque
from pathlib import Path

import cv2
import numpy as np
from PIL import Image

KENSHI_DATA = Path(r"G:\SteamLibrary\steamapps\common\Kenshi\data")
HIRES_SKINS = Path(r"G:\SteamLibrary\steamapps\common\Kenshi\mods\KlsHiResCharacters\character\skins")
LIVING_SKINS = Path(r"c:\Users\PatrickMcKee\Documents\Dev-Fun\kls-living-eyes\out\KlsLivingEyes\character\skins")
PREVIEW_DIR = Path(r"c:\Users\PatrickMcKee\Documents\Dev-Fun\kls-living-eyes\preview")
ASSETS_DIR = PREVIEW_DIR / "assets"
MESH_OUT = ASSETS_DIR / "meshes"
TEX_OUT = ASSETS_DIR / "textures"

# Ogre chunk IDs
M_HEADER = 0x1000
M_MESH = 0x3000
M_SUBMESH = 0x4000
M_GEOMETRY = 0x5000
M_GEOMETRY_VERTEX_DECLARATION = 0x5100
M_GEOMETRY_VERTEX_ELEMENT = 0x5110
M_GEOMETRY_VERTEX_BUFFER = 0x5200
M_GEOMETRY_VERTEX_BUFFER_DATA = 0x5210


def read_str(buf: bytes, pos: int):
    nl = buf.find(b"\n", pos)
    if nl == -1:
        return "", len(buf)
    return buf[pos:nl].decode("latin1"), nl + 1


def parse_geom(buf: bytes, start: int, end: int):
    vcount = struct.unpack_from("<I", buf, start)[0]
    pos = start + 4
    elems = []
    buffers = {}
    while pos + 6 <= end:
        cid, clen = struct.unpack_from("<HI", buf, pos)
        cend = min(end, pos + clen)
        p = pos + 6
        if cid == M_GEOMETRY_VERTEX_DECLARATION:
            ep = p
            while ep + 6 <= cend:
                ecid, eclen = struct.unpack_from("<HI", buf, ep)
                if ecid == M_GEOMETRY_VERTEX_ELEMENT:
                    elems.append(struct.unpack_from("<HHHHH", buf, ep + 6))
                ep += max(eclen, 6)
        elif cid == M_GEOMETRY_VERTEX_BUFFER:
            bind_idx, v_size = struct.unpack_from("<HH", buf, p)
            dp = p + 4
            if dp + 6 <= cend:
                dcid, dclen = struct.unpack_from("<HI", buf, dp)
                if dcid == M_GEOMETRY_VERTEX_BUFFER_DATA:
                    buffers[bind_idx] = (v_size, dp + 6)
        pos = cend if clen >= 6 else end

    positions = np.zeros((vcount, 3), dtype=np.float32)
    normals = np.zeros((vcount, 3), dtype=np.float32)
    uvs = np.zeros((vcount, 2), dtype=np.float32)
    for src, vtype, sem, off, idx in elems:
        if src not in buffers:
            continue
        v_size, base = buffers[src]
        if sem == 1 and vtype == 2:
            for i in range(vcount):
                positions[i] = struct.unpack_from("<3f", buf, base + i * v_size + off)
        elif sem == 4 and vtype == 2:
            for i in range(vcount):
                normals[i] = struct.unpack_from("<3f", buf, base + i * v_size + off)
        elif sem == 7 and idx == 0 and vtype in (1, 2):
            for i in range(vcount):
                uvs[i] = struct.unpack_from("<2f", buf, base + i * v_size + off)
    return vcount, positions, normals, uvs


def parse_mesh_first_sub(path: Path):
    raw = path.read_bytes()
    _, pos = read_str(raw, 2)
    shared = None
    sub_geom = None
    indices = None
    while pos + 6 <= len(raw):
        cid, clen = struct.unpack_from("<HI", raw, pos)
        cend = min(len(raw), pos + clen)
        p = pos + 6
        if cid == M_MESH:
            p += 1
            while p + 6 <= cend:
                scid, sclen = struct.unpack_from("<HI", raw, p)
                scend = min(cend, p + sclen)
                sp = p + 6
                if scid == M_GEOMETRY:
                    shared = parse_geom(raw, sp, scend)
                elif scid == M_SUBMESH and indices is None:
                    _, sp = read_str(raw, sp)
                    use_shared = raw[sp] != 0
                    sp += 1
                    idx_count = struct.unpack_from("<I", raw, sp)[0]
                    sp += 4
                    idx_32 = raw[sp] != 0
                    sp += 1
                    if idx_32:
                        indices = np.frombuffer(raw, dtype="<u4", count=idx_count, offset=sp).copy()
                        sp += idx_count * 4
                    else:
                        indices = np.frombuffer(raw, dtype="<u2", count=idx_count, offset=sp).astype(np.uint32)
                        sp += idx_count * 2
                    while sp + 6 <= scend:
                        sscid, ssclen = struct.unpack_from("<HI", raw, sp)
                        sscend = min(scend, sp + ssclen)
                        if sscid == M_GEOMETRY:
                            sub_geom = parse_geom(raw, sp + 6, sscend)
                        sp = sscend if ssclen >= 6 else scend
                    if use_shared:
                        sub_geom = shared
                p = scend if sclen >= 6 else cend
        pos = cend if clen >= 6 else len(raw)
    return sub_geom, indices.reshape(-1, 3)


def fit_sphere(pts: np.ndarray):
    mean = pts.mean(axis=0)
    q = pts - mean
    A = np.hstack([2.0 * q, np.ones((len(q), 1))])
    b = np.sum(q * q, axis=1)
    sol, *_ = np.linalg.lstsq(A, b, rcond=None)
    c = mean + sol[:3]
    r = float(np.sqrt(max(1e-6, sol[3] + np.dot(sol[:3], sol[:3]))))
    resid = float(np.abs(np.linalg.norm(pts - c, axis=1) - r).mean())
    return c.astype(np.float32), r, resid


def smoothstep(e0: float, e1: float, x: float) -> float:
    t = max(0.0, min(1.0, (x - e0) / max(e1 - e0, 1e-6)))
    return t * t * (3.0 - 2.0 * t)


def export_head_mesh(mesh_id: str, mesh_rel: str, is_robot: bool = False):
    full = KENSHI_DATA / mesh_rel
    (vc, pos, nrm, uvs), tris = parse_mesh_first_sub(full)

    # Filter head triangles: uv.y < 0 (head texture atlas!) and Y in head height range
    y_max = float(pos[:, 1].max())
    y_min_head = y_max - (4.2 if not is_robot else 3.8)
    tri_uv_y = uvs[tris, 1].mean(axis=1)
    tri_y = pos[tris, 1].max(axis=1)
    keep = (tri_uv_y < -0.001) & (tri_y > y_min_head)
    head_tris = tris[keep]

    # Compact used vertices
    used = np.unique(head_tris)
    remap = np.full(vc, -1, dtype=np.int32)
    remap[used] = np.arange(len(used), dtype=np.int32)
    h_pos = pos[used].copy()
    h_nrm = nrm[used].copy()
    h_uv = uvs[used].copy()
    h_uv[:, 1] += 1.0  # Convert Kenshi head V in [-1,0] -> [0,1]
    h_tris = remap[head_tris]

    n_hv = len(h_pos)
    # Per-vertex animation attributes:
    # partCode: 0 = head skin, 1 = left eye (+X), 2 = right eye (-X)
    # lidWeights: (upperLidW, lowerLidW)
    part_code = np.zeros(n_hv, dtype=np.float32)
    up_w = np.zeros(n_hv, dtype=np.float32)
    low_w = np.zeros(n_hv, dtype=np.float32)

    eye_meta = None
    if not is_robot:
        # Position-weld head vertices to find the two spherical eyeball domes (exact same logic as LivingEyesMath.cs!)
        q = np.round(h_pos * 500.0).astype(np.int64)
        k2w = {}
        v2w = np.empty(n_hv, dtype=np.int32)
        w2v = []
        for i in range(n_hv):
            k = (int(q[i, 0]), int(q[i, 1]), int(q[i, 2]))
            wid = k2w.get(k)
            if wid is None:
                wid = len(w2v)
                k2w[k] = wid
                w2v.append([])
            v2w[i] = wid
            w2v[wid].append(i)
        adj = defaultdict(set)
        for a, b, c in h_tris:
            wa, wb, wc = int(v2w[a]), int(v2w[b]), int(v2w[c])
            adj[wa].add(wb); adj[wa].add(wc)
            adj[wb].add(wa); adj[wb].add(wc)
            adj[wc].add(wa); adj[wc].add(wb)
        vis = np.zeros(len(w2v), dtype=bool)
        cands = []
        for s in range(len(w2v)):
            if vis[s] or s not in adj:
                continue
            dq = deque([s]); vis[s] = True
            wl = []
            while dq:
                u = dq.popleft(); wl.append(u)
                for nb in adj[u]:
                    if not vis[nb]:
                        vis[nb] = True; dq.append(nb)
            if not (24 <= len(wl) <= 220):
                continue
            orig = [vi for wi in wl for vi in w2v[wi]]
            pts = np.array([h_pos[w2v[wi][0]] for wi in wl], dtype=np.float32)
            uv_c = h_uv[orig]
            us, vs = float(uv_c[:, 0].max() - uv_c[:, 0].min()), float(uv_c[:, 1].max() - uv_c[:, 1].min())
            if us < 0.04 or vs < 0.04 or max(us, vs) / max(min(us, vs), 1e-4) > 2.4:
                continue
            ctr, rad, resid = fit_sphere(pts)
            if not (0.10 <= rad <= 0.42 and resid <= 0.022 and ctr[2] >= 0.35):
                continue
            fwd = h_nrm[orig].mean(axis=0)
            fn = np.linalg.norm(fwd)
            fwd = fwd / fn if fn > 1e-6 else np.array([0, 0, 1], dtype=np.float32)
            if fwd[2] < 0.15:
                continue
            cands.append((ctr, fwd, rad, resid, len(wl), orig))

        best = None
        best_sc = 1e9
        for i in range(len(cands)):
            for j in range(i + 1, len(cands)):
                a, b = cands[i], cands[j]
                dy = abs(a[0][1] - b[0][1])
                dz = abs(a[0][2] - b[0][2])
                dr = abs(a[2] - b[2])
                mx = 0.5 * (a[0][0] + b[0][0])
                sx = abs(a[0][0] - b[0][0])
                if dy > 0.08 or dz > 0.08 or dr > 0.03 or abs(mx + 0.045) > 0.16 or not (0.40 <= sx <= 4.2):
                    continue
                sc = dy * 20 + dz * 20 + dr * 30 + (a[3] + b[3]) * 100
                if sc < best_sc:
                    best_sc = sc
                    best = (a, b)

        if best is not None:
            a, b = best
            leftC, rightC = (a, b) if a[0][0] > b[0][0] else (b, a)
            for vi in leftC[5]:
                part_code[vi] = 1.0
            for vi in rightC[5]:
                part_code[vi] = 2.0

            eye_sep = float(leftC[0][0] - rightC[0][0])
            avg_rad = 0.5 * (leftC[2] + rightC[2])
            avg_fz = 0.5 * float(leftC[1][2] + rightC[1][2])
            if avg_rad > 0.305 or (avg_rad > 0.27 and leftC[4] > 90):
                kind, max_yaw, max_pitch, up_blk, low_blk, z_clr = "Fishman", 0.20, 0.14, 0.46, 0.14, 0.032
            elif eye_sep > 2.4:
                kind, max_yaw, max_pitch, up_blk, low_blk, z_clr = "HiverSoldier", 0.13, 0.11, 0.34, 0.12, 0.020
            elif eye_sep > 0.78 and avg_fz < 0.65:
                kind, max_yaw, max_pitch, up_blk, low_blk, z_clr = "HiverPrince", 0.14, 0.11, 0.36, 0.12, 0.020
            elif eye_sep > 0.78:
                kind, max_yaw, max_pitch, up_blk, low_blk, z_clr = "HiverWorker", 0.19, 0.13, 0.44, 0.14, 0.024
            else:
                kind, max_yaw, max_pitch, up_blk, low_blk, z_clr = "Humanoid", 0.38, 0.22, 0.56, 0.12, 0.026

            is_wide = kind in ("HiverPrince", "HiverSoldier")
            for i in range(n_hv):
                if part_code[i] > 0.5:
                    continue
                p = h_pos[i]
                dL = p - leftC[0]
                dR = p - rightC[0]
                useL = float(np.dot(dL, dL)) < float(np.dot(dR, dR))
                d = dL if useL else dR
                fwd = leftC[1] if useL else rightC[1]
                rad = leftC[2] if useL else rightC[2]
                dist = float(np.linalg.norm(d))
                if dist < rad * 0.85 or dist > rad * (1.85 if is_wide else 2.15):
                    continue
                along_fwd = float(np.dot(d, fwd))
                if along_fwd < rad * (0.10 if is_wide else 0.22):
                    continue
                side_ax = np.cross(np.array([0, 1, 0], dtype=np.float32), fwd)
                side_ax /= max(1e-6, float(np.linalg.norm(side_ax)))
                along_side = abs(float(np.dot(d, side_ax)))
                along_up = float(d[1])
                side_m = 1.0 - smoothstep(rad * 0.72, rad * (1.25 if is_wide else 1.48), along_side)
                if side_m <= 0.02:
                    continue
                rad_m = 1.0 - smoothstep(rad * 1.15, rad * (1.80 if is_wide else 2.08), dist)
                fwd_m = smoothstep(rad * 0.18, rad * 0.58, along_fwd)
                if along_up > 0.005:
                    ub = smoothstep(0.005, rad * 0.24, along_up) * (1.0 - smoothstep(rad * 0.72, rad * 1.38, along_up))
                    w = min(0.96, max(0.0, ub * side_m * rad_m * fwd_m))
                    if w > 0.025:
                        up_w[i] = w
                elif along_up < -0.005:
                    dn = -along_up
                    lb = smoothstep(0.005, rad * 0.22, dn) * (1.0 - smoothstep(rad * 0.60, rad * 1.15, dn))
                    w = min(0.78, max(0.0, lb * side_m * rad_m * fwd_m * 0.78))
                    if w > 0.025:
                        low_w[i] = w

            eye_meta = {
                "kind": kind,
                "leftCenter": [round(float(x), 4) for x in leftC[0]],
                "rightCenter": [round(float(x), 4) for x in rightC[0]],
                "radius": round(float(avg_rad), 4),
                "maxYaw": max_yaw,
                "maxPitch": max_pitch,
                "upperBlink": up_blk,
                "lowerBlink": low_blk,
                "blinkZ": z_clr,
                "eyeVerts": int(np.sum(part_code > 0.5)),
                "lidVerts": int(np.sum((up_w > 0) | (low_w > 0))),
            }

    # Center head cleanly around eye-level origin (so WebGL camera orbits right around the eyes!)
    if eye_meta:
        pivot = 0.5 * (np.array(eye_meta["leftCenter"]) + np.array(eye_meta["rightCenter"]))
        pivot[2] -= 0.45  # slight depth center inside skull
        eye_meta["leftCenter"] = [round(float(eye_meta["leftCenter"][k] - pivot[k]), 4) for k in range(3)]
        eye_meta["rightCenter"] = [round(float(eye_meta["rightCenter"][k] - pivot[k]), 4) for k in range(3)]
    else:
        pivot = np.array([float(h_pos[:, 0].mean()), float(h_pos[:, 1].mean()) + 0.15, float(h_pos[:, 2].mean())], dtype=np.float32)

    h_pos -= pivot[None, :]

    # Compute smooth tangents for DXT5nm normal mapping in WebGL
    tangents = np.zeros((n_hv, 3), dtype=np.float32)
    for a, b, c in h_tris:
        p0, p1, p2 = h_pos[a], h_pos[b], h_pos[c]
        uv0, uv1, uv2 = h_uv[a], h_uv[b], h_uv[c]
        e1, e2 = p1 - p0, p2 - p0
        du1, dv1 = uv1[0] - uv0[0], uv1[1] - uv0[1]
        du2, dv2 = uv2[0] - uv0[0], uv2[1] - uv0[1]
        det = du1 * dv2 - du2 * dv1
        if abs(det) > 1e-8:
            t = (e1 * dv2 - e2 * dv1) / det
            tangents[a] += t; tangents[b] += t; tangents[c] += t
    for i in range(n_hv):
        n = h_nrm[i]
        nl = np.linalg.norm(n)
        if nl > 1e-6:
            n = n / nl
            h_nrm[i] = n
        t = tangents[i] - n * np.dot(n, tangents[i])
        tl = np.linalg.norm(t)
        tangents[i] = t / tl if tl > 1e-6 else np.array([1, 0, 0], dtype=np.float32)

    # Save binary interleaved float32 buffer: pos(3) nrm(3) tan(3) uv(2) partCode(1) upW(1) lowW(1) = 14 floats/vert
    vbuf = np.column_stack([h_pos, h_nrm, tangents, h_uv, part_code, up_w, low_w]).astype("<f4")
    ibuf = h_tris.reshape(-1).astype("<u4")
    MESH_OUT.mkdir(parents=True, exist_ok=True)
    (MESH_OUT / f"{mesh_id}.vbuf").write_bytes(vbuf.tobytes())
    (MESH_OUT / f"{mesh_id}.ibuf").write_bytes(ibuf.tobytes())
    meta = {
        "id": mesh_id,
        "verts": int(n_hv),
        "indices": int(len(ibuf)),
        "isRobot": is_robot,
        "eye": eye_meta,
    }
    (MESH_OUT / f"{mesh_id}.json").write_text(json.dumps(meta, indent=2), encoding="utf-8")
    print(f"  mesh {mesh_id:15s}: verts={n_hv:5d} tris={len(h_tris):5d} eye={eye_meta['kind'] if eye_meta else 'Robot'}")
    return meta


def export_tex_png(src_path: Path, dst_path: Path, max_dim: int = 1024, crop_box=None):
    dst_path.parent.mkdir(parents=True, exist_ok=True)
    im = Image.open(src_path).convert("RGBA")
    if crop_box is not None:
        W, H = im.size
        u0, u1, v0, v1 = crop_box
        im = im.crop((max(0, int(u0 * W)), max(0, int(v0 * H)), min(W, int(u1 * W)), min(H, int(v1 * H))))
    if max(im.size) > max_dim:
        im = im.resize((max_dim, max_dim), Image.LANCZOS)
    im.save(dst_path, compress_level=3)


def best_before_path(rel: str) -> Path:
    hp = HIRES_SKINS / rel
    return hp if hp.exists() else (KENSHI_DATA / "character" / "skins" / rel)


def export_crop_rgb_and_alpha(src_path: Path, dst_rgb: Path, dst_alpha: Path, crop_box, size: int = 384):
    dst_rgb.parent.mkdir(parents=True, exist_ok=True)
    im = Image.open(src_path).convert("RGBA")
    W, H = im.size
    u0, u1, v0, v1 = crop_box
    crop = im.crop((max(0, int(u0 * W)), max(0, int(v0 * H)), min(W, int(u1 * W)), min(H, int(v1 * H))))
    crop = crop.resize((size, size), Image.LANCZOS)
    crop.convert("RGB").save(dst_rgb, compress_level=3)
    crop.split()[3].convert("L").save(dst_alpha, compress_level=3)


def main():
    t0 = time.time()
    ASSETS_DIR.mkdir(parents=True, exist_ok=True)
    print("[1/2] Exporting real Kenshi 3D head meshes + eyeball/eyelid rigging...")
    mesh_specs = [
        ("human_male", r"character\meshes\human\human_male.mesh", False),
        ("human_female", r"character\meshes\human\human_female.mesh", False),
        ("bone_male", r"character\meshes\bone\bone_male.mesh", False),
        ("bone_female", r"character\meshes\bone\bone_female.mesh", False),
        ("hiver_worker", r"character\meshes\stick_person\Stick_person.mesh", False),
        ("hiver_prince", r"character\meshes\stick_person\Stick_person2.mesh", False),
        ("hiver_soldier", r"character\meshes\stick_person\Stick_person3.mesh", False),
        ("hive_queen", r"character\meshes\stick_person\Hive_Queen.mesh", False),
        ("fishman", r"character\meshes\fishman\Fishman.mesh", False),
        ("robot_v1", r"character\meshes\robot\Robot_Variant01.mesh", True),
        ("robot_v2", r"character\meshes\robot\Robot_Variant02.mesh", True),
    ]
    meshes_meta = {}
    for mid, mrel, is_rob in mesh_specs:
        meshes_meta[mid] = export_head_mesh(mid, mrel, is_rob)

    print("[2/2] Exporting Before & After textures (full head + 512px zoomed eye inspector crops)...")
    # Preset characters for the web GUI dropdown!
    PRESETS = [
        {
            "id": "human_m_v1", "name": "Human Male (Greenlander - Steel Blue)", "group": "Humans",
            "mesh": "human_male", "skinTint": [0.14, 0.20, 0.28], "scorchGlow": False,
            "diff": "human_male/human_male_head_diffuse_HI.dds",
            "nrm": "human_male/human_male_head_normal_HI.dds",
            "mask": "human_male/human_male_head_mask.dds",
            "eyeCrop": [0.045, 0.176, 0.677, 0.808],
            "note": "Removed baked red/brown eyelid stripes, added glass-marble iris stroma, limbal ring, sclera capillaries & convex corneal normal."
        },
        {
            "id": "scorch_m", "name": "Scorchlander Male (Glowing Amber Eyes)", "group": "Humans",
            "mesh": "human_male", "skinTint": [0.78, 0.80, 0.82], "scorchGlow": True,
            "diff": "human_male/human_male_head_variant2_diffuse_HI.dds",
            "nrm": "human_male/human_male_head_normal_HI.dds",
            "mask": "sun/human_male_head_mask_eyes_HI.dds",
            "eyeCrop": [0.045, 0.176, 0.677, 0.808],
            "note": "Upscaled Scorchlander eye glow mask to crisp 2K fibrous radial emission gleaming through the wet glass cornea (try Night lighting!)."
        },
        {
            "id": "human_m_v3", "name": "Human Male (Hazel-Green)", "group": "Humans",
            "mesh": "human_male", "skinTint": [0.22, 0.28, 0.36], "scorchGlow": False,
            "diff": "human_male/human_male_head_variant3_diffuse_HI.dds",
            "nrm": "human_male/human_male_head_normal_HI.dds",
            "mask": "human_male/human_male_head_mask.dds",
            "eyeCrop": [0.045, 0.176, 0.677, 0.808],
            "note": "Faithful golden-olive hazel-green glass iris with warm amber collarette and sculpted cornea dome."
        },
        {
            "id": "human_m_v5", "name": "Human Male (Dark Espresso - Gloss Fix)", "group": "Humans",
            "mesh": "human_male", "skinTint": [0.35, 0.42, 0.48], "scorchGlow": False,
            "diff": "human_male/human_male_head_variant5_diffuse_HI.dds",
            "nrm": "human_male/human_male_head_normal_HI.dds",
            "mask": "human_male/human_male_head_mask.dds",
            "eyeCrop": [0.045, 0.176, 0.677, 0.808],
            "note": "Fixed vanilla v5 matte-grey gloss alpha (was capped at 144/255) up to full 252 wet glass specular!"
        },
        {
            "id": "human_f_v1", "name": "Human Female (Greenlander - Warm Hazel)", "group": "Humans",
            "mesh": "human_female", "skinTint": [0.10, 0.15, 0.22], "scorchGlow": False,
            "diff": "human_female/human_female_head_diffuse_HI.dds",
            "nrm": "human_female/human_female_head_normal_HI.dds",
            "mask": "human_female/human_female_head_mask.dds",
            "eyeCrop": [0.098, 0.231, 0.770, 0.903],
            "note": "Clean spherical sclera (zero fake painted crease) with warm hazel-amber glass stroma & full corneal catchlights."
        },
        {
            "id": "scorch_f", "name": "Scorchlander Female (Glowing Amber Eyes)", "group": "Humans",
            "mesh": "human_female", "skinTint": [0.76, 0.78, 0.80], "scorchGlow": True,
            "diff": "human_female/human_female_head_variant2_diffuse_HI.dds",
            "nrm": "human_female/human_female_head_normal_HI.dds",
            "mask": "sun/human_female_head_mask_eyes_HI.dds",
            "eyeCrop": [0.098, 0.231, 0.770, 0.903],
            "note": "Crisp 2K fibrous Scorchlander amber eye glow shining beneath the curved glass cornea."
        },
        {
            "id": "human_f_v5", "name": "Human Female (Seafoam Blue-Grey)", "group": "Humans",
            "mesh": "human_female", "skinTint": [0.12, 0.18, 0.25], "scorchGlow": False,
            "diff": "human_female/human_female_head_variant5_diffuse_HI.dds",
            "nrm": "human_female/human_female_head_variant5_normal_HI.dds",
            "mask": "human_female/human_female_head_mask.dds",
            "eyeCrop": [0.098, 0.231, 0.770, 0.903],
            "note": "Faithful seafoam blue-grey iris with radial fibers, limbal depth, and glass corneal refraction."
        },
        {
            "id": "cannibal_m", "name": "Cannibal Male (Bloodshot - Gloss Fix)", "group": "Cannibals",
            "mesh": "human_male", "skinTint": [0.22, 0.28, 0.34], "scorchGlow": False,
            "diff": "cannibal_male/cannibal_male_head_diffuse.dds",
            "nrm": "human_male/human_male_head_normal_HI.dds",
            "mask": "cannibal_male/cannibal_male_head_mask.dds",
            "eyeCrop": [0.045, 0.176, 0.677, 0.808],
            "note": "Fixed dark matte vanilla alpha (mean 26/255 -> 248/255) so bloodshot cannibal eyes gleam like wet glass."
        },
        {
            "id": "shek_m_v1", "name": "Shek Male (Sapphire Blue)", "group": "Shek",
            "mesh": "bone_male", "skinTint": [0.18, 0.20, 0.22], "scorchGlow": False,
            "diff": "bone_male/bone_male_head_diffuse_HI.dds",
            "nrm": "bone_male/bone_male_head_normal_HI.dds",
            "mask": "bone_male/bone_male_head_mask_HI.dds",
            "eyeCrop": [0.014, 0.145, 0.846, 0.977],
            "note": "Fierce piercing sapphire iris, smoky warrior sclera, removed painted black border for clean 3D rotation."
        },
        {
            "id": "shek_f_v1", "name": "Shek Female (Sapphire - Hollow Alpha Fix!)", "group": "Shek",
            "mesh": "bone_female", "skinTint": [0.14, 0.16, 0.18], "scorchGlow": False,
            "diff": "bone_female/bone_female_head_diffuse_HI.dds",
            "nrm": "bone_female/bone_female_head_normal_HI.dds",
            "mask": "bone_female/bone_female_head_mask_HI.dds",
            "eyeCrop": [0.027, 0.158, 0.701, 0.832],
            "note": "Fixed vanilla Shek Female hollow-donut alpha bug (which had A=0 over the iris/pupil!) -> full glass corneal catchlights!"
        },
        {
            "id": "shek_f_v2", "name": "Shek Female (Glacial Teal)", "group": "Shek",
            "mesh": "bone_female", "skinTint": [0.16, 0.18, 0.20], "scorchGlow": False,
            "diff": "bone_female/bone_female_head_diffuse_variant2_HI.dds",
            "nrm": "bone_female/bone_female_head_normal_variant2_HI.dds",
            "mask": "bone_female/bone_female_head_mask_variant2_HI.dds",
            "eyeCrop": [0.027, 0.158, 0.701, 0.832],
            "note": "Crystalline sea-teal glass iris with fixed corneal gloss alpha and concentric curved blinking."
        },
        {
            "id": "shek_f_v3", "name": "Shek Female (Obsidian Indigo)", "group": "Shek",
            "mesh": "bone_female", "skinTint": [0.20, 0.22, 0.24], "scorchGlow": False,
            "diff": "bone_female/bone_female_head_diffuse_variant3_HI.dds",
            "nrm": "bone_female/bone_female_head_normal_HI.dds",
            "mask": "bone_female/bone_female_head_mask_HI.dds",
            "eyeCrop": [0.027, 0.158, 0.701, 0.832],
            "note": "Brooding dark midnight-indigo Shek warrior eyes with glass depth and crisp corneal reflections."
        },
        {
            "id": "hiver_beep", "name": "Hiver Worker / Beep (Western Hive)", "group": "Hivers",
            "mesh": "hiver_worker", "skinTint": [0.0, 0.0, 0.0], "scorchGlow": False,
            "diff": "stick_person/stick_people_head1_diffuse.dds",
            "nrm": "stick_person/stick_people_head1_normal.dds",
            "mask": None,
            "eyeCrop": [0.000, 0.285, 0.010, 0.295],
            "note": "Beep's iconic large globes transformed into luminous smoky obsidian-amber liquid glass marbles with subtle saccades & quick blinks!"
        },
        {
            "id": "hiver_south", "name": "Southern Hive Worker (Crimson-Bronze)", "group": "Hivers",
            "mesh": "hiver_worker", "skinTint": [0.0, 0.0, 0.0], "scorchGlow": False,
            "diff": "stick_person/stick_people_head1_diffuse_South_Hive.dds",
            "nrm": "stick_person/stick_people_head1_normal.dds",
            "mask": None,
            "eyeCrop": [0.000, 0.285, 0.010, 0.295],
            "note": "Deep crimson-bronze / ember-obsidian glossy insectoid glass globes."
        },
        {
            "id": "hiver_fogman", "name": "Fogman (Frosted Glacial-Cyan)", "group": "Hivers",
            "mesh": "hiver_worker", "skinTint": [0.0, 0.0, 0.0], "scorchGlow": False,
            "diff": "stick_person/stick_people_head1_pale_diffuse.dds",
            "nrm": "stick_person/stick_people_head1_normal.dds",
            "mask": None,
            "eyeCrop": [0.000, 0.285, 0.010, 0.295],
            "note": "Haunting translucent frost-cyan glass marbles with icy specular depth."
        },
        {
            "id": "hiver_prince", "name": "Hiver Prince (Western Hive)", "group": "Hivers",
            "mesh": "hiver_prince", "skinTint": [0.0, 0.0, 0.0], "scorchGlow": False,
            "diff": "stick_person/stick_people_head2_diffuse.dds",
            "nrm": "stick_person/stick_people_head2_normal.dds",
            "mask": None,
            "eyeCrop": [0.015, 0.262, 0.012, 0.258],
            "note": "Lateral-set sculpted glass insectoid globes with tailored wide-socket saccade limits."
        },
        {
            "id": "hiver_soldier", "name": "Hiver Soldier (Hammerhead)", "group": "Hivers",
            "mesh": "hiver_soldier", "skinTint": [0.0, 0.0, 0.0], "scorchGlow": False,
            "diff": "stick_person/stick_people_head3_diffuse.dds",
            "nrm": "stick_person/stick_people_head3_normal.dds",
            "mask": None,
            "eyeCrop": [0.000, 0.285, 0.010, 0.295],
            "note": "Hammerhead stalk eyeballs auto-detected at x = +-1.64 with wet amber-obsidian glass globes!"
        },
        {
            "id": "hive_queen", "name": "Hive Queen (Pearlescent Glass)", "group": "Hivers",
            "mesh": "hive_queen", "skinTint": [0.0, 0.0, 0.0], "scorchGlow": False,
            "diff": "stick_person/Hive_Queen_Head_DIF.dds",
            "nrm": "stick_person/Hive_Queen_Head_NML.dds",
            "mask": None,
            "eyeCrop": [0.000, 0.285, 0.010, 0.295],
            "note": "Pearlescent opalescent ivory-gold glass globes with smooth curved dome normals."
        },
        {
            "id": "fishman", "name": "Fishman / Gurgler (Golden Aquatic)", "group": "Exotic",
            "mesh": "fishman", "skinTint": [0.0, 0.0, 0.0], "scorchGlow": False,
            "diff": "Fishman/Fis-Head_DIF_HI.dds",
            "nrm": "Fishman/Fis-Head-DXT5_NML_HI.dds",
            "mask": None,
            "eyeCrop": [0.665, 0.995, 0.668, 0.998],
            "note": "Iridescent metallic-gold tapetum glass fish eye with deep abyssal pupil & curved dome normal."
        },
        {
            "id": "robot_v2", "name": "Skeleton MkII (Optical Camera Lenses)", "group": "Skeletons",
            "mesh": "robot_v2", "skinTint": [0.0, 0.0, 0.0], "scorchGlow": False,
            "diff": "robot/FaceRobot_V2_DIF_HI.dds",
            "nrm": "robot/FaceRobot_V2_NML_HI.dds",
            "mask": None,
            "eyeCrop": [0.770, 0.926, 0.062, 0.218],
            "note": "Multi-coated anti-reflective optical camera lenses with 7-blade aperture, teal AR Fresnel & amber sensor diode core."
        },
        {
            "id": "robot_v1", "name": "Skeleton Screamer (Binocular Optics)", "group": "Skeletons",
            "mesh": "robot_v1", "skinTint": [0.0, 0.0, 0.0], "scorchGlow": False,
            "diff": "robot/FaceRobot_V1_DIF_HI.dds",
            "nrm": "robot/FaceRobot_V1_NML_HI.dds",
            "mask": None,
            "eyeCrop": [0.942, 1.000, 0.942, 1.000],
            "note": "Smoked multi-coated optical glass lenses with subtle sensor core gleam and convex glass normal."
        },
    ]

    exported_tex = set()
    manifest_presets = []
    for pr in PRESETS:
        pid = pr["id"]
        # Export unique full head before/after diffuse, normal, mask at 1024px for crisp snappy browser loading
        def ensure_tex(rel: str, tag: str, use_living: bool) -> str:
            if not rel:
                return ""
            safe = f"{tag}__{rel.replace('/', '__').replace('.dds', '.png')}"
            if safe not in exported_tex:
                src = (LIVING_SKINS / rel) if (use_living and (LIVING_SKINS / rel).exists()) else best_before_path(rel)
                export_tex_png(src, TEX_OUT / safe, max_dim=1024)
                exported_tex.add(safe)
            return f"assets/textures/{safe}"

        before_diff = ensure_tex(pr["diff"], "before", False)
        after_diff = ensure_tex(pr["diff"], "after", True)
        before_nrm = ensure_tex(pr["nrm"], "before", False)
        after_nrm = ensure_tex(pr["nrm"], "after", True)
        before_mask = ensure_tex(pr["mask"], "before", False) if pr["mask"] else ""
        after_mask = ensure_tex(pr["mask"], "after", True) if pr["mask"] else ""

        # Also export 384px zoomed lossless RGB & Gloss Alpha crop PNGs for the interactive wipe inspector!
        cb_rgb, cb_alp = f"crop_b_rgb__{pid}.png", f"crop_b_alp__{pid}.png"
        ca_rgb, ca_alp = f"crop_a_rgb__{pid}.png", f"crop_a_alp__{pid}.png"
        export_crop_rgb_and_alpha(best_before_path(pr["diff"]), TEX_OUT / cb_rgb, TEX_OUT / cb_alp, pr["eyeCrop"])
        export_crop_rgb_and_alpha(LIVING_SKINS / pr["diff"], TEX_OUT / ca_rgb, TEX_OUT / ca_alp, pr["eyeCrop"])

        manifest_presets.append({
            "id": pid,
            "name": pr["name"],
            "group": pr["group"],
            "mesh": pr["mesh"],
            "skinTint": pr["skinTint"],
            "scorchGlow": pr["scorchGlow"],
            "note": pr["note"],
            "beforeDiff": before_diff,
            "afterDiff": after_diff,
            "beforeNrm": before_nrm,
            "afterNrm": after_nrm,
            "beforeMask": before_mask,
            "afterMask": after_mask,
            "cropBeforeRgb": f"assets/textures/{cb_rgb}",
            "cropBeforeAlpha": f"assets/textures/{cb_alp}",
            "cropAfterRgb": f"assets/textures/{ca_rgb}",
            "cropAfterAlpha": f"assets/textures/{ca_alp}",
        })

    manifest = {"meshes": meshes_meta, "presets": manifest_presets}
    (ASSETS_DIR / "manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    print(f"[DONE] Exported {len(meshes_meta)} 3D head meshes + {len(manifest_presets)} race presets in {time.time() - t0:.1f}s -> {ASSETS_DIR}")


if __name__ == "__main__":
    main()
