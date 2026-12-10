"""deploy_living_eyes.py:
Installs KlsLivingEyes into local Steam Kenshi mods, and optionally stages or deploys live to hs6000.

Usage:
  python deploy_living_eyes.py                 # Local install only (G:\SteamLibrary\...\Kenshi\mods\KlsLivingEyes)
  python deploy_living_eyes.py --stage-hs6000  # Also copy files to hs6000 staging/mods (no mods.cfg edit, no restart)
  python deploy_living_eyes.py --live-hs6000   # Stage on hs6000, add KlsLivingEyes.mod to mods.cfg, and reload Meitou
"""

from __future__ import annotations

import argparse
import shutil
import subprocess
import tarfile
import time
from pathlib import Path

PROJ_DIR = Path(r"c:\Users\PatrickMcKee\Documents\Dev-Fun\kls-living-eyes")
OUT_MOD = PROJ_DIR / "out" / "KlsLivingEyes"
LOCAL_MOD_DST = Path(r"G:\SteamLibrary\steamapps\common\Kenshi\mods\KlsLivingEyes")
LOCAL_MODS_CFG = Path(r"G:\SteamLibrary\steamapps\common\Kenshi\data\mods.cfg")


def verify_staged_package() -> tuple[int, float]:
    required = ["KlsLivingEyes.mod", "Meitou.Tests.dll", "meitou.json", "livingeyes_config.example.json"]
    for req in required:
        p = OUT_MOD / req
        if not p.exists():
            raise FileNotFoundError(f"Missing required mod file: {p}")
    dds_files = list((OUT_MOD / "character" / "skins").rglob("*.dds"))
    if len(dds_files) < 40:
        raise RuntimeError(f"Expected >= 40 DDS textures in {OUT_MOD}, found {len(dds_files)}")
    total_mb = sum(f.stat().st_size for f in OUT_MOD.rglob("*") if f.is_file()) / (1024.0 * 1024.0)
    return len(dds_files), total_mb


def install_local(add_to_local_cfg: bool = True) -> None:
    dds_count, total_mb = verify_staged_package()
    if LOCAL_MOD_DST.exists():
        shutil.rmtree(LOCAL_MOD_DST)
    shutil.copytree(OUT_MOD, LOCAL_MOD_DST)
    print(f"[local] Installed KlsLivingEyes ({dds_count} DDS + Meitou.Tests.dll, {total_mb:.1f} MB) -> {LOCAL_MOD_DST}")

    if add_to_local_cfg and LOCAL_MODS_CFG.exists():
        lines = LOCAL_MODS_CFG.read_text(encoding="utf-8", errors="ignore").splitlines()
        if "KlsLivingEyes.mod" not in lines:
            lines.append("KlsLivingEyes.mod")
            LOCAL_MODS_CFG.write_text("\n".join(lines) + "\n", encoding="utf-8", newline="\n")
            print(f"[local] Added KlsLivingEyes.mod to {LOCAL_MODS_CFG}")
        else:
            print(f"[local] KlsLivingEyes.mod already listed in {LOCAL_MODS_CFG}")


def deploy_hs6000(live_restart: bool) -> None:
    dds_count, total_mb = verify_staged_package()
    tar_path = PROJ_DIR / "kls_living_eyes_bundle.tar"
    with tarfile.open(tar_path, "w") as tf:
        tf.add(OUT_MOD, arcname="KlsLivingEyes")
    size_mb = tar_path.stat().st_size / (1024.0 * 1024.0)
    print(f"[hs6000] Packed KlsLivingEyes ({dds_count} DDS, {size_mb:.1f} MB). Uploading to hs6000...")
    subprocess.run(["scp", str(tar_path), "hs6000:/tmp/kls_living_eyes_bundle.tar"], check=True)
    tar_path.unlink(missing_ok=True)

    wire_and_restart = ""
    if live_restart:
        wire_and_restart = r"""
cp -p "$H/meitou/mods.cfg" "$H/meitou/mods.cfg.bak-$(date +%m%d-%H%M)-livingeyes"
python3 -c '
p = "/home/pizzy/meitou/mods.cfg"
lines = open(p).read().splitlines()
if "KlsLivingEyes.mod" not in lines:
    lines.append("KlsLivingEyes.mod")
    open(p, "w").write("\n".join(lines) + "\n")
'
STAMP=$(date +%m%d-%H%M%S)
echo "Triggering clean live reload via meitou/restart.sh..."
systemd-run --user --scope --quiet --unit "kls-game-start-$STAMP" bash "$H/meitou/restart.sh"
sleep 4
B=$(ls -1dt "$H"/meitou/*/Meitou-* 2>/dev/null | head -n 1)
grep -a "kls-living-eyes" "$B/log.txt" | tail -n 10 || true
"""

    remote_sh = (
        r"""
set -e
H=/home/pizzy
D=$H/meitou/hires_textures
K=$H/.local/share/Steam/steamapps/common/Kenshi
R=/dev/shm/kenshi_ram

rm -rf "$D/KlsLivingEyes"
tar -xf /tmp/kls_living_eyes_bundle.tar -C "$D"
rm -f /tmp/kls_living_eyes_bundle.tar

mkdir -p "$K/mods/KlsLivingEyes"
rsync -a --delete "$D/KlsLivingEyes/" "$K/mods/KlsLivingEyes/"
if [ -d "$R/mods" ]; then
  mkdir -p "$R/mods/KlsLivingEyes"
  rsync -a --delete "$D/KlsLivingEyes/" "$R/mods/KlsLivingEyes/"
fi
echo "Staged KlsLivingEyes on hs6000 OK ($(find "$K/mods/KlsLivingEyes" -name '*.dds' | wc -l) DDS + DLL)"
"""
        + wire_and_restart
    )

    sh_local = PROJ_DIR / "_deploy_living_eyes.sh"
    sh_local.write_text(remote_sh.strip() + "\n", encoding="utf-8", newline="\n")
    try:
        subprocess.run(["scp", str(sh_local), "hs6000:/tmp/deploy_living_eyes.sh"], check=True)
        res = subprocess.run(
            ["ssh", "hs6000", "bash /tmp/deploy_living_eyes.sh && rm -f /tmp/deploy_living_eyes.sh"],
            capture_output=True,
            text=True,
        )
        print(res.stdout)
        if res.stderr:
            print(res.stderr)
        if res.returncode != 0:
            raise RuntimeError(f"hs6000 deploy failed with rc={res.returncode}")
    finally:
        sh_local.unlink(missing_ok=True)


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--stage-hs6000", action="store_true", help="Copy KlsLivingEyes to hs6000 without restarting Meitou")
    ap.add_argument("--live-hs6000", action="store_true", help="Deploy to hs6000, add to mods.cfg, and reload Meitou")
    ap.add_argument("--no-local-cfg", action="store_true", help="Skip editing local data/mods.cfg")
    args = ap.parse_args()

    t0 = time.time()
    install_local(add_to_local_cfg=not args.no_local_cfg)
    if args.live_hs6000:
        deploy_hs6000(live_restart=True)
    elif args.stage_hs6000:
        deploy_hs6000(live_restart=False)
    print(f"[done] Finished in {time.time() - t0:.1f}s")


if __name__ == "__main__":
    main()
