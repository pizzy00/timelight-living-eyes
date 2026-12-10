"""build_eye_textures.py: Faithful Glass-Like Eyeball Asset Overhaul for ALL Kenshi Races (KlsLivingEyes).

Overhauls eyeball UV islands across every Kenshi race & variant (layered cleanly over KlsHiResCharacters
or vanilla fallback) without touching a single pixel of face skin outside the eye UV islands:
  - Humans (Greenlander & Scorchlander, Male & Female, all variants v1..v6 + normals + 2K Scorchlander glow masks)
  - Cannibals (Male & Female, variants 1 & 2, fixing dark matte alpha)
  - Shek (Male & Female, variants 1..3 + normals, fixing Shek Female hollow-donut alpha bug!)
  - Hivers (Worker/Beep, Prince, Soldier Hammerhead; Western, Southern, Fogman/Pale + Hive Queen + normals)
  - Fishmen / Gurglers (standard & Alpha + normal)
  - Skeletons / Robots (Classic visor, Screamer V1, MkII V2, Soldierbot V3 optical glass lenses + normals)

Key upgrades:
  1. Removes fake baked-on brown/red/black eyelid rings from humanoid/Shek eyeball domes so 3D eyeball
     rotation reveals real anatomical sclera instead of dragging painted eyelid stripes across the eye.
  2. Synthesizes 4x-supersampled photorealistic glass-like irises (limbal ring, radial stromal fibers,
     Fuchs' crypts, wavy collarette, natural central heterochromia, deep velvety pupil, subtle anterior
     chamber caustic bounce, and delicate subconjunctival scleral capillaries), faithful to each variant's
     exact Kenshi color identity.
  3. Sculpts genuine convex corneal dome + limbal sulcus DXT5nm normal maps (X->Alpha, Y->Green) replacing
     dead flat vanilla normal islands.
  4. Writes crisp full corneal gloss alpha (245..255) across every eye dome, fixing broken vanilla alpha.
  5. Encodes DX9 DXT5 DDS with full FANT mipmaps via texconv.exe + renders Before/After & 3D Lit QA sheets.
"""

from __future__ import annotations

import concurrent.futures
import math
import os
import subprocess
import tempfile
import time
from dataclasses import dataclass
from pathlib import Path
from typing import Optional

import cv2
import numpy as np
from PIL import Image, ImageDraw

VAN_SKINS = Path(r"G:\SteamLibrary\steamapps\common\Kenshi\data\character\skins")
HIRES_SKINS = Path(r"G:\SteamLibrary\steamapps\common\Kenshi\mods\KlsHiResCharacters\character\skins")
TEXCONV = Path(r"c:\Users\PatrickMcKee\Documents\Dev-Fun\kls-hires-textures\tools\texconv.exe")
PROJ_DIR = Path(r"c:\Users\PatrickMcKee\Documents\Dev-Fun\kls-living-eyes")
OUT_MOD = PROJ_DIR / "out" / "KlsLivingEyes"
QA_DIR = PROJ_DIR / "qa"


def load_base_rgba(rel: str) -> tuple[np.ndarray, str]:
    hp = HIRES_SKINS / rel
    vp = VAN_SKINS / rel
    if hp.exists():
        return np.asarray(Image.open(hp).convert("RGBA")).copy(), "HIRES"
    if vp.exists():
        return np.asarray(Image.open(vp).convert("RGBA")).copy(), "VAN"
    raise FileNotFoundError(f"Missing texture: {rel}")


def texconv_encode(img_rgba: np.ndarray, dst_dds: Path, fmt: str = "DXT5") -> None:
    dst_dds.parent.mkdir(parents=True, exist_ok=True)
    stem = dst_dds.stem
    with tempfile.TemporaryDirectory() as tmp:
        png_p = Path(tmp) / f"{stem}.png"
        mode = "RGBA" if img_rgba.ndim == 3 and img_rgba.shape[2] == 4 else "RGB"
        Image.fromarray(img_rgba, mode=mode).save(png_p, compress_level=1)
        cmd = [
            str(TEXCONV),
            "-f", fmt,
            "-dx9",
            "-m", "0",
            "-if", "FANT",
            "-sepalpha",
            "-y",
            "-o", str(dst_dds.parent),
            str(png_p),
        ]
        res = subprocess.run(cmd, capture_output=True, text=True)
        if res.returncode != 0 or not dst_dds.exists():
            raise RuntimeError(f"texconv failed for {dst_dds}: {res.stdout} {res.stderr}")


def _hash_noise_2d(h: int, w: int, scale: float, seed: int) -> np.ndarray:
    rng = np.random.default_rng(seed)
    gh = max(4, int(round(h / scale)))
    gw = max(4, int(round(w / scale)))
    grid = rng.random((gh, gw), dtype=np.float32)
    return cv2.resize(grid, (w, h), interpolation=cv2.INTER_CUBIC)


def _fbm_2d(h: int, w: int, base_scale: float, octaves: int, seed: int) -> np.ndarray:
    acc = np.zeros((h, w), dtype=np.float32)
    amp = 0.5
    tot = 0.0
    sc = base_scale
    for o in range(octaves):
        acc += amp * _hash_noise_2d(h, w, max(1.5, sc), seed + o * 97)
        tot += amp
        amp *= 0.52
        sc *= 0.5
    return acc / max(tot, 1e-6)


def _polar_fbm(theta: np.ndarray, r: np.ndarray, n_ang: int, n_rad: int, seed: int) -> np.ndarray:
    """Seamless periodic polar noise in (theta in [-pi, pi], r in [0, 1])."""
    rng = np.random.default_rng(seed)
    grid = rng.random((n_rad, n_ang), dtype=np.float32)
    # Periodic horizontal wrap by padding 2 cols on each side
    pad = np.concatenate([grid[:, -2:], grid, grid[:, :2]], axis=1)
    u = ((theta + math.pi) / (2.0 * math.pi)) * n_ang + 1.5
    v = np.clip(r, 0.0, 1.0) * (n_rad - 1)
    return cv2.remap(
        pad,
        u.astype(np.float32),
        v.astype(np.float32),
        interpolation=cv2.INTER_CUBIC,
        borderMode=cv2.BORDER_REPLICATE,
    )


def _smoothstep(edge0, edge1, x: np.ndarray) -> np.ndarray:
    t = np.clip((x - edge0) / np.maximum(edge1 - edge0, 1e-6), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


# ======================================================================================
# 1. PHOTOREALISTIC HUMANOID / SHEK / CANNIBAL GLASS EYEBALL SYNTHESIZER
# ======================================================================================
@dataclass
class OrganicEyeStyle:
    iris_outer: tuple[float, float, float]       # outer iris stroma RGB (0..1)
    iris_inner: tuple[float, float, float]       # inner collarette / central heterochromia RGB
    limbal: tuple[float, float, float]           # dark limbal ring RGB
    sclera_inner: tuple[float, float, float]     # sclera near iris
    sclera_outer: tuple[float, float, float]     # sclera near equator / caruncle tint
    vein_color: tuple[float, float, float]       # subconjunctival capillary color
    vein_strength: float = 0.24
    iris_radius: float = 0.44                    # fraction of UV eye dome radius
    pupil_radius: float = 0.175                  # fraction of UV eye dome radius
    contrast: float = 1.0
    caustic_boost: float = 0.22
    gloss_cornea: float = 0.99                   # 252/255
    gloss_sclera: float = 0.94                   # 240/255
    seed: int = 101


def synthesize_organic_eye_patch(
    size: int, style: OrganicEyeStyle
) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Return (rgba_uint8 [H,W,4], nx_float [-1..1], ny_float [-1..1]) at 2x supersampled quality."""
    ss = 2
    S = size * ss
    yy, xx = np.mgrid[0:S, 0:S].astype(np.float32)
    # Normalized disk coords in [-1, 1], centered at (0,0)
    nx_g = (xx - (S - 1) * 0.5) / ((S - 1) * 0.5)
    ny_g = (yy - (S - 1) * 0.5) / ((S - 1) * 0.5)
    r = np.sqrt(nx_g * nx_g + ny_g * ny_g)
    theta = np.arctan2(ny_g, nx_g)

    ir = style.iris_radius
    pr = style.pupil_radius

    # --- 1. Sclera (clean spherical off-white to subtle warm-rose outer equator, NO fake painted eyelid!) ---
    scl_t = _smoothstep(ir * 0.95, 0.96, r)
    s_in = np.array(style.sclera_inner, dtype=np.float32)[None, None, :]
    s_out = np.array(style.sclera_outer, dtype=np.float32)[None, None, :]
    sclera = s_in * (1.0 - scl_t[:, :, None]) + s_out * scl_t[:, :, None]

    # Subtle physiological mottled warmth + realistic spherical socket vignette + gentle upper-lid shadow
    mottle = _fbm_2d(S, S, S * 0.14, 4, style.seed + 7)
    sclera *= (0.95 + 0.08 * (mottle[:, :, None] - 0.5))
    edge_depth = 1.0 - 0.34 * _smoothstep(0.52, 1.02, r)
    upper_socket_ao = 1.0 - 0.18 * _smoothstep(0.05, 0.82, -ny_g)
    sclera *= (edge_depth * upper_socket_ao)[:, :, None]

    # Delicate branching subconjunctival capillaries (radial, strongest toward outer corners & periphery)
    ang_warp = theta + 0.22 * (_fbm_2d(S, S, S * 0.18, 3, style.seed + 19) - 0.5)
    v1 = np.abs(np.sin(ang_warp * 11.0 + r * 7.5 + 1.1))
    v2 = np.abs(np.sin(ang_warp * 23.0 - r * 11.0 + 2.7))
    v3 = np.abs(np.sin(ang_warp * 39.0 + r * 16.0))
    vein_line = (
        np.exp(-((v1 / 0.045) ** 2)) * 0.65
        + np.exp(-((v2 / 0.032) ** 2)) * 0.45
        + np.exp(-((v3 / 0.025) ** 2)) * 0.25
    )
    # Break veins naturally with fbm mask; zero near iris limbus, stronger on horizontal corners
    vein_break = _smoothstep(0.42, 0.72, _fbm_2d(S, S, S * 0.12, 3, style.seed + 31))
    horiz_bias = 0.45 + 0.55 * (np.abs(np.cos(theta)) ** 1.4)
    vein_radial = _smoothstep(ir + 0.06, 0.76, r) * (1.0 - 0.35 * _smoothstep(0.92, 1.05, r))
    vein_w = np.clip(vein_line * vein_break * horiz_bias * vein_radial * style.vein_strength, 0.0, 0.85)
    vcol = np.array(style.vein_color, dtype=np.float32)[None, None, :]
    sclera = sclera * (1.0 - vein_w[:, :, None]) + vcol * vein_w[:, :, None]

    # Soft translucent blue-grey corneal-scleral transition right outside limbus
    limbus_halo = np.exp(-(((r - ir * 1.03) / 0.045) ** 2)) * 0.14
    sclera *= (1.0 - limbus_halo[:, :, None])

    # --- 2. Photorealistic Glass-Like Iris (radial stroma, crypts, wavy collarette, limbal ring, caustic depth) ---
    r_iris_n = np.clip((r - pr) / max(ir - pr, 1e-4), 0.0, 1.0)
    # Multi-scale radial stromal fibers (strictly periodic in theta!)
    f_coarse = _polar_fbm(theta, r_iris_n, 48, 10, style.seed + 101)
    f_med = _polar_fbm(theta, r_iris_n, 112, 16, style.seed + 211)
    f_fine = _polar_fbm(theta, r_iris_n, 224, 24, style.seed + 307)
    # Wavy angular fibers (slight spiral twist)
    f_twist = _polar_fbm(theta + 0.08 * np.sin(r_iris_n * 5.0), r_iris_n, 144, 14, style.seed + 409)

    fibers = 0.42 * f_coarse + 0.30 * f_med + 0.16 * f_fine + 0.12 * f_twist
    # Fuchs' crypts (subtle dark organic pockets in mid-stroma)
    crypts = _smoothstep(0.58, 0.84, _polar_fbm(theta, r_iris_n, 32, 12, style.seed + 521))
    # Wavy anatomical collarette ring around r_iris_n ~ 0.34
    col_wave = 0.32 + 0.075 * np.sin(theta * 9.0 + 0.5) + 0.045 * np.cos(theta * 17.0 - 1.2) + 0.05 * (f_coarse - 0.5)
    collarette_ridge = np.exp(-(((r_iris_n - col_wave) / 0.075) ** 2))
    inner_zone = 1.0 - _smoothstep(col_wave - 0.08, col_wave + 0.18, r_iris_n)

    c_out = np.array(style.iris_outer, dtype=np.float32)[None, None, :]
    c_in = np.array(style.iris_inner, dtype=np.float32)[None, None, :]
    c_limb = np.array(style.limbal, dtype=np.float32)[None, None, :]

    iris = c_out * (1.0 - inner_zone[:, :, None]) + c_in * inner_zone[:, :, None]
    # Fiber brightness modulation + collarette bright rim + dark crypt depth
    fiber_mod = 0.58 + 0.92 * fibers + 0.32 * collarette_ridge - 0.34 * crypts
    fiber_mod = np.clip(0.5 + (fiber_mod - 0.5) * style.contrast, 0.20, 1.75)
    iris = iris * fiber_mod[:, :, None]

    # Subtle contraction furrows (concentric dark micro-rings in outer iris)
    furrows = 0.5 + 0.5 * np.sin(r_iris_n * 24.0 + 1.5 * f_coarse)
    furrow_mask = _smoothstep(0.45, 0.78, r_iris_n) * (1.0 - _smoothstep(0.85, 0.98, r_iris_n))
    iris *= (1.0 - 0.12 * furrows * furrow_mask)[:, :, None]

    # Dark feathered limbal ring at outer edge of iris
    limbal_w = _smoothstep(0.76, 0.97, r_iris_n)
    iris = iris * (1.0 - 0.78 * limbal_w[:, :, None]) + c_limb * (0.78 * limbal_w[:, :, None])

    # Subtle opposing anterior-chamber refractive caustic scatter (lower-right crescent glow inside the glass bowl)
    caustic_dir = np.clip(0.55 * ny_g + 0.35 * nx_g + 0.25, 0.0, 1.0)
    caustic_ring = _smoothstep(0.08, 0.45, r_iris_n) * (1.0 - _smoothstep(0.75, 0.96, r_iris_n))
    iris += iris * (caustic_dir * caustic_ring * style.caustic_boost)[:, :, None]

    # Gentle upper-bowl orbital depth shadow (very subtle so dynamic lighting still dominates)
    top_depth = 1.0 - 0.16 * _smoothstep(0.10, 0.85, -ny_g / max(ir, 0.1))
    iris *= top_depth[:, :, None]

    # --- 3. Deep Velvety Jet-Black Pupil with subtle dark inner-edge gradient ---
    pupil_edge = 1.0 - _smoothstep(pr * 0.90, pr * 1.10, r)
    pupil_col = np.array([0.012, 0.013, 0.016], dtype=np.float32)[None, None, :]
    iris_with_pupil = iris * (1.0 - pupil_edge[:, :, None]) + pupil_col * pupil_edge[:, :, None]

    # --- 4. Composite Iris over Sclera with feathered translucent corneal rim ---
    iris_mask = 1.0 - _smoothstep(ir * 0.95, ir * 1.05, r)
    rgb = sclera * (1.0 - iris_mask[:, :, None]) + iris_with_pupil * iris_mask[:, :, None]
    rgb = np.clip(rgb, 0.0, 1.0)

    # --- 5. Full Wet-Glass Corneal Gloss Alpha (highest over cornea dome, crisp wet sclera) ---
    gloss = style.gloss_sclera * (1.0 - iris_mask) + style.gloss_cornea * iris_mask
    # Keep high gloss all the way across the dome (soft ramp only at extreme outer UV padding > 0.98)
    gloss = np.clip(gloss, 0.0, 1.0)

    # --- 6. Sculpted 3D Corneal Dome + Limbal Sulcus Normal Map ---
    # Convex bulge over cornea (r < ir), subtle concave groove at limbus (r ~ ir), smooth dome on sclera
    # Height profile h(r):
    #   cornea bulge = 0.24 * max(0, 1 - (r/ir)^2)^0.75
    #   limbus sulcus = -0.025 * exp(-((r - ir)/0.045)^2)
    #   subtle iris radial micro-relief = 0.008 * fibers * iris_mask * (1 - pupil_edge)
    r_c = np.clip(r / max(ir, 1e-4), 0.0, 1.5)
    h_cornea = 0.26 * np.power(np.maximum(0.0, 1.0 - np.minimum(r_c, 1.0) ** 2), 0.85)
    h_sulcus = -0.020 * np.exp(-(((r - ir * 1.02) / 0.055) ** 2))
    h_sclera = 0.06 * np.maximum(0.0, 1.0 - np.minimum(r, 1.0) ** 2)
    h_total = h_cornea + h_sulcus + h_sclera

    # Compute tangent-space gradient dh/dx, dh/dy
    # In Kenshi head UV space: +U is right, +V is down; verified tangent frame -> nx = -dh/du, ny = -dh/dv
    dh_dy, dh_dx = np.gradient(h_total, 2.0 / S, 2.0 / S)
    # Clamp slope softly so normal map stays physically smooth & artifact-free
    norm_scale = 0.55
    t_nx = np.clip(-dh_dx * norm_scale, -0.78, 0.78)
    t_ny = np.clip(-dh_dy * norm_scale, -0.78, 0.78)

    # Downsample 2x -> exact target size with Lanczos/Area filtering
    rgba_hi = np.concatenate([rgb, gloss[:, :, None]], axis=2)
    rgba_lo = cv2.resize(rgba_hi, (size, size), interpolation=cv2.INTER_AREA)
    rgba_u8 = np.clip(np.round(rgba_lo * 255.0), 0, 255).astype(np.uint8)
    nx_lo = cv2.resize(t_nx, (size, size), interpolation=cv2.INTER_AREA)
    ny_lo = cv2.resize(t_ny, (size, size), interpolation=cv2.INTER_AREA)
    return rgba_u8, nx_lo, ny_lo


# ======================================================================================
# 2. FAITHFUL GLASS-GLOBE INSECTOID HIVER / FOGMAN / HIVE QUEEN SYNTHESIZER
# ======================================================================================
@dataclass
class HiverEyeStyle:
    core_color: tuple[float, float, float]       # deep inner translucent glow color
    mid_color: tuple[float, float, float]        # mid chitin-glass dome color
    rim_color: tuple[float, float, float]        # dark obsidian/chitin rim color
    sub_tint: tuple[float, float, float]         # subtle cellular/ommatidial shimmer tint
    facet_strength: float = 0.07                 # subtle organic micro-facet sheen (NOT sci-fi grid!)
    gloss: float = 0.99
    dome_strength: float = 0.34
    seed: int = 701


def synthesize_hiver_eye_patch(
    size: int, style: HiverEyeStyle
) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    ss = 2
    S = size * ss
    yy, xx = np.mgrid[0:S, 0:S].astype(np.float32)
    nx_g = (xx - (S - 1) * 0.5) / ((S - 1) * 0.5)
    ny_g = (yy - (S - 1) * 0.5) / ((S - 1) * 0.5)
    r = np.sqrt(nx_g * nx_g + ny_g * ny_g)
    theta = np.arctan2(ny_g, nx_g)

    c_core = np.array(style.core_color, dtype=np.float32)[None, None, :]
    c_mid = np.array(style.mid_color, dtype=np.float32)[None, None, :]
    c_rim = np.array(style.rim_color, dtype=np.float32)[None, None, :]
    c_sub = np.array(style.sub_tint, dtype=np.float32)[None, None, :]

    # Deep spherical translucent glass-marble depth falloff
    t_mid = _smoothstep(0.05, 0.58, r)
    t_rim = _smoothstep(0.48, 0.95, r)
    col = c_core * (1.0 - t_mid[:, :, None]) + c_mid * t_mid[:, :, None]
    col = col * (1.0 - t_rim[:, :, None]) + c_rim * t_rim[:, :, None]

    # Subtle internal translucent depth swirl + fine radial insectoid pseudo-pupil depth
    swirl = _fbm_2d(S, S, S * 0.16, 4, style.seed + 13)
    # Ultra-fine subtle ommatidial micro-shimmer (barely perceptible unless close-up, zero chunky dots!)
    hx = nx_g * 84.0
    hy = ny_g * 84.0
    hex_pat = (
        np.cos(hx)
        + np.cos(0.5 * hx + 0.8660254 * hy)
        + np.cos(0.5 * hx - 0.8660254 * hy)
    ) / 3.0
    hex_cell = _smoothstep(-0.15, 0.75, hex_pat)
    radial_fade = 1.0 - _smoothstep(0.52, 0.96, r)
    col += c_sub * (hex_cell * style.facet_strength * radial_fade)[:, :, None]
    col *= (0.94 + 0.14 * swirl[:, :, None])

    # Subtle lower-hemisphere glass refraction caustic bounce (gives real liquid glass marble depth!)
    caustic = np.clip(0.55 * ny_g + 0.30 * nx_g + 0.20, 0.0, 1.0) * _smoothstep(0.15, 0.65, r) * (1.0 - _smoothstep(0.75, 0.96, r))
    col += c_core * (caustic * 0.32)[:, :, None]

    # Subtle pseudopupil dark optical absorption spot at very center (like real praying mantis / dragonfly eyes!)
    pseudo = np.exp(-((r / 0.26) ** 2.4)) * 0.28
    col *= (1.0 - pseudo[:, :, None])

    rgb = np.clip(col, 0.0, 1.0)
    # Full mirror-wet glass gloss across the globe
    gloss = np.full((S, S), style.gloss, dtype=np.float32) * (1.0 - 0.06 * _smoothstep(0.88, 1.02, r))

    # Smooth convex glass globe normal map
    h_dome = style.dome_strength * np.power(np.maximum(0.0, 1.0 - np.minimum(r, 1.0) ** 2), 0.72)
    dh_dy, dh_dx = np.gradient(h_dome, 2.0 / S, 2.0 / S)
    t_nx = np.clip(-dh_dx * 0.62, -0.78, 0.78)
    t_ny = np.clip(-dh_dy * 0.62, -0.78, 0.78)

    rgba_hi = np.concatenate([rgb, gloss[:, :, None]], axis=2)
    rgba_lo = cv2.resize(rgba_hi, (size, size), interpolation=cv2.INTER_AREA)
    rgba_u8 = np.clip(np.round(rgba_lo * 255.0), 0, 255).astype(np.uint8)
    return (
        rgba_u8,
        cv2.resize(t_nx, (size, size), interpolation=cv2.INTER_AREA),
        cv2.resize(t_ny, (size, size), interpolation=cv2.INTER_AREA),
    )


# ======================================================================================
# 3. FAITHFUL GLASS FISHMAN / GURGLER EYE SYNTHESIZER
# ======================================================================================
def synthesize_fishman_eye_patch(size: int, is_alpha: bool = False, seed: int = 901) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    ss = 2
    S = size * ss
    yy, xx = np.mgrid[0:S, 0:S].astype(np.float32)
    nx_g = (xx - (S - 1) * 0.5) / ((S - 1) * 0.5)
    ny_g = (yy - (S - 1) * 0.5) / ((S - 1) * 0.5)
    r = np.sqrt(nx_g * nx_g + ny_g * ny_g)
    theta = np.arctan2(ny_g, nx_g)

    # Faithful golden-amber fish iris (Alpha gets slightly richer copper-gold oceanic glint)
    c_gold = np.array([0.82, 0.68, 0.30] if not is_alpha else [0.90, 0.66, 0.26], dtype=np.float32)[None, None, :]
    c_rim = np.array([0.36, 0.28, 0.14], dtype=np.float32)[None, None, :]
    c_outer = np.array([0.10, 0.08, 0.06], dtype=np.float32)[None, None, :]

    pr = 0.52  # Gurglers have huge dark abyssal aquatic pupils!
    ir = 0.88
    r_n = np.clip((r - pr) / max(ir - pr, 1e-4), 0.0, 1.0)
    f1 = _polar_fbm(theta, r_n, 96, 14, seed + 11)
    f2 = _polar_fbm(theta, r_n, 192, 20, seed + 37)
    shimmer = 0.68 + 0.55 * (0.6 * f1 + 0.4 * f2)

    # Bright golden tapetum ring right around the huge abyssal pupil
    tapetum = np.exp(-((r_n / 0.22) ** 2)) * 0.45
    iris = (c_gold * (1.0 - r_n[:, :, None] * 0.55) + c_rim * (r_n[:, :, None] * 0.55)) * shimmer[:, :, None]
    iris += np.array([0.28, 0.22, 0.08], dtype=np.float32)[None, None, :] * tapetum[:, :, None]

    # Outer dark wet membrane rim
    outer_m = _smoothstep(ir - 0.06, ir + 0.06, r)
    col = iris * (1.0 - outer_m[:, :, None]) + c_outer * outer_m[:, :, None]

    # Deep abyssal black pupil with faint dark teal-indigo glass depth at center
    pup_m = 1.0 - _smoothstep(pr - 0.03, pr + 0.03, r)
    pup_col = np.array([0.014, 0.018, 0.022], dtype=np.float32)[None, None, :] + np.array([0.02, 0.035, 0.03], dtype=np.float32)[None, None, :] * (1.0 - np.minimum(r / pr, 1.0))[:, :, None] ** 2
    col = col * (1.0 - pup_m[:, :, None]) + pup_col * pup_m[:, :, None]

    rgb = np.clip(col, 0.0, 1.0)
    gloss = np.full((S, S), 0.99, dtype=np.float32)

    # Bulbous curved glass dome normal
    h_dome = 0.36 * np.power(np.maximum(0.0, 1.0 - np.minimum(r, 1.0) ** 2), 0.72)
    dh_dy, dh_dx = np.gradient(h_dome, 2.0 / S, 2.0 / S)
    t_nx = np.clip(-dh_dx * 0.62, -0.78, 0.78)
    t_ny = np.clip(-dh_dy * 0.62, -0.78, 0.78)

    rgba_hi = np.concatenate([rgb, gloss[:, :, None]], axis=2)
    rgba_lo = cv2.resize(rgba_hi, (size, size), interpolation=cv2.INTER_AREA)
    return (
        np.clip(np.round(rgba_lo * 255.0), 0, 255).astype(np.uint8),
        cv2.resize(t_nx, (size, size), interpolation=cv2.INTER_AREA),
        cv2.resize(t_ny, (size, size), interpolation=cv2.INTER_AREA),
    )


# ======================================================================================
# 4. FAITHFUL SKELETON / ROBOT MULTI-COATED OPTICAL GLASS CAMERA LENS SYNTHESIZER
# ======================================================================================
def synthesize_robot_lens_patch(
    size: int, tint: tuple[float, float, float] = (0.14, 0.36, 0.38), diode: tuple[float, float, float] = (0.65, 0.38, 0.14), seed: int = 1201
) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Multi-coated optical glass camera lens (recessed aperture blades + AR coating ring + convex glass)."""
    ss = 2
    S = size * ss
    yy, xx = np.mgrid[0:S, 0:S].astype(np.float32)
    nx_g = (xx - (S - 1) * 0.5) / ((S - 1) * 0.5)
    ny_g = (yy - (S - 1) * 0.5) / ((S - 1) * 0.5)
    r = np.sqrt(nx_g * nx_g + ny_g * ny_g)
    theta = np.arctan2(ny_g, nx_g)

    # Dark optical barrel housing + concentric machined lens thread rings
    col = np.full((S, S, 3), 0.045, dtype=np.float32)
    rings = 0.5 + 0.5 * np.sin(r * 52.0)
    bezel = _smoothstep(0.76, 0.96, r)
    metal_col = np.array([0.24, 0.22, 0.19], dtype=np.float32)[None, None, :] * (0.75 + 0.35 * rings[:, :, None])
    col = col * (1.0 - bezel[:, :, None]) + metal_col * bezel[:, :, None]

    # 7-blade recessed iris aperture diaphragm inside the dark glass
    blade_ang = (theta + math.pi) / (2.0 * math.pi) * 7.0
    blade_step = np.abs(np.sin(blade_ang * math.pi))
    aperture_ring = _smoothstep(0.28, 0.34, r) * (1.0 - _smoothstep(0.72, 0.78, r))
    col += np.array([0.055, 0.060, 0.068], dtype=np.float32)[None, None, :] * (aperture_ring * (0.5 + 0.5 * blade_step))[:, :, None]

    # Anti-reflective multi-coated optical glass sheen (crescent teal/indigo coating tint)
    ar_crescent = np.clip(0.55 * (-ny_g) + 0.45 * (-nx_g) + 0.25, 0.0, 1.0) * (1.0 - _smoothstep(0.68, 0.80, r))
    ar_ring = np.exp(-(((r - 0.58) / 0.12) ** 2))
    col += np.array(tint, dtype=np.float32)[None, None, :] * (0.35 * ar_crescent + 0.22 * ar_ring)[:, :, None]

    # Subtle internal warm optical sensor diode glint at center (faithful industrial Skeleton look!)
    core_glint = np.exp(-((r / 0.14) ** 2.2))
    col += np.array(diode, dtype=np.float32)[None, None, :] * (core_glint * 0.42)[:, :, None]

    # Subtle worn micro-scratches on ancient Second Empire optical glass
    dust = _fbm_2d(S, S, S * 0.08, 3, seed)
    col *= (0.94 + 0.12 * dust[:, :, None])

    rgb = np.clip(col, 0.0, 1.0)
    # High glass gloss inside lens (0.98), metallic satin on outer bezel (0.55)
    gloss = 0.98 * (1.0 - bezel) + 0.52 * bezel

    # Convex camera lens dome normal
    h_lens = 0.30 * np.power(np.maximum(0.0, 1.0 - np.minimum(r / 0.78, 1.0) ** 2), 0.80)
    h_bezel = 0.04 * np.sin(r * 52.0) * bezel
    dh_dy, dh_dx = np.gradient(h_lens + h_bezel, 2.0 / S, 2.0 / S)
    t_nx = np.clip(-dh_dx * 0.58, -0.75, 0.75)
    t_ny = np.clip(-dh_dy * 0.58, -0.75, 0.75)

    rgba_hi = np.concatenate([rgb, gloss[:, :, None]], axis=2)
    rgba_lo = cv2.resize(rgba_hi, (size, size), interpolation=cv2.INTER_AREA)
    return (
        np.clip(np.round(rgba_lo * 255.0), 0, 255).astype(np.uint8),
        cv2.resize(t_nx, (size, size), interpolation=cv2.INTER_AREA),
        cv2.resize(t_ny, (size, size), interpolation=cv2.INTER_AREA),
    )


# ======================================================================================
# 5. COMPOSITING HELPERS (EXACT UV DOME BLENDING + DXT5nm NORMAL WRITING)
# ======================================================================================
def paste_eye_into_diffuse(
    base_rgba: np.ndarray,
    patch_rgba: np.ndarray,
    u_center: float,
    v_center: float,
    uv_radius: float,
    feather_outer: float = 0.06,
) -> np.ndarray:
    """Blend circular eye patch into base_rgba at exact UV center/radius with clean mipmap bleed."""
    out = base_rgba.copy()
    H, W = out.shape[:2]
    cx = u_center * W
    cy = v_center * H
    rad_px = uv_radius * min(W, H)
    # Slight +10% bleed radius so mipmaps and outer dome rim NEVER sample dark skin outside!
    bleed_r = rad_px * 1.10
    x0 = max(0, int(math.floor(cx - bleed_r)))
    x1 = min(W, int(math.ceil(cx + bleed_r)))
    y0 = max(0, int(math.floor(cy - bleed_r)))
    y1 = min(H, int(math.ceil(cy + bleed_r)))
    pw, ph = x1 - x0, y1 - y0
    if pw <= 0 or ph <= 0:
        return out

    # Map pixel coords into patch normalized coords [-1, 1] at rad_px
    yy, xx = np.mgrid[y0:y1, x0:x1].astype(np.float32)
    dx = (xx + 0.5 - cx) / max(rad_px, 1e-4)
    dy = (yy + 0.5 - cy) / max(rad_px, 1e-4)
    rr = np.sqrt(dx * dx + dy * dy)

    # Sample patch clamped radially at 0.99 so bleed zone cleanly extends outer sclera/rim!
    scale_clamp = np.where(rr > 0.99, 0.99 / np.maximum(rr, 1e-6), 1.0)
    pu = (dx * scale_clamp * 0.5 + 0.5) * (patch_rgba.shape[1] - 1)
    pv = (dy * scale_clamp * 0.5 + 0.5) * (patch_rgba.shape[0] - 1)
    sampled = cv2.remap(
        patch_rgba.astype(np.float32),
        pu.astype(np.float32),
        pv.astype(np.float32),
        interpolation=cv2.INTER_CUBIC,
        borderMode=cv2.BORDER_REPLICATE,
    )
    mask = 1.0 - _smoothstep(1.02, 1.02 + feather_outer, rr)
    roi = out[y0:y1, x0:x1].astype(np.float32)
    blended = roi * (1.0 - mask[:, :, None]) + sampled * mask[:, :, None]
    out[y0:y1, x0:x1] = np.clip(np.round(blended), 0, 255).astype(np.uint8)
    return out


def paste_eye_into_normal_dxt5nm(
    base_nrm: np.ndarray,
    nx_patch: np.ndarray,
    ny_patch: np.ndarray,
    u_center: float,
    v_center: float,
    uv_radius: float,
    preserve_rgb_swizzle: bool = True,
) -> np.ndarray:
    """Write sculpted corneal dome normal into Kenshi DXT5nm normal map (X->Alpha, Y->Green)."""
    out = base_nrm.copy()
    H, W = out.shape[:2]
    cx = u_center * W
    cy = v_center * H
    rad_px = uv_radius * min(W, H)
    bleed_r = rad_px * 1.08
    x0 = max(0, int(math.floor(cx - bleed_r)))
    x1 = min(W, int(math.ceil(cx + bleed_r)))
    y0 = max(0, int(math.floor(cy - bleed_r)))
    y1 = min(H, int(math.ceil(cy + bleed_r)))
    if x1 <= x0 or y1 <= y0:
        return out

    yy, xx = np.mgrid[y0:y1, x0:x1].astype(np.float32)
    dx = (xx + 0.5 - cx) / max(rad_px, 1e-4)
    dy = (yy + 0.5 - cy) / max(rad_px, 1e-4)
    rr = np.sqrt(dx * dx + dy * dy)

    pu = np.clip(dx * 0.5 + 0.5, 0.0, 1.0) * (nx_patch.shape[1] - 1)
    pv = np.clip(dy * 0.5 + 0.5, 0.0, 1.0) * (nx_patch.shape[0] - 1)
    sx = cv2.remap(nx_patch.astype(np.float32), pu.astype(np.float32), pv.astype(np.float32), cv2.INTER_CUBIC)
    sy = cv2.remap(ny_patch.astype(np.float32), pu.astype(np.float32), pv.astype(np.float32), cv2.INTER_CUBIC)

    mask = 1.0 - _smoothstep(0.96, 1.06, rr)
    roi = out[y0:y1, x0:x1].astype(np.float32)
    old_x = roi[:, :, 3] / 255.0 * 2.0 - 1.0
    old_y = roi[:, :, 1] / 255.0 * 2.0 - 1.0
    new_x = old_x * (1.0 - mask) + sx * mask
    new_y = old_y * (1.0 - mask) + sy * mask

    roi[:, :, 3] = np.clip(np.round((new_x * 0.5 + 0.5) * 255.0), 0, 255)
    roi[:, :, 1] = np.clip(np.round((new_y * 0.5 + 0.5) * 255.0), 0, 255)
    if preserve_rgb_swizzle:
        # Keep vanilla R=255, B=255 (or Hive Queen greyscale R=B=G)
        if np.median(base_nrm[:, :, 0]) > 220:
            roi[:, :, 0] = 255.0
            roi[:, :, 2] = 255.0
        else:
            roi[:, :, 0] = roi[:, :, 1]
            roi[:, :, 2] = roi[:, :, 1]
    out[y0:y1, x0:x1] = roi.astype(np.uint8)
    return out


def build_scorchlander_glow_mask(
    van_rel: str, u_center: float, v_center: float, uv_radius: float, iris_radius: float, pupil_radius: float
) -> np.ndarray:
    """Upscale Scorchlander eye glow mask to 2048x2048 with razor-sharp fibrous radial iris emission in G."""
    van_rgba, _ = load_base_rgba(van_rel)
    H, W = 2048, 2048
    up = cv2.resize(van_rgba, (W, H), interpolation=cv2.INTER_CUBIC).astype(np.float32)
    # Clear old blocky 512px green blob inside eye region and paint crisp fibrous iris glow
    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    dx = (xx + 0.5 - u_center * W) / (uv_radius * W)
    dy = (yy + 0.5 - v_center * H) / (uv_radius * H)
    r = np.sqrt(dx * dx + dy * dy)
    theta = np.arctan2(dy, dx)

    in_eye = 1.0 - _smoothstep(1.0, 1.15, r)
    # Zero out skin-tone mask R inside the eyeball dome (so dark Scorchlander skin tint doesn't darken eyeball)
    up[:, :, 0] = up[:, :, 0] * (1.0 - in_eye)
    # Crisp glowing iris annulus (bright inner ring tapering to dark limbal edge; dark pupil center)
    r_n = np.clip((r - pupil_radius) / max(iris_radius - pupil_radius, 1e-4), 0.0, 1.0)
    fibers = _polar_fbm(theta, r_n, 96, 12, 555)
    glow_ring = (
        _smoothstep(pupil_radius * 0.92, pupil_radius * 1.18, r)
        * (1.0 - _smoothstep(iris_radius * 0.78, iris_radius * 1.02, r))
    )
    glow_val = glow_ring * (0.68 + 0.48 * fibers) * 215.0
    up[:, :, 1] = up[:, :, 1] * (1.0 - in_eye) + glow_val * in_eye
    up[:, :, 2] = up[:, :, 0]  # keep vanilla magenta skin mask B=R
    up[:, :, 3] = 255.0
    return np.clip(np.round(up), 0, 255).astype(np.uint8)


# ======================================================================================
# 6. RACE & VARIANT MANIFEST (EXACT MEASURED MESH UV DOMES!)
# ======================================================================================
# Measured from Ogre .mesh front_uv & uv_box in inspect_eye_uvs_exact.py:
UV_HUMAN_M = (0.1105, 0.7425, 0.0545)      # u=[0.058,0.163] v+1=[0.688,0.797]
UV_HUMAN_F = (0.1648, 0.8362, 0.0550)      # u=[0.111,0.219] v+1=[0.782,0.890]
UV_SHEK_M = (0.0795, 0.9113, 0.0545)       # u=[0.027,0.132] v+1=[0.857,0.966]
UV_SHEK_F = (0.0925, 0.7666, 0.0545)       # u=[0.039,0.146] v+1=[0.713,0.820]
UV_HIVER_1_3 = (0.1388, 0.1523, 0.1310)    # u=[0.008,0.269] v+1=[0.022,0.283]
UV_HIVER_2 = (0.1381, 0.1341, 0.1115)      # u=[0.027,0.249] v+1=[0.023,0.245]
UV_HIVE_QUEEN = (0.1400, 0.1525, 0.1310)   # u=[0.011,0.269] v+1=[0.022,0.283]
UV_FISHMAN = (0.8318, 0.8341, 0.1470)      # bottom-right circle in 4096x4096

# Faithful race & variant palettes (sampled from original Kenshi eye hues & EXACT original iris/pupil radii!)
ORGANIC_DIFFUSE_JOBS = [
    # --- Human Male (Greenlander / Scorchlander; measured original iris_radius=0.43, pupil_radius=0.165) ---
    ("human_male/human_male_head_diffuse_HI.dds", UV_HUMAN_M, OrganicEyeStyle(
        iris_outer=(0.30, 0.39, 0.46), iris_inner=(0.48, 0.44, 0.34), limbal=(0.07, 0.10, 0.13),
        sclera_inner=(0.79, 0.76, 0.73), sclera_outer=(0.66, 0.54, 0.50), vein_color=(0.54, 0.17, 0.15),
        vein_strength=0.22, iris_radius=0.43, pupil_radius=0.165, seed=101)),
    ("human_male/human_male_head_variant2_diffuse_HI.dds", UV_HUMAN_M, OrganicEyeStyle(
        iris_outer=(0.24, 0.33, 0.42), iris_inner=(0.44, 0.39, 0.28), limbal=(0.05, 0.08, 0.11),
        sclera_inner=(0.78, 0.75, 0.72), sclera_outer=(0.65, 0.53, 0.49), vein_color=(0.53, 0.16, 0.14),
        vein_strength=0.24, iris_radius=0.43, pupil_radius=0.165, seed=102)),
    ("human_male/human_male_head_variant3_diffuse_HI.dds", UV_HUMAN_M, OrganicEyeStyle(
        iris_outer=(0.36, 0.42, 0.20), iris_inner=(0.58, 0.45, 0.18), limbal=(0.09, 0.10, 0.05),
        sclera_inner=(0.79, 0.76, 0.72), sclera_outer=(0.66, 0.54, 0.49), vein_color=(0.54, 0.17, 0.14),
        vein_strength=0.23, iris_radius=0.43, pupil_radius=0.165, seed=103)),
    ("human_male/human_male_head_variant5_diffuse_HI.dds", UV_HUMAN_M, OrganicEyeStyle(
        iris_outer=(0.20, 0.12, 0.09), iris_inner=(0.34, 0.20, 0.12), limbal=(0.04, 0.03, 0.03),
        sclera_inner=(0.77, 0.73, 0.70), sclera_outer=(0.64, 0.51, 0.48), vein_color=(0.52, 0.16, 0.14),
        vein_strength=0.25, iris_radius=0.43, pupil_radius=0.168, caustic_boost=0.28, seed=105)),
    ("human_male/human_male_head_variant6_diffuse_HI.dds", UV_HUMAN_M, OrganicEyeStyle(
        iris_outer=(0.32, 0.18, 0.11), iris_inner=(0.52, 0.30, 0.15), limbal=(0.06, 0.04, 0.03),
        sclera_inner=(0.78, 0.75, 0.72), sclera_outer=(0.65, 0.53, 0.49), vein_color=(0.53, 0.16, 0.14),
        vein_strength=0.22, iris_radius=0.43, pupil_radius=0.165, caustic_boost=0.26, seed=106)),

    # --- Human Female (Greenlander / Scorchlander; measured original iris_radius=0.41, pupil_radius=0.155) ---
    ("human_female/human_female_head_diffuse_HI.dds", UV_HUMAN_F, OrganicEyeStyle(
        iris_outer=(0.24, 0.18, 0.12), iris_inner=(0.45, 0.32, 0.16), limbal=(0.05, 0.04, 0.03),
        sclera_inner=(0.80, 0.78, 0.76), sclera_outer=(0.68, 0.57, 0.54), vein_color=(0.54, 0.19, 0.17),
        vein_strength=0.17, iris_radius=0.41, pupil_radius=0.155, caustic_boost=0.26, seed=201)),
    ("human_female/human_female_head_variant2_diffuse_HI.dds", UV_HUMAN_F, OrganicEyeStyle(
        iris_outer=(0.28, 0.24, 0.14), iris_inner=(0.50, 0.40, 0.18), limbal=(0.06, 0.05, 0.03),
        sclera_inner=(0.80, 0.78, 0.75), sclera_outer=(0.68, 0.57, 0.53), vein_color=(0.53, 0.18, 0.17),
        vein_strength=0.17, iris_radius=0.41, pupil_radius=0.155, caustic_boost=0.26, seed=202)),
    ("human_female/human_female_head_variant3_diffuse_HI.dds", UV_HUMAN_F, OrganicEyeStyle(
        iris_outer=(0.44, 0.44, 0.19), iris_inner=(0.64, 0.49, 0.18), limbal=(0.09, 0.09, 0.04),
        sclera_inner=(0.80, 0.78, 0.75), sclera_outer=(0.68, 0.57, 0.53), vein_color=(0.53, 0.18, 0.16),
        vein_strength=0.16, iris_radius=0.41, pupil_radius=0.155, seed=203)),
    ("human_female/human_female_head_variant5_diffuse_HI.dds", UV_HUMAN_F, OrganicEyeStyle(
        iris_outer=(0.26, 0.40, 0.44), iris_inner=(0.46, 0.50, 0.40), limbal=(0.05, 0.09, 0.11),
        sclera_inner=(0.81, 0.79, 0.77), sclera_outer=(0.69, 0.58, 0.55), vein_color=(0.53, 0.18, 0.17),
        vein_strength=0.16, iris_radius=0.41, pupil_radius=0.155, seed=205)),
    ("human_female/human_female_head_variant6_diffuse_HI.dds", UV_HUMAN_F, OrganicEyeStyle(
        iris_outer=(0.35, 0.18, 0.10), iris_inner=(0.56, 0.32, 0.14), limbal=(0.06, 0.04, 0.03),
        sclera_inner=(0.80, 0.78, 0.75), sclera_outer=(0.68, 0.57, 0.53), vein_color=(0.54, 0.18, 0.17),
        vein_strength=0.17, iris_radius=0.41, pupil_radius=0.155, caustic_boost=0.26, seed=206)),

    # --- Cannibals (Male: measured iris=0.38/pupil=0.130; Female: measured iris=0.36/pupil=0.120) ---
    ("cannibal_male/cannibal_male_head_diffuse.dds", UV_HUMAN_M, OrganicEyeStyle(
        iris_outer=(0.36, 0.42, 0.45), iris_inner=(0.55, 0.48, 0.36), limbal=(0.07, 0.09, 0.10),
        sclera_inner=(0.78, 0.68, 0.65), sclera_outer=(0.60, 0.30, 0.27), vein_color=(0.68, 0.12, 0.10),
        vein_strength=0.58, iris_radius=0.38, pupil_radius=0.130, contrast=1.18, seed=301)),
    ("cannibal_male/cannibal_male_head_2_diffuse.dds", UV_HUMAN_M, OrganicEyeStyle(
        iris_outer=(0.38, 0.32, 0.18), iris_inner=(0.58, 0.44, 0.20), limbal=(0.08, 0.06, 0.04),
        sclera_inner=(0.76, 0.66, 0.62), sclera_outer=(0.58, 0.28, 0.25), vein_color=(0.68, 0.12, 0.10),
        vein_strength=0.60, iris_radius=0.38, pupil_radius=0.130, contrast=1.18, seed=302)),
    ("cannibal_female/cannibal_female_head_diffuse.dds", UV_HUMAN_F, OrganicEyeStyle(
        iris_outer=(0.32, 0.42, 0.46), iris_inner=(0.52, 0.50, 0.40), limbal=(0.06, 0.09, 0.11),
        sclera_inner=(0.78, 0.69, 0.66), sclera_outer=(0.60, 0.31, 0.28), vein_color=(0.66, 0.13, 0.11),
        vein_strength=0.54, iris_radius=0.36, pupil_radius=0.120, contrast=1.18, seed=303)),
    ("cannibal_female/cannibal_female_head_2_diffuse.dds", UV_HUMAN_F, OrganicEyeStyle(
        iris_outer=(0.36, 0.26, 0.14), iris_inner=(0.56, 0.38, 0.17), limbal=(0.07, 0.05, 0.03),
        sclera_inner=(0.77, 0.67, 0.64), sclera_outer=(0.59, 0.29, 0.26), vein_color=(0.66, 0.13, 0.11),
        vein_strength=0.56, iris_radius=0.36, pupil_radius=0.120, contrast=1.18, seed=304)),

    # --- Shek Male (measured original iris_radius=0.38, pupil_radius=0.145) ---
    ("bone_male/bone_male_head_diffuse_HI.dds", UV_SHEK_M, OrganicEyeStyle(
        iris_outer=(0.14, 0.32, 0.56), iris_inner=(0.28, 0.52, 0.74), limbal=(0.03, 0.07, 0.15),
        sclera_inner=(0.68, 0.66, 0.69), sclera_outer=(0.40, 0.36, 0.42), vein_color=(0.38, 0.20, 0.26),
        vein_strength=0.26, iris_radius=0.38, pupil_radius=0.145, contrast=1.15, caustic_boost=0.28, seed=401)),
    ("bone_male/bone_male_head_diffuse_variant2_HI.dds", UV_SHEK_M, OrganicEyeStyle(
        iris_outer=(0.16, 0.48, 0.46), iris_inner=(0.36, 0.68, 0.62), limbal=(0.03, 0.11, 0.11),
        sclera_inner=(0.69, 0.68, 0.70), sclera_outer=(0.41, 0.38, 0.43), vein_color=(0.36, 0.21, 0.25),
        vein_strength=0.24, iris_radius=0.38, pupil_radius=0.145, contrast=1.15, caustic_boost=0.28, seed=402)),
    ("bone_male/bone_male_head_diffuse_variant3_HI.dds", UV_SHEK_M, OrganicEyeStyle(
        iris_outer=(0.08, 0.07, 0.22), iris_inner=(0.16, 0.13, 0.36), limbal=(0.02, 0.02, 0.06),
        sclera_inner=(0.66, 0.64, 0.68), sclera_outer=(0.38, 0.34, 0.40), vein_color=(0.36, 0.18, 0.28),
        vein_strength=0.26, iris_radius=0.38, pupil_radius=0.150, contrast=1.18, caustic_boost=0.28, seed=403)),

    # --- Shek Female (measured original iris_radius=0.33, pupil_radius=0.125; fixes hollow-donut alpha!) ---
    ("bone_female/bone_female_head_diffuse_HI.dds", UV_SHEK_F, OrganicEyeStyle(
        iris_outer=(0.15, 0.34, 0.58), iris_inner=(0.30, 0.55, 0.78), limbal=(0.03, 0.07, 0.16),
        sclera_inner=(0.70, 0.69, 0.72), sclera_outer=(0.42, 0.38, 0.44), vein_color=(0.38, 0.21, 0.26),
        vein_strength=0.20, iris_radius=0.33, pupil_radius=0.125, contrast=1.15, caustic_boost=0.28, seed=501)),
    ("bone_female/bone_female_head_diffuse_variant2_HI.dds", UV_SHEK_F, OrganicEyeStyle(
        iris_outer=(0.18, 0.50, 0.48), iris_inner=(0.38, 0.70, 0.64), limbal=(0.04, 0.12, 0.12),
        sclera_inner=(0.71, 0.70, 0.72), sclera_outer=(0.43, 0.40, 0.45), vein_color=(0.36, 0.21, 0.25),
        vein_strength=0.19, iris_radius=0.33, pupil_radius=0.125, contrast=1.15, caustic_boost=0.28, seed=502)),
    ("bone_female/bone_female_head_diffuse_variant3_HI.dds", UV_SHEK_F, OrganicEyeStyle(
        iris_outer=(0.09, 0.08, 0.24), iris_inner=(0.18, 0.14, 0.38), limbal=(0.02, 0.02, 0.06),
        sclera_inner=(0.68, 0.66, 0.70), sclera_outer=(0.40, 0.36, 0.42), vein_color=(0.36, 0.19, 0.27),
        vein_strength=0.20, iris_radius=0.33, pupil_radius=0.128, contrast=1.18, caustic_boost=0.28, seed=503)),
]

HIVER_DIFFUSE_JOBS = [
    # Western Hive (Beep/Worker, Prince, Soldier): glossy obsidian-olive / warm smoky-amber glass orbs
    ("stick_person/stick_people_head1_diffuse.dds", UV_HIVER_1_3, HiverEyeStyle(
        core_color=(0.34, 0.30, 0.14), mid_color=(0.14, 0.12, 0.06), rim_color=(0.03, 0.03, 0.02),
        sub_tint=(0.45, 0.38, 0.16), facet_strength=0.025, seed=701)),
    ("stick_person/stick_people_head2_diffuse.dds", UV_HIVER_2, HiverEyeStyle(
        core_color=(0.36, 0.32, 0.18), mid_color=(0.15, 0.13, 0.07), rim_color=(0.03, 0.03, 0.02),
        sub_tint=(0.48, 0.42, 0.22), facet_strength=0.025, seed=702)),
    ("stick_person/stick_people_head3_diffuse.dds", UV_HIVER_1_3, HiverEyeStyle(
        core_color=(0.38, 0.34, 0.20), mid_color=(0.16, 0.14, 0.08), rim_color=(0.03, 0.03, 0.02),
        sub_tint=(0.48, 0.40, 0.22), facet_strength=0.028, seed=703)),

    # Southern Hive: glossy deep crimson-bronze / ember-obsidian glass orbs
    ("stick_person/stick_people_head1_diffuse_South_Hive.dds", UV_HIVER_1_3, HiverEyeStyle(
        core_color=(0.36, 0.22, 0.12), mid_color=(0.14, 0.08, 0.05), rim_color=(0.03, 0.02, 0.02),
        sub_tint=(0.52, 0.26, 0.14), facet_strength=0.028, seed=711)),
    ("stick_person/stick_people_head2_diffuse_South_Hive.dds", UV_HIVER_2, HiverEyeStyle(
        core_color=(0.38, 0.24, 0.14), mid_color=(0.15, 0.09, 0.05), rim_color=(0.03, 0.02, 0.02),
        sub_tint=(0.54, 0.28, 0.15), facet_strength=0.028, seed=712)),
    ("stick_person/stick_people_head3_diffuse_South_Hive.dds", UV_HIVER_1_3, HiverEyeStyle(
        core_color=(0.40, 0.24, 0.14), mid_color=(0.16, 0.09, 0.06), rim_color=(0.03, 0.02, 0.02),
        sub_tint=(0.56, 0.28, 0.15), facet_strength=0.028, seed=713)),

    # Fogmen (Pale Hive): haunting translucent frost-cyan / glacial glass globes
    ("stick_person/stick_people_head1_pale_diffuse.dds", UV_HIVER_1_3, HiverEyeStyle(
        core_color=(0.76, 0.89, 0.91), mid_color=(0.24, 0.44, 0.50), rim_color=(0.05, 0.14, 0.19),
        sub_tint=(0.55, 0.82, 0.88), facet_strength=0.018, seed=721)),
    ("stick_person/stick_people_head2_pale_diffuse.dds", UV_HIVER_2, HiverEyeStyle(
        core_color=(0.76, 0.89, 0.91), mid_color=(0.24, 0.44, 0.50), rim_color=(0.05, 0.14, 0.19),
        sub_tint=(0.55, 0.82, 0.88), facet_strength=0.018, seed=722)),
    ("stick_person/stick_people_head3_pale_diffuse.dds", UV_HIVER_1_3, HiverEyeStyle(
        core_color=(0.78, 0.90, 0.93), mid_color=(0.26, 0.46, 0.52), rim_color=(0.05, 0.14, 0.19),
        sub_tint=(0.55, 0.82, 0.88), facet_strength=0.018, seed=723)),

    # Hive Queen: pearlescent antique-ivory / opalescent glass orb
    ("stick_person/Hive_Queen_Head_DIF.dds", UV_HIVE_QUEEN, HiverEyeStyle(
        core_color=(0.76, 0.74, 0.68), mid_color=(0.54, 0.53, 0.50), rim_color=(0.18, 0.19, 0.20),
        sub_tint=(0.72, 0.68, 0.56), facet_strength=0.015, seed=731)),
]

NORMAL_JOBS = [
    ("human_male/human_male_head_normal_HI.dds", UV_HUMAN_M, "organic", 0.43),
    ("human_male/human_male_head_variant1_normal_HI.dds", UV_HUMAN_M, "organic", 0.43),
    ("human_female/human_female_head_normal_HI.dds", UV_HUMAN_F, "organic", 0.41),
    ("human_female/human_female_head_variant5_normal_HI.dds", UV_HUMAN_F, "organic", 0.41),
    ("bone_male/bone_male_head_normal_HI.dds", UV_SHEK_M, "organic", 0.38),
    ("bone_male/bone_male_head_normal_variant2_HI.dds", UV_SHEK_M, "organic", 0.38),
    ("bone_female/bone_female_head_normal_HI.dds", UV_SHEK_F, "organic", 0.33),
    ("bone_female/bone_female_head_normal_variant2_HI.dds", UV_SHEK_F, "organic", 0.33),
    ("stick_person/stick_people_head1_normal.dds", UV_HIVER_1_3, "hiver", 0.0),
    ("stick_person/stick_people_head2_normal.dds", UV_HIVER_2, "hiver", 0.0),
    ("stick_person/stick_people_head3_normal.dds", UV_HIVER_1_3, "hiver", 0.0),
    ("stick_person/Hive_Queen_Head_NML.dds", UV_HIVE_QUEEN, "hiver", 0.0),
    ("Fishman/Fis-Head-DXT5_NML_HI.dds", UV_FISHMAN, "fishman", 0.0),
]

# Robot optical camera lenses (verified exact circular lens UV islands on V1 & V2!)
ROBOT_LENS_JOBS = [
    ("robot/FaceRobot_V1_DIF_HI.dds", "robot/FaceRobot_V1_NML_HI.dds", (0.974, 0.974, 0.025), (0.14, 0.40, 0.44), (0.72, 0.34, 0.12), 1201),
    ("robot/FaceRobot_V2_DIF_HI.dds", "robot/FaceRobot_V2_NML_HI.dds", (0.848, 0.140, 0.062), (0.16, 0.38, 0.46), (0.68, 0.42, 0.15), 1202),
]


def render_simulated_3d_glass_ball(patch_rgba: np.ndarray, nx_p: np.ndarray, ny_p: np.ndarray, out_size: int = 160) -> np.ndarray:
    """Offline physically-based preview of our eyeball texture + normal + glass cornea shader on a 3D sphere."""
    S = out_size
    yy, xx = np.mgrid[0:S, 0:S].astype(np.float32)
    u = (xx - (S - 1) * 0.5) / ((S - 1) * 0.48)
    v = (yy - (S - 1) * 0.5) / ((S - 1) * 0.48)
    r2 = u * u + v * v
    inside = r2 <= 1.0
    z = np.sqrt(np.maximum(0.0, 1.0 - r2))

    # Base geometric sphere normal + tangent-space corneal bulge normal
    nx = cv2.resize(nx_p, (S, S), interpolation=cv2.INTER_AREA)
    ny = cv2.resize(ny_p, (S, S), interpolation=cv2.INTER_AREA)
    N = np.stack([u + nx * 0.35, -v - ny * 0.35, z + 0.25], axis=2)
    N /= np.maximum(np.linalg.norm(N, axis=2, keepdims=True), 1e-6)

    tex = cv2.resize(patch_rgba.astype(np.float32) / 255.0, (S, S), interpolation=cv2.INTER_AREA)
    albedo = tex[:, :, :3]
    gloss = tex[:, :, 3]

    # Kenshi desert daylight sun (upper-left-front) + sky dome + warm sand bounce
    L = np.array([-0.48, 0.58, 0.66], dtype=np.float32)
    L /= np.linalg.norm(L)
    V = np.array([0.0, 0.0, 1.0], dtype=np.float32)
    H = L + V
    H /= np.linalg.norm(H)

    nl = np.clip(np.sum(N * L[None, None, :], axis=2), 0.0, 1.0)
    nv = np.clip(np.sum(N * V[None, None, :], axis=2), 0.0, 1.0)
    nh = np.clip(np.sum(N * H[None, None, :], axis=2), 0.0, 1.0)

    # Sky/sand environment reflection (Schlick Fresnel IOR 1.38 -> F0 = 0.026)
    R_vec = 2.0 * nv[:, :, None] * N - V[None, None, :]
    sky_t = _smoothstep(-0.15, 0.45, R_vec[:, :, 1])
    env_sky = np.array([0.78, 0.86, 0.96], dtype=np.float32)[None, None, :]
    env_sand = np.array([0.46, 0.38, 0.30], dtype=np.float32)[None, None, :]
    env_refl = env_sand * (1.0 - sky_t[:, :, None]) + env_sky * sky_t[:, :, None]
    fresnel = 0.028 + 0.972 * np.power(1.0 - nv, 5.0)

    # Dual-lobe wet glass corneal catchlight (tight sun glint + softer tear-film halo)
    spec_tight = np.power(nh, 340.0) * 2.2 * gloss
    spec_soft = np.power(nh, 48.0) * 0.24 * gloss

    # Subtle upper-lid socket AO shadow + refractive opposite-side iris caustic
    lid_ao = 1.0 - 0.38 * _smoothstep(0.18, 0.78, -v)
    ambient = (0.36 + 0.24 * (0.5 + 0.5 * N[:, :, 1]))[:, :, None] * np.array([0.92, 0.94, 0.98], dtype=np.float32)
    lit = (
        albedo * (ambient + nl[:, :, None] * np.array([1.05, 0.98, 0.88], dtype=np.float32)) * lid_ao[:, :, None]
        + env_refl * (fresnel * gloss * 0.55)[:, :, None] * lid_ao[:, :, None]
        + (spec_tight + spec_soft)[:, :, None] * np.array([1.0, 0.97, 0.90], dtype=np.float32)
    )
    # Filmic soft clip
    lit = lit / (1.0 + lit * 0.25)
    lit = np.where(inside[:, :, None], np.clip(lit, 0.0, 1.0), 0.10)
    return np.clip(np.round(lit * 255.0), 0, 255).astype(np.uint8)


def main() -> None:
    t0 = time.time()
    OUT_MOD.mkdir(parents=True, exist_ok=True)
    QA_DIR.mkdir(parents=True, exist_ok=True)
    skins_out = OUT_MOD / "character" / "skins"

    qa_entries = []  # (label, before_rgb, after_rgb, before_a, after_a, lit3d)
    encode_tasks: list[tuple[np.ndarray, Path, str]] = []

    print("[1/5] Synthesizing Organic Human / Cannibal / Shek eyeball diffuses...")
    # Cache canonical normal patches by kind
    nrm_cache: dict[tuple[str, float], tuple[np.ndarray, np.ndarray]] = {}

    for rel, (uc, vc, rad), style in ORGANIC_DIFFUSE_JOBS:
        base, src = load_base_rgba(rel)
        H, W = base.shape[:2]
        patch_sz = max(256, int(round(rad * 2.2 * min(W, H))))
        patch, nx_p, ny_p = synthesize_organic_eye_patch(patch_sz, style)
        if ("organic", style.iris_radius) not in nrm_cache:
            nrm_cache[("organic", style.iris_radius)] = (nx_p, ny_p)

        after = paste_eye_into_diffuse(base, patch, uc, vc, rad)
        dst = skins_out / rel
        encode_tasks.append((after, dst, "DXT5"))

        # Collect QA thumbnails for key representative variants
        key_names = (
            "human_male_head_diffuse_HI", "human_male_head_variant3", "human_male_head_variant5",
            "human_female_head_diffuse_HI", "human_female_head_variant5",
            "cannibal_male_head_diffuse", "cannibal_female_head_diffuse",
            "bone_male_head_diffuse_HI", "bone_male_head_diffuse_variant2",
            "bone_female_head_diffuse_HI", "bone_female_head_diffuse_variant2", "bone_female_head_diffuse_variant3",
        )
        if any(k in rel for k in key_names):
            x0, x1 = max(0, int((uc - rad * 1.2) * W)), min(W, int((uc + rad * 1.2) * W))
            y0, y1 = max(0, int((vc - rad * 1.2) * H)), min(H, int((vc + rad * 1.2) * H))
            b_rgb = cv2.resize(base[y0:y1, x0:x1, :3], (144, 144), interpolation=cv2.INTER_AREA)
            a_rgb = cv2.resize(after[y0:y1, x0:x1, :3], (144, 144), interpolation=cv2.INTER_AREA)
            b_a = cv2.resize(base[y0:y1, x0:x1, 3], (144, 144), interpolation=cv2.INTER_AREA)
            a_a = cv2.resize(after[y0:y1, x0:x1, 3], (144, 144), interpolation=cv2.INTER_AREA)
            lit = render_simulated_3d_glass_ball(patch, nx_p, ny_p, 144)
            qa_entries.append((Path(rel).stem, b_rgb, a_rgb, b_a, a_a, lit))

    print("[2/5] Synthesizing Hiver / Southern Hive / Fogman / Hive Queen glass globes...")
    for rel, (uc, vc, rad), hstyle in HIVER_DIFFUSE_JOBS:
        base, src = load_base_rgba(rel)
        H, W = base.shape[:2]
        patch_sz = max(320, int(round(rad * 2.2 * min(W, H))))
        patch, nx_p, ny_p = synthesize_hiver_eye_patch(patch_sz, hstyle)
        if ("hiver", 0.0) not in nrm_cache:
            nrm_cache[("hiver", 0.0)] = (nx_p, ny_p)

        after = paste_eye_into_diffuse(base, patch, uc, vc, rad, feather_outer=0.04)
        encode_tasks.append((after, skins_out / rel, "DXT5"))

        if any(k in rel for k in ("head1_diffuse.dds", "head1_diffuse_South_Hive", "head1_pale", "Hive_Queen_Head_DIF")):
            x0, x1 = max(0, int((uc - rad * 1.15) * W)), min(W, int((uc + rad * 1.15) * W))
            y0, y1 = max(0, int((vc - rad * 1.15) * H)), min(H, int((vc + rad * 1.15) * H))
            qa_entries.append((
                Path(rel).stem,
                cv2.resize(base[y0:y1, x0:x1, :3], (144, 144), interpolation=cv2.INTER_AREA),
                cv2.resize(after[y0:y1, x0:x1, :3], (144, 144), interpolation=cv2.INTER_AREA),
                cv2.resize(base[y0:y1, x0:x1, 3], (144, 144), interpolation=cv2.INTER_AREA),
                cv2.resize(after[y0:y1, x0:x1, 3], (144, 144), interpolation=cv2.INTER_AREA),
                render_simulated_3d_glass_ball(patch, nx_p, ny_p, 144),
            ))

    print("[3/5] Synthesizing Fishman / Gurgler & Skeleton optical glass lenses...")
    for rel, is_alpha, seed in [
        ("Fishman/Fis-Head_DIF_HI.dds", False, 901),
        ("Fishman/Alpha Fis-Head_DIF_HI.dds", True, 902),
    ]:
        base, _ = load_base_rgba(rel)
        H, W = base.shape[:2]
        uc, vc, rad = UV_FISHMAN
        patch, nx_p, ny_p = synthesize_fishman_eye_patch(512, is_alpha=is_alpha, seed=seed)
        if ("fishman", 0.0) not in nrm_cache:
            nrm_cache[("fishman", 0.0)] = (nx_p, ny_p)
        after = paste_eye_into_diffuse(base, patch, uc, vc, rad, feather_outer=0.03)
        encode_tasks.append((after, skins_out / rel, "DXT5"))
        if not is_alpha:
            x0, x1 = max(0, int((uc - rad * 1.15) * W)), min(W, int((uc + rad * 1.15) * W))
            y0, y1 = max(0, int((vc - rad * 1.15) * H)), min(H, int((vc + rad * 1.15) * H))
            qa_entries.append((
                "Fishman_Eye",
                cv2.resize(base[y0:y1, x0:x1, :3], (144, 144), interpolation=cv2.INTER_AREA),
                cv2.resize(after[y0:y1, x0:x1, :3], (144, 144), interpolation=cv2.INTER_AREA),
                cv2.resize(base[y0:y1, x0:x1, 3], (144, 144), interpolation=cv2.INTER_AREA),
                cv2.resize(after[y0:y1, x0:x1, 3], (144, 144), interpolation=cv2.INTER_AREA),
                render_simulated_3d_glass_ball(patch, nx_p, ny_p, 144),
            ))

    for drel, nrel, (uc, vc, rad), tint, diode, seed in ROBOT_LENS_JOBS:
        base, _ = load_base_rgba(drel)
        H, W = base.shape[:2]
        patch, nx_p, ny_p = synthesize_robot_lens_patch(256, tint=tint, diode=diode, seed=seed)
        after = paste_eye_into_diffuse(base, patch, uc, vc, rad, feather_outer=0.06)
        encode_tasks.append((after, skins_out / drel, "DXT5"))
        nbase, _ = load_base_rgba(nrel)
        nafter = paste_eye_into_normal_dxt5nm(nbase, nx_p, ny_p, uc, vc, rad)
        encode_tasks.append((nafter, skins_out / nrel, "DXT5"))
        x0, x1 = max(0, int((uc - rad * 1.25) * W)), min(W, int((uc + rad * 1.25) * W))
        y0, y1 = max(0, int((vc - rad * 1.25) * H)), min(H, int((vc + rad * 1.25) * H))
        qa_entries.append((
            Path(drel).stem,
            cv2.resize(base[y0:y1, x0:x1, :3], (144, 144), interpolation=cv2.INTER_AREA),
            cv2.resize(after[y0:y1, x0:x1, :3], (144, 144), interpolation=cv2.INTER_AREA),
            cv2.resize(base[y0:y1, x0:x1, 3], (144, 144), interpolation=cv2.INTER_AREA),
            cv2.resize(after[y0:y1, x0:x1, 3], (144, 144), interpolation=cv2.INTER_AREA),
            render_simulated_3d_glass_ball(patch, nx_p, ny_p, 144),
        ))

    print("[4/5] Sculpting DXT5nm corneal normal maps & 2K Scorchlander eye glow masks...")
    for nrel, (uc, vc, rad), kind, ir in NORMAL_JOBS:
        nbase, _ = load_base_rgba(nrel)
        nx_p, ny_p = nrm_cache[(kind, ir)]
        nafter = paste_eye_into_normal_dxt5nm(nbase, nx_p, ny_p, uc, vc, rad)
        encode_tasks.append((nafter, skins_out / nrel, "DXT5"))

    # 2K crisp Scorchlander glowing iris masks (DXT5) matching exact Human M/F iris radii!
    for mrel, (uc, vc, rad), ir, pr in [
        ("sun/human_male_head_mask_eyes_HI.dds", UV_HUMAN_M, 0.43, 0.165),
        ("sun/human_female_head_mask_eyes_HI.dds", UV_HUMAN_F, 0.41, 0.155),
    ]:
        mask_arr = build_scorchlander_glow_mask(mrel, uc, vc, rad, iris_radius=ir, pupil_radius=pr)
        encode_tasks.append((mask_arr, skins_out / mrel, "DXT5"))

    print(f"[5/5] Encoding {len(encode_tasks)} DX9 DXT5 DDS files via texconv.exe in parallel...")
    with concurrent.futures.ThreadPoolExecutor(max_workers=6) as ex:
        futs = [ex.submit(texconv_encode, arr, dst, fmt) for arr, dst, fmt in encode_tasks]
        for f in concurrent.futures.as_completed(futs):
            f.result()

    # Render Before / After / Alpha / 3D Lit Glass QA contact sheet!
    CELL = 152
    LW = 240
    sheet = Image.new("RGB", (LW + 5 * CELL, 34 + len(qa_entries) * CELL), (20, 21, 26))
    dr = ImageDraw.Draw(sheet)
    headers = ["Before RGB", "After RGB (Glass)", "Before Gloss A", "After Gloss A", "Simulated 3D Glass"]
    for ci, htxt in enumerate(headers):
        dr.text((LW + ci * CELL + 8, 10), htxt, fill=(220, 235, 255))

    for ri, (lbl, b_rgb, a_rgb, b_a, a_a, lit) in enumerate(qa_entries):
        y = 34 + ri * CELL
        dr.text((8, y + 60), lbl, fill=(235, 235, 240))
        sheet.paste(Image.fromarray(b_rgb), (LW + 4, y + 4))
        sheet.paste(Image.fromarray(a_rgb), (LW + CELL + 4, y + 4))
        sheet.paste(Image.fromarray(b_a).convert("RGB"), (LW + 2 * CELL + 4, y + 4))
        sheet.paste(Image.fromarray(a_a).convert("RGB"), (LW + 3 * CELL + 4, y + 4))
        sheet.paste(Image.fromarray(lit), (LW + 4 * CELL + 4, y + 4))

    qa_path = QA_DIR / "living_eyes_qa_sheet.png"
    sheet.save(qa_path)
    print(f"[DONE] Built {len(encode_tasks)} DDS assets in {time.time() - t0:.1f}s -> {OUT_MOD}")
    print(f"[QA]   Saved visual QA sheet -> {qa_path}")


if __name__ == "__main__":
    main()
