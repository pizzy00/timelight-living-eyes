# TimeLight Living Eyes [MeitouClient Only] (v0.4.11)

> **MeitouClient Only (Requires official stable MeitouClient 0.28.x through 0.43.3 (`>=0.28.0 <0.44.0`)):** [MeitouClient](https://github.com/VlcekM/MeitouClient) is the open-source Kenshi engine. This is a C# code and Vulkan shader mod and does NOT work in stock Kenshi or RE_Kenshi.
>
> **Showcase Note:** The sharper face skin detail visible in the comparison screenshots and video comes from the **TimeLight Hi-Res Characters** texture mod. This mod focuses on the eyeballs, glass-cornea shader, 3D eye movement, and blinking, and works cleanly on both vanilla textures and hi-res character texture packs.

## Changes in v0.4.11

- Updated `gameVersion` compatibility range to `>=0.28.0 <0.44.0` for official stable **MeitouClient 0.43.3** (smoke-tested with 0 failed hooks).
- Ships as a lightweight code patch zip to extract over `KlsLivingEyes-v0.4.9.zip` or Steam Workshop `3853873201` without re-downloading 259 MB of head textures.

## Changes in v0.4.10

- Updated `gameVersion` compatibility range to `>=0.28.0 <0.39.0` for official stable **MeitouClient 0.38.0**.
- Ships as a lightweight 76.8 KB code patch (`TimeLight_LivingEyes_CodePatch_v0.4.10_0380.zip`) to extract over `KlsLivingEyes-v0.4.9.zip` or Steam Workshop `3853873201` without re-downloading 259 MB of head textures.

## Changes in v0.4.9

- Custom races with identically named body meshes now use their own eye positions.
- Characters close their eyes when picked up while paused. Invalid face-slider offsets fall back to the original eye position.
- Eye fitting uses less temporary memory. The renderer reuses eye and lid rotations across the current and previous frames.

![TimeLight Living Eyes Before and After Swipe](docs/media/swipe.gif)

![TimeLight Living Eyes Side by Side](docs/media/side_by_side.png)

Bring every character in Kenshi to life with exact-size photorealistic glass-cornea eyeballs across **all Kenshi races** (51 DX9 DXT5 DDS assets), real-time 3D eyeball saccades, binocular vergence, independent Left/Right concentric curved-eyelid blinking, game-speed-aware wall-clock timing, accurate unconscious/carried/sleeping eye closure, optional wasteland eye quirks, `KlsLipSync` performance bridging, an optical glass-cornea PBR shader, and a local 3D WebGL Preview GUI.

Pairs cleanly with the optional standalone **[TimeLight Eyelashes](https://github.com/pizzy00/timelight-eyelashes)** add-on.

## What It Overhauls

### 1. Faithful Exact-Size Glass Eyeball Assets (51 DX9 DXT5 DDS Files)
Modifies strictly the eyeball UV dome islands without altering face proportions, matching original Kenshi iris and pupil diameters pixel-for-pixel:
- **Humans (Greenlander & Scorchlander, Male & Female, variants 1 to 6):** Removes baked-on painted eyelid rings from the eyeball dome so 3D rotation reveals real anatomical sclera. Adds photorealistic glass-marble iris stroma, dark feathered limbal rings, wavy collarettes, subtle scleral micro-veins, sculpted `DXT5nm` convex corneal dome normal maps, full wet corneal gloss alpha, and upscaled 2K Scorchlander fibrous radial eye-glow masks.
- **Cannibals (Male & Female, variants 1 & 2):** Bloodshot sun-weathered wild eyes with glossy corneal alpha.
- **Shek (Male & Female, variants 1 to 3):** Faithful fierce sapphire, glacial teal, and obsidian-indigo irises, sculpted corneal normal maps, and a complete fix for the vanilla Shek Female hollow-donut alpha bug.
- **Hivers (Worker/Beep, Prince, Soldier Hammerhead, Western, Southern, Fogman/Pale, and Hive Queen):** Luminous wet glass insectoid orbs with subtle micro-iridescence, sculpted dome normals, and full glass gloss.
- **Fishmen / Gurglers (Standard & Alpha):** Iridescent metallic-gold tapetum glass fish eyes with deep abyssal pupils and bulbous glass dome normals.
- **Skeletons / Robots (Screamer V1 & MkII V2):** Multi-coated anti-reflective optical glass camera lenses with recessed aperture blades, subtle sensor diode cores, curved lens normals, and crisp glass gloss.

### 2. Real-Time 3D Gaze, Blinking, Speed Scaling & Glass Shader
- **Automatic 3D Eyeball & Independent L/R Eyelid Rigging:** Fits exact mathematical sphere centers on all 9 organic Kenshi race meshes, fits exact morphed eyeball centers from Kenshi face sliders (`AddMorph`), and rigs eyeballs + independent Left/Right upper and lower eyelid rings onto 5 conflict-free Bank-1 virtual slots (`bc + 22`, `bc + 19`, `bc + 6`, `bc + 27`, `bc + 11`).
- **Game-Speed-Aware Wall-Clock Timing:** Pauses smoothly at `0x` and caps effective eye/blink cadence to wall-clock time at `2x/3x/5x` fast-forward so characters never blink frantically or dart wildly during sped-up gameplay.
- **Natural 3D Gaze & `KlsLipSync` Bridge:** Fast ballistic saccades (~60 ms), binocular vergence on close faces, vestibulo-ocular reflex (VOR) stabilization, micro-saccades, automatic eye contact with nearby characters and close-up cameras, and live conversational gaze/emotion/blink syncing with `KlsLipSync`.
- **Natural Concentric Eyelid Blinking & Accurate Eye Closure:** Automatically closes eyes for unconscious, coma, dead, playing-dead, knocked-down, sleeping-in-bed, and shoulder-carried characters, while keeping conscious limbless/crawling characters' eyes open.
- **Optional Wasteland Eye Conditions & Quirks:** Clean, anatomically aligned eyes by default; optional support for `high`, `bloodshot`, `lazy_l`, `lazy_r`, `wander`, `crossed`, `walleyed`, `concussed`, `drunk`, `ptosis_l`, `ptosis_r`, `twitch`, and `maniac` via `eyes quirks on`, `eyes quirk <who> <type>`, or `livingeyes_config.json`.
- **Optical Glass-Cornea PBR Shader (`CharacterShaders.FragmentBody`):** Adds IOR ~1.385 Fresnel sky/horizon reflection, dual-lobe wet corneal catchlights, opposite-side refractive iris caustic bounce, upper-lid orbital socket shadow, Scorchlander glowing amber iris emission, and Skeleton camera-lens glint across World, Forward, Studio, and 3D Portraits.
- **Zero Conflicts & Zero Save Footprint:** Composes cleanly with `TimeLight Eyelashes`, `TimeLight Bounce`, `KlsLipSync`, `PZA.LEAF`, and `GearSway`, and writes nothing to save files.

## Installation
1. Download `KlsLivingEyes-v0.4.9.zip` from [Releases](https://github.com/pizzy00/timelight-living-eyes/releases) and extract the `KlsLivingEyes` folder into your Kenshi `mods/` directory.
2. Enable `KlsLivingEyes.mod` in the MeitouClient launcher (after `KlsHiResCharacters.mod` if installed).
3. Optional: copy `livingeyes_config.example.json` to `livingeyes_config.json` inside `mods/KlsLivingEyes/` to customize defaults.

## DevConsole Commands (`eyes`)
- `eyes status` : Print live JSON telemetry (rigged meshes, vertex counts, microsecond cost, active settings).
- `eyes on` / `eyes off` : Toggle real-time eye gaze and blinking live (restores exact vanilla rest pose when off).
- `eyes preset <subtle|realistic|expressive>` : Switch gaze and blink feel live.
- `eyes gaze <0..2.5>` : Scale 3D eye rotation range.
- `eyes blink <0..2.0>` : Scale eyelid blink amplitude.
- `eyes quirk <who|all> <normal|high|bloodshot|lazy_l|lazy_r|wander|crossed|walleyed|concussed|drunk|ptosis_l|ptosis_r|twitch|maniac> [intensity]` : Assign an eye condition to a specific character or everyone.
- `eyes quirks <on|off>` : Toggle automatic rare wasteland eye quirks on newly tracked characters.
- `eyes cross <-24..28>` : Global cross-eyed (+) or wall-eyed (-) degree offset.
- `eyes lazy <-28..28>` : Global left (+) or right (-) lazy eye drift offset.
- `eyes droop <-0.25..0.72>` : Global upper eyelid droop (+ heavy/stoned, - wide-eyed).
- `eyes ragdoll <on|off>` : Toggle closing eyes when unconscious, dead, carried, or in bed.
- `eyes camera <on|off>` : Toggle brief natural glances toward close-up cameras.
- `eyes link <on|off>` : Toggle `KlsLipSync` performance bridge.
- `eyes test <blink|left|right|camera>` : Trigger live preview animations on all tracked characters.
- `eyes inspect [name]` : Print live yaw, pitch, blink, and quirk telemetry for tracked characters.

## Instant Kill Switch
Create an empty file named `off` inside `mods/KlsLivingEyes/` to disable all Harmony patches on launch while keeping the overhauled textures active.

## Beta / Work in Progress & AI Disclosure
- **Beta / WIP:** This mod is an active work in progress and there may be bugs. Please report any bugs, glitches, or compatibility issues in the official MeitouClient Modding Discord: https://discord.gg/uz6HxCxSWx
- **AI Disclosure:** Built with AI-assisted coding and tooling. Free and open source under GPL-3.0-or-later.
