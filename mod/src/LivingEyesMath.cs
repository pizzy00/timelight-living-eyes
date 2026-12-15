// KLS Living Eyes 0.2.0: Pure engine-independent math for:
//   1. Automatic position-welded topological detection & Bank-1 virtual-bone rigging of detached 3D
//      eyeball domes and INDEPENDENT Left/Right concentric upper/lower eyelid skin rings across ALL
//      Kenshi organic races (Humans M/F, Scorchlanders, Cannibals, Shek M/F, Hivers, Fishmen).
//   2. Biomechanical 3D saccadic eye gaze, smooth pursuit, binocular vergence, VOR, and micro-saccades.
//   3. Natural asymmetric eyelid blinking, double-blinks, saccade-coupled blinks, and lid-follows-gaze.
//   4. Authentic wasteland eye conditions & quirks: lazy eye (left/right/wandering), cross-eyed,
//      wall-eyed, concussed vertical skew, high/stoned heavy lids & dreamy saccades, drunk grog sway,
//      one-eye ptosis droop, nervous eyelid twitch, and tweaked wide-eyed maniac!
using System;
using System.Collections.Generic;
using System.Numerics;

namespace KlsLivingEyes
{
    public enum EyeRaceKind : byte
    {
        None = 0,
        Humanoid = 1,       // Human M/F, Scorchlander, Cannibal, Shek M/F
        HiverWorker = 2,    // Hiver Worker / Beep / Fogman / Hive Queen
        HiverPrince = 3,    // Hiver Prince (wider lateral-angled globes)
        HiverSoldier = 4,   // Hiver Soldier Hammerhead (stalk globes at x ~ +-1.64)
        Fishman = 5,        // Gurgler / Fishman (large bulbous aquatic eyes)
    }

    public enum EyeQuirkKind : byte
    {
        Normal = 0,
        High = 1,           // Stoned/hashish heavy half-mast lids, slow dreamy saccades, slow blinks, slight drift
        Bloodshot = 2,      // Intense wide/weary bloodshot stare
        LazyLeft = 3,       // Exotropia: left eye drifts lazily outward
        LazyRight = 4,      // Exotropia: right eye drifts lazily outward
        WanderLazy = 5,     // Intermittent wandering lazy eye (aligns briefly, then drifts out!)
        CrossEyed = 6,      // Esotropia: both eyes turn inward toward nose bridge
        WallEyed = 7,       // Bilateral exotropia: both eyes diverge outward
        Concussed = 8,      // Vertical skew + cross wobble + ptosis (took a Falling Sun to the skull!)
        Drunk = 9,          // Grog-soaked woozy sway, double-vision vergence wobble, heavy asymmetric lids
        PtosisLeft = 10,    // Droopy left upper eyelid (veteran scar / Forest Whitaker eye)
        PtosisRight = 11,   // Droopy right upper eyelid
        Twitch = 12,        // Periodic 22 Hz nervous blepharospasm eyelid flutter
        Maniac = 13,        // Wide-eyed peeled lids, frantic rapid darting saccades, rare blinks, twitch
    }

    public struct EyeQuirkParams
    {
        public EyeQuirkKind Kind;
        public float CrossDeg;      // + crossed inward, - wall-eyed outward
        public float LazyDeg;       // + left eye outward drift, - right eye outward drift
        public float SkewDeg;       // opposing vertical pitch skew (concussed)
        public float DroopBoth;     // + heavy stoned lids, - wide-eyed maniac lift
        public float PtosisLR;      // + left lid droop, - right lid droop
        public bool WanderLazy;
        public bool Twitch;
        public bool Drunk;
        public bool High;
        public bool Maniac;
    }

    public struct EyeVertexData
    {
        public Vector3 Position;
        public Vector3 Normal;
        public Vector2 Uv;
        public uint Bones;
        public Vector4 Weights;
        public uint MorphSlot;
    }

    public readonly record struct EyeDomeGeometry(
        Vector3 Center,
        Vector3 Forward,
        float Radius,
        int VertexCount);

    public sealed class EyeRigMetadata
    {
        public EyeRaceKind Kind;
        public EyeDomeGeometry LeftEye;   // +X side (character's anatomical left in Kenshi bind space)
        public EyeDomeGeometry RightEye;  // -X side (character's anatomical right)
        public int HeadBoneIndex;
        public int BoneCount;
        public int SlotEyeL;              // Bank 1 virtual slot: bc + 22 (HeadNub)
        public int SlotEyeR;              // Bank 1 virtual slot: bc + 19 (Prop1)
        public int SlotUpperLidL;         // Bank 1 virtual slot: bc + 6  (L Toe0Nub)
        public int SlotUpperLidR;         // Bank 1 virtual slot: bc + 27 (Prop2)
        public int SlotLowerLid;          // Bank 1 virtual slot: bc + 11 (R Toe0Nub)
        public int EyeballVerticesRigged;
        public int UpperLidVerticesRigged;
        public int LowerLidVerticesRigged;
        public float MaxYawRad;
        public float MaxPitchRad;
        public float UpperBlinkRad;
        public float LowerBlinkRad;
        public float BlinkZForward;
        public int[] LeftEyeMorphSlots = Array.Empty<int>();
        public int[] RightEyeMorphSlots = Array.Empty<int>();
        public (Vector3 Pos, int MorphSlot)[] LeftEyeVerts = Array.Empty<(Vector3, int)>();
        public (Vector3 Pos, int MorphSlot)[] RightEyeVerts = Array.Empty<(Vector3, int)>();
    }

    public readonly record struct EyePresetTuning(
        float GazeGain,
        float BlinkGain,
        float SaccadeOmega,
        float IdleScanIntervalMin,
        float IdleScanIntervalMax,
        float BlinkIntervalMin,
        float BlinkIntervalMax,
        float DoubleBlinkChance,
        float SaccadeBlinkChance,
        float LidFollowGazeGain,
        float MicroSaccadeDeg);

    public struct CharacterEyeController
    {
        public uint Seed;
        public float YawL, YawVelL;
        public float YawR, YawVelR;
        public float PitchL, PitchVelL;
        public float PitchR, PitchVelR;

        public float TargetYawL;
        public float TargetYawR;
        public float TargetPitchL;
        public float TargetPitchR;

        // Idle scanning saccade timer & offset
        public float NextScanIn;
        public float IdleYaw;
        public float IdlePitch;
        public float MicroPhase;

        // Blink state machine
        public float NextBlinkIn;
        public float BlinkTimer;      // >= 0 while a blink is in progress
        public float BlinkDuration;
        public float BlinkValue;      // 0 = open, 1 = fully closed
        public float BlinkLeft;       // final per-eye closure (includes ptosis/droop/twitch)
        public float BlinkRight;
        public float LowerLidBoost;   // FACS AU6/AU7 lower-lid raise (Duchenne smile / angry glare / disgust / wince)
        public bool DoubleBlinkPending;
        public float DoubleBlinkDelay;
        public float SaccadeBlinkCooldown;
        public float RagdollClose;

        // Quirk dynamics
        public EyeQuirkParams Quirk;
        public float WanderPhase;
        public float DrunkPhase;
        public float TwitchTimer;
        public float NextTwitchIn;

        // Previous head forward for VOR stabilization
        public Vector3 PrevHeadFwd;
        public bool HasPrevHead;
        public float LastTargetYaw;

        public bool Initialized;
    }

    public static class LivingEyesMath
    {
        // Five 100%-conflict-free Bank 1 virtual slots (zero overlap with GearSway backpacks, KlsBodyPhysics
        // glutes/pecs [1,2,7,12,13,14], or KlsHairPhysics hair [20,21,14]!):
        // All 5 exist at identical indices < 28 on female_skeleton (28), male_skeleton (30), and Hive_Queen (30):
        public const int RawSlotUpperLidL = 6;   // Bip01 L Toe0Nub (end-effector nub, 0 mesh vertices!)
        public const int RawSlotLowerLid = 11;   // Bip01 R Toe0Nub (end-effector nub, 0 mesh vertices!)
        public const int RawSlotEyeR = 19;       // Bip01 Prop1 (weapon prop, 0 body vertices!)
        public const int RawSlotEyeL = 22;       // Bip01 HeadNub (head top nub, 0 mesh vertices!)
        public const int RawSlotUpperLidR = 27;  // Bip01 Prop2 (weapon prop, 0 body vertices!)
        public const int DefaultHeadBone = 21;   // Bip01 Head
        public const int MaxSupportedRigBones = 124; // 2 * 124 = 248 <= 255

        public static EyePresetTuning GetPreset(string name) => (name ?? "realistic").Trim().ToLowerInvariant() switch
        {
            "subtle" => new EyePresetTuning(
                GazeGain: 0.72f, BlinkGain: 0.90f, SaccadeOmega: 34f,
                IdleScanIntervalMin: 2.2f, IdleScanIntervalMax: 5.2f,
                BlinkIntervalMin: 3.4f, BlinkIntervalMax: 7.4f,
                DoubleBlinkChance: 0.08f, SaccadeBlinkChance: 0.24f,
                LidFollowGazeGain: 0.24f, MicroSaccadeDeg: 0.25f),
            "expressive" => new EyePresetTuning(
                GazeGain: 1.25f, BlinkGain: 1.08f, SaccadeOmega: 46f,
                IdleScanIntervalMin: 1.1f, IdleScanIntervalMax: 3.1f,
                BlinkIntervalMin: 2.3f, BlinkIntervalMax: 5.4f,
                DoubleBlinkChance: 0.16f, SaccadeBlinkChance: 0.42f,
                LidFollowGazeGain: 0.36f, MicroSaccadeDeg: 0.55f),
            _ => new EyePresetTuning(
                GazeGain: 1.00f, BlinkGain: 1.00f, SaccadeOmega: 42f,
                IdleScanIntervalMin: 1.4f, IdleScanIntervalMax: 3.9f,
                BlinkIntervalMin: 2.7f, BlinkIntervalMax: 6.4f,
                DoubleBlinkChance: 0.12f, SaccadeBlinkChance: 0.34f,
                LidFollowGazeGain: 0.30f, MicroSaccadeDeg: 0.40f),
        };

        public static EyeQuirkParams BuildQuirkParams(EyeQuirkKind kind, float intensity = 1.0f)
        {
            float s = Math.Clamp(intensity, 0.2f, 1.5f);
            return kind switch
            {
                EyeQuirkKind.High => new EyeQuirkParams { Kind = kind, High = true, DroopBoth = 0.44f * s, LazyDeg = 4.5f * s },
                EyeQuirkKind.Bloodshot => new EyeQuirkParams { Kind = kind, DroopBoth = -0.08f * s },
                EyeQuirkKind.LazyLeft => new EyeQuirkParams { Kind = kind, LazyDeg = 17.5f * s, SkewDeg = 3.0f * s, PtosisLR = 0.15f * s },
                EyeQuirkKind.LazyRight => new EyeQuirkParams { Kind = kind, LazyDeg = -17.5f * s, SkewDeg = -3.0f * s, PtosisLR = -0.15f * s },
                EyeQuirkKind.WanderLazy => new EyeQuirkParams { Kind = kind, WanderLazy = true, PtosisLR = 0.12f * s },
                EyeQuirkKind.CrossEyed => new EyeQuirkParams { Kind = kind, CrossDeg = 20.5f * s, SkewDeg = 1.5f * s },
                EyeQuirkKind.WallEyed => new EyeQuirkParams { Kind = kind, CrossDeg = -18.5f * s, DroopBoth = -0.06f * s },
                EyeQuirkKind.Concussed => new EyeQuirkParams { Kind = kind, CrossDeg = 11f * s, SkewDeg = 11f * s, PtosisLR = 0.32f * s, Drunk = true },
                EyeQuirkKind.Drunk => new EyeQuirkParams { Kind = kind, Drunk = true, DroopBoth = 0.32f * s, PtosisLR = 0.16f * s },
                EyeQuirkKind.PtosisLeft => new EyeQuirkParams { Kind = kind, PtosisLR = 0.50f * s, LazyDeg = 5.5f * s },
                EyeQuirkKind.PtosisRight => new EyeQuirkParams { Kind = kind, PtosisLR = -0.50f * s, LazyDeg = -5.5f * s },
                EyeQuirkKind.Twitch => new EyeQuirkParams { Kind = kind, Twitch = true },
                EyeQuirkKind.Maniac => new EyeQuirkParams { Kind = kind, Maniac = true, DroopBoth = -0.20f * s, Twitch = true },
                _ => new EyeQuirkParams { Kind = EyeQuirkKind.Normal },
            };
        }

        public static bool TryParseQuirkName(string raw, out EyeQuirkKind kind)
        {
            string k = (raw ?? "").Trim().ToLowerInvariant().Replace("-", "_");
            switch (k)
            {
                case "none": case "normal": case "clear": kind = EyeQuirkKind.Normal; return true;
                case "high": case "baked": case "stoned": case "hash": kind = EyeQuirkKind.High; return true;
                case "bloodshot": case "red": case "cannibal": kind = EyeQuirkKind.Bloodshot; return true;
                case "lazy": case "lazy_l": case "lazy_left": kind = EyeQuirkKind.LazyLeft; return true;
                case "lazy_r": case "lazy_right": kind = EyeQuirkKind.LazyRight; return true;
                case "wander": case "wandering": kind = EyeQuirkKind.WanderLazy; return true;
                case "crossed": case "cross": case "crosseyed": case "cross_eyed": kind = EyeQuirkKind.CrossEyed; return true;
                case "walleyed": case "wall": case "wall_eyed": case "googly": kind = EyeQuirkKind.WallEyed; return true;
                case "concussed": case "dazed": case "skew": case "skewed": kind = EyeQuirkKind.Concussed; return true;
                case "drunk": case "grog": case "tipsy": kind = EyeQuirkKind.Drunk; return true;
                case "ptosis": case "ptosis_l": case "droopy": case "droopy_l": kind = EyeQuirkKind.PtosisLeft; return true;
                case "ptosis_r": case "droopy_r": kind = EyeQuirkKind.PtosisRight; return true;
                case "twitch": case "twitchy": case "nervous": kind = EyeQuirkKind.Twitch; return true;
                case "maniac": case "tweaked": case "psycho": kind = EyeQuirkKind.Maniac; return true;
                default: kind = EyeQuirkKind.Normal; return false;
            }
        }

        /// <summary>
        /// Deterministically roll rare, tasteful natural wasteland eye quirks (~12% total population)
        /// so Kenshi towns & bandit squads have memorable character variety without everyone looking goofy.
        /// </summary>
        public static EyeQuirkParams RollNaturalWastelandQuirk(uint charSeed, bool enabled)
        {
            if (!enabled) return BuildQuirkParams(EyeQuirkKind.Normal);
            uint s = HashUint(charSeed ^ 0x517CC1B7u);
            float r = Rand01(ref s);
            float intensity = RandRange(ref s, 0.55f, 0.92f);
            if (r < 0.022f) return BuildQuirkParams(EyeQuirkKind.LazyLeft, intensity);
            if (r < 0.044f) return BuildQuirkParams(EyeQuirkKind.LazyRight, intensity);
            if (r < 0.062f) return BuildQuirkParams(EyeQuirkKind.WanderLazy, intensity);
            if (r < 0.076f) return BuildQuirkParams(EyeQuirkKind.CrossEyed, intensity * 0.72f);
            if (r < 0.088f) return BuildQuirkParams(EyeQuirkKind.WallEyed, intensity * 0.68f);
            if (r < 0.106f) return BuildQuirkParams(EyeQuirkKind.PtosisLeft, intensity * 0.78f);
            if (r < 0.124f) return BuildQuirkParams(EyeQuirkKind.PtosisRight, intensity * 0.78f);
            if (r < 0.144f) return BuildQuirkParams(EyeQuirkKind.Twitch, intensity);
            return BuildQuirkParams(EyeQuirkKind.Normal);
        }

        public static float Smoothstep(float e0, float e1, float x)
        {
            float d = e1 - e0;
            if (MathF.Abs(d) < 1e-6f) return x >= e1 ? 1f : 0f;
            float t = Math.Clamp((x - e0) / d, 0f, 1f);
            return t * t * (3f - 2f * t);
        }

        public static bool IsExcludedMeshPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string p = path.Replace('\\', '/').ToLowerInvariant();
            if (p.StartsWith("cache/meitou/", StringComparison.Ordinal) || p.Contains("/cache/meitou/")
                || p.Contains(".leafbody.") || p.Contains("/robot/") || p.Contains("robot_") || p.Contains("skeleton_mk")
                || p.Contains("/animal/") || p.Contains("/hair/") || p.Contains("haircut")
                || p.Contains("beard") || p.Contains("helmet") || p.Contains("armour") || p.Contains("armor")
                || p.Contains("clothing") || p.Contains("weapon") || p.Contains("stump")
                || p.Contains("limb") || p.Contains("left_arm") || p.Contains("right_arm")
                || p.Contains("left_leg") || p.Contains("right_leg") || p.Contains("backpack")
                || p.Contains("kls-oral") || p.Contains("brutality") || p.Contains("overlay"))
                return true;
            return false;
        }

        static uint HashUint(uint x)
        {
            x ^= x >> 16;
            x *= 0x7feb352du;
            x ^= x >> 15;
            x *= 0x846ca68bu;
            x ^= x >> 16;
            return x;
        }

        public static float Rand01(ref uint state)
        {
            state = HashUint(state + 0x9e3779b9u);
            return (state & 0x00FFFFFFu) / 16777216f;
        }

        public static float RandRange(ref uint state, float lo, float hi)
            => lo + (hi - lo) * Rand01(ref state);

        public static bool FitSphere(ReadOnlySpan<Vector3> pts, out Vector3 center, out float radius, out float meanResidual)
        {
            center = Vector3.Zero;
            radius = 0f;
            meanResidual = 999f;
            int n = pts.Length;
            if (n < 8) return false;

            Vector3 mean = Vector3.Zero;
            for (int i = 0; i < n; i++) mean += pts[i];
            mean /= n;

            // A fixed 4 x 5 augmented matrix, reused for every vertex of this dome.
            Span<double> a = stackalloc double[20];
            a.Clear();
            Span<double> row = stackalloc double[4];
            row[3] = 1.0;
            for (int i = 0; i < n; i++)
            {
                Vector3 q = pts[i] - mean;
                double x = 2.0 * q.X, y = 2.0 * q.Y, z = 2.0 * q.Z, rhs = q.X * q.X + q.Y * q.Y + q.Z * q.Z;
                row[0] = x; row[1] = y; row[2] = z;
                for (int r = 0; r < 4; r++)
                {
                    for (int c = 0; c < 4; c++) a[r * 5 + c] += row[r] * row[c];
                    a[r * 5 + 4] += row[r] * rhs;
                }
            }

            for (int col = 0; col < 4; col++)
            {
                int piv = col;
                double best = Math.Abs(a[col * 5 + col]);
                for (int r = col + 1; r < 4; r++)
                {
                    double v = Math.Abs(a[r * 5 + col]);
                    if (v > best) { best = v; piv = r; }
                }
                if (best < 1e-10) return false;
                if (piv != col)
                {
                    for (int c = col; c < 5; c++) (a[col * 5 + c], a[piv * 5 + c]) = (a[piv * 5 + c], a[col * 5 + c]);
                }
                double inv = 1.0 / a[col * 5 + col];
                for (int c = col; c < 5; c++) a[col * 5 + c] *= inv;
                for (int r = 0; r < 4; r++)
                {
                    if (r == col) continue;
                    double f = a[r * 5 + col];
                    for (int c = col; c < 5; c++) a[r * 5 + c] -= f * a[col * 5 + c];
                }
            }

            double cx = a[4], cy = a[9], cz = a[14], d = a[19];
            double r2 = d + cx * cx + cy * cy + cz * cz;
            if (!double.IsFinite(r2) || r2 <= 1e-6) return false;

            center = mean + new Vector3((float)cx, (float)cy, (float)cz);
            radius = (float)Math.Sqrt(r2);
            double errSum = 0.0;
            for (int i = 0; i < n; i++)
                errSum += Math.Abs((pts[i] - center).Length() - radius);
            meanResidual = (float)(errSum / n);
            return float.IsFinite(radius) && float.IsFinite(meanResidual);
        }

        static (int Bone, float Weight) DominantBone(uint packedBones, Vector4 w)
        {
            int bestB = (int)(packedBones & 0xFFu);
            float bestW = w.X;
            if (w.Y > bestW) { bestW = w.Y; bestB = (int)((packedBones >> 8) & 0xFFu); }
            if (w.Z > bestW) { bestW = w.Z; bestB = (int)((packedBones >> 16) & 0xFFu); }
            if (w.W > bestW) { bestW = w.W; bestB = (int)((packedBones >> 24) & 0xFFu); }
            return (bestB, bestW);
        }

        static float BoneWeightOf(uint packedBones, Vector4 w, int targetBone)
        {
            float sum = 0f;
            if (((int)(packedBones & 0xFFu)) == targetBone) sum += w.X;
            if (((int)((packedBones >> 8) & 0xFFu)) == targetBone) sum += w.Y;
            if (((int)((packedBones >> 16) & 0xFFu)) == targetBone) sum += w.Z;
            if (((int)((packedBones >> 24) & 0xFFu)) == targetBone) sum += w.W;
            return sum;
        }

        static void BlendHeadVertexToSlot(ref EyeVertexData v, int headBone, int virtualSlot, float blend)
        {
            blend = Math.Clamp(blend, 0f, 1f);
            if (blend <= 1e-4f) return;

            int b0 = (int)(v.Bones & 0xFFu), b1 = (int)((v.Bones >> 8) & 0xFFu),
                b2 = (int)((v.Bones >> 16) & 0xFFu), b3 = (int)((v.Bones >> 24) & 0xFFu);
            float w0 = v.Weights.X, w1 = v.Weights.Y, w2 = v.Weights.Z, w3 = v.Weights.W;

            if (blend >= 0.999f)
            {
                v.Bones = (uint)(virtualSlot & 0xFF);
                v.Weights = new Vector4(1f, 0f, 0f, 0f);
                return;
            }

            Span<int> inB = stackalloc int[4] { b0, b1, b2, b3 };
            Span<float> inW = stackalloc float[4] { w0, w1, w2, w3 };
            Span<int> nb = stackalloc int[4];
            Span<float> nw = stackalloc float[4];
            int cnt = 0;
            float headW = 0f;

            for (int j = 0; j < 4; j++)
            {
                int b = inB[j];
                float w = inW[j];
                if (w <= 1e-5f) continue;
                if (b == headBone) { headW += w; continue; }
                bool merged = false;
                for (int k = 0; k < cnt; k++)
                {
                    if (nb[k] == b) { nw[k] += w; merged = true; break; }
                }
                if (!merged && cnt < 2) { nb[cnt] = b; nw[cnt] = w; cnt++; }
            }
            if (headW <= 0.1f) return;

            nb[cnt] = headBone; nw[cnt] = headW * (1f - blend); cnt++;
            nb[cnt] = virtualSlot; nw[cnt] = headW * blend; cnt++;

            float tot = 0f;
            for (int k = 0; k < cnt; k++) tot += nw[k];
            if (tot <= 1e-6f) return;
            for (int k = 0; k < cnt; k++) nw[k] /= tot;

            int r0 = cnt > 0 ? nb[0] : headBone;
            int r1 = cnt > 1 ? nb[1] : 0;
            int r2 = cnt > 2 ? nb[2] : 0;
            int r3 = cnt > 3 ? nb[3] : 0;
            v.Bones = (uint)((r0 & 0xFF) | ((r1 & 0xFF) << 8) | ((r2 & 0xFF) << 16) | ((r3 & 0xFF) << 24));
            v.Weights = new Vector4(
                cnt > 0 ? nw[0] : 1f,
                cnt > 1 ? nw[1] : 0f,
                cnt > 2 ? nw[2] : 0f,
                cnt > 3 ? nw[3] : 0f);
        }

        public static EyeRigMetadata AnalyzeAndRigBodyMesh(
            EyeVertexData[] verts,
            uint[] indices,
            int boneCount,
            string meshPath,
            bool dryRun = false)
        {
            if (verts == null || indices == null || verts.Length < 400 || indices.Length < 600)
                return null;
            if (boneCount < 28 || boneCount > MaxSupportedRigBones)
                return null;
            if (IsExcludedMeshPath(meshPath))
                return null;

            int vCount = verts.Length;

            float yMax = float.NegativeInfinity;
            for (int i = 0; i < vCount; i++)
                if (verts[i].Position.Y > yMax) yMax = verts[i].Position.Y;
            float yCut = yMax - 4.5f;

            var keyToWeld = new Dictionary<(int, int, int), int>(2048);
            var origToWeld = new int[vCount];
            Array.Fill(origToWeld, -1);
            var weldToOrig = new List<List<int>>(2048);

            for (int i = 0; i < vCount; i++)
            {
                if (verts[i].Uv.Y >= 0f || verts[i].Position.Y < yCut) continue;
                var p = verts[i].Position;
                var k = ((int)MathF.Round(p.X * 500f), (int)MathF.Round(p.Y * 500f), (int)MathF.Round(p.Z * 500f));
                if (!keyToWeld.TryGetValue(k, out int wid))
                {
                    wid = weldToOrig.Count;
                    keyToWeld[k] = wid;
                    weldToOrig.Add(new List<int>(6));
                }
                origToWeld[i] = wid;
                weldToOrig[wid].Add(i);
            }

            int nW = weldToOrig.Count;
            if (nW < 100) return null;

            var adj = new List<int>[nW];
            for (int i = 0; i < nW; i++) adj[i] = new List<int>(8);

            int triCount = indices.Length / 3;
            for (int t = 0; t < triCount; t++)
            {
                int ia = (int)indices[t * 3];
                int ib = (int)indices[t * 3 + 1];
                int ic = (int)indices[t * 3 + 2];
                if ((uint)ia >= (uint)vCount || (uint)ib >= (uint)vCount || (uint)ic >= (uint)vCount) continue;
                int wa = origToWeld[ia], wb = origToWeld[ib], wc = origToWeld[ic];
                if (wa < 0 || wb < 0 || wc < 0) continue;
                if (wa != wb) { adj[wa].Add(wb); adj[wb].Add(wa); }
                if (wb != wc) { adj[wb].Add(wc); adj[wc].Add(wb); }
                if (wc != wa) { adj[wc].Add(wa); adj[wa].Add(wc); }
            }

            var visited = new bool[nW];
            var queue = new Queue<int>(256);
            var candidates = new List<(Vector3 Center, Vector3 Forward, float Radius, float Resid, int WeldCount, List<int> OrigVerts, int HeadBone)>();

            for (int start = 0; start < nW; start++)
            {
                if (visited[start] || adj[start].Count == 0) continue;
                visited[start] = true;
                queue.Enqueue(start);
                var wList = new List<int>(64);
                while (queue.Count > 0)
                {
                    int u = queue.Dequeue();
                    wList.Add(u);
                    var nbrs = adj[u];
                    for (int k = 0; k < nbrs.Count; k++)
                    {
                        int v = nbrs[k];
                        if (!visited[v]) { visited[v] = true; queue.Enqueue(v); }
                    }
                }

                if (wList.Count < 24 || wList.Count > 220) continue;

                var pts = new Vector3[wList.Count];
                var origVerts = new List<int>(wList.Count * 5);
                Vector3 nSum = Vector3.Zero;
                float uMin = 1e9f, uMax = -1e9f, vMin = 1e9f, vMax = -1e9f;
                int headBoneVote = DefaultHeadBone;
                int voteCount = 0;

                for (int i = 0; i < wList.Count; i++)
                {
                    var ov = weldToOrig[wList[i]];
                    pts[i] = verts[ov[0]].Position;
                    for (int j = 0; j < ov.Count; j++)
                    {
                        int oi = ov[j];
                        origVerts.Add(oi);
                        nSum += verts[oi].Normal;
                        var uv = verts[oi].Uv;
                        if (uv.X < uMin) uMin = uv.X;
                        if (uv.X > uMax) uMax = uv.X;
                        if (uv.Y < vMin) vMin = uv.Y;
                        if (uv.Y > vMax) vMax = uv.Y;
                        var (db, dw) = DominantBone(verts[oi].Bones, verts[oi].Weights);
                        if (dw > 0.5f && db >= 18 && db < boneCount)
                        {
                            headBoneVote = db;
                            voteCount++;
                        }
                    }
                }

                float uSpan = uMax - uMin, vSpan = vMax - vMin;
                if (uSpan < 0.04f || vSpan < 0.04f) continue;
                if (MathF.Max(uSpan, vSpan) / MathF.Max(MathF.Min(uSpan, vSpan), 1e-4f) > 2.4f) continue;

                if (!FitSphere(pts, out var ctr, out float rad, out float resid)) continue;
                if (rad < 0.10f || rad > 0.42f || resid > 0.022f || ctr.Z < 0.35f) continue;

                Vector3 fwd = nSum.LengthSquared() > 1e-6f ? Vector3.Normalize(nSum) : Vector3.UnitZ;
                if (fwd.Z < 0.15f) continue;

                candidates.Add((ctr, fwd, rad, resid, wList.Count, origVerts, voteCount > 0 ? headBoneVote : DefaultHeadBone));
            }

            if (candidates.Count < 2) return null;

            int bestA = -1, bestB = -1;
            float bestScore = float.MaxValue;
            for (int i = 0; i < candidates.Count; i++)
            {
                for (int j = i + 1; j < candidates.Count; j++)
                {
                    var a = candidates[i];
                    var b = candidates[j];
                    float dy = MathF.Abs(a.Center.Y - b.Center.Y);
                    float dz = MathF.Abs(a.Center.Z - b.Center.Z);
                    float dr = MathF.Abs(a.Radius - b.Radius);
                    float midX = 0.5f * (a.Center.X + b.Center.X);
                    float sepX = MathF.Abs(a.Center.X - b.Center.X);
                    if (dy > 0.08f || dz > 0.08f || dr > 0.03f) continue;
                    if (MathF.Abs(midX + 0.045f) > 0.16f || sepX < 0.40f || sepX > 4.2f) continue;
                    if (Math.Abs(a.WeldCount - b.WeldCount) > 6) continue;

                    float score = dy * 20f + dz * 20f + dr * 30f + (a.Resid + b.Resid) * 100f + MathF.Abs(midX + 0.045f) * 5f;
                    if (score < bestScore) { bestScore = score; bestA = i; bestB = j; }
                }
            }

            if (bestA < 0) return null;

            var cA = candidates[bestA];
            var cB = candidates[bestB];
            var leftC = cA.Center.X > cB.Center.X ? cA : cB;
            var rightC = cA.Center.X > cB.Center.X ? cB : cA;

            float eyeSep = leftC.Center.X - rightC.Center.X;
            float avgRad = 0.5f * (leftC.Radius + rightC.Radius);
            float avgFwdZ = 0.5f * (leftC.Forward.Z + rightC.Forward.Z);

            EyeRaceKind kind;
            if (avgRad > 0.305f || (avgRad > 0.27f && leftC.WeldCount > 90)) kind = EyeRaceKind.Fishman;
            else if (eyeSep > 2.4f) kind = EyeRaceKind.HiverSoldier;
            else if (eyeSep > 0.78f && avgFwdZ < 0.65f) kind = EyeRaceKind.HiverPrince;
            else if (eyeSep > 0.78f) kind = EyeRaceKind.HiverWorker;
            else kind = EyeRaceKind.Humanoid;

            int headBone = leftC.HeadBone;
            if (headBone < 0 || headBone >= boneCount) headBone = Math.Min(DefaultHeadBone, boneCount - 1);

            int slotEyeL = boneCount + RawSlotEyeL;
            int slotEyeR = boneCount + RawSlotEyeR;
            int slotUpL = boneCount + RawSlotUpperLidL;
            int slotUpR = boneCount + RawSlotUpperLidR;
            int slotLow = boneCount + RawSlotLowerLid;

            var isEyeVert = new bool[vCount];
            for (int i = 0; i < leftC.OrigVerts.Count; i++) isEyeVert[leftC.OrigVerts[i]] = true;
            for (int i = 0; i < rightC.OrigVerts.Count; i++) isEyeVert[rightC.OrigVerts[i]] = true;

            if (!dryRun)
            {
                for (int i = 0; i < leftC.OrigVerts.Count; i++)
                    BlendHeadVertexToSlot(ref verts[leftC.OrigVerts[i]], headBone, slotEyeL, 1.0f);
                for (int i = 0; i < rightC.OrigVerts.Count; i++)
                    BlendHeadVertexToSlot(ref verts[rightC.OrigVerts[i]], headBone, slotEyeR, 1.0f);
            }

            // Rig strictly NON-eyeball upper eyelids onto INDEPENDENT Left/Right slots (enables ptosis & twitch!)
            int upperRigged = 0, lowerRigged = 0;
            bool isWideBug = kind == EyeRaceKind.HiverPrince || kind == EyeRaceKind.HiverSoldier;

            for (int i = 0; i < vCount; i++)
            {
                if (isEyeVert[i] || verts[i].Uv.Y >= 0f) continue;

                float hw = BoneWeightOf(verts[i].Bones, verts[i].Weights, headBone);
                if (hw < 0.55f) continue;

                Vector3 p = verts[i].Position;
                Vector3 dL = p - leftC.Center;
                Vector3 dR = p - rightC.Center;
                float distL2 = dL.LengthSquared();
                float distR2 = dR.LengthSquared();
                bool useL = distL2 < distR2;
                Vector3 d = useL ? dL : dR;
                Vector3 fwd = useL ? leftC.Forward : rightC.Forward;
                float rad = useL ? leftC.Radius : rightC.Radius;
                float dist = MathF.Sqrt(useL ? distL2 : distR2);

                if (dist < rad * 0.85f || dist > rad * (isWideBug ? 1.85f : 2.15f)) continue;

                float alongFwd = Vector3.Dot(d, fwd);
                if (alongFwd < rad * (isWideBug ? 0.10f : 0.22f)) continue;

                Vector3 sideAxis = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, fwd));
                float alongSide = MathF.Abs(Vector3.Dot(d, sideAxis));
                float alongUp = d.Y;

                float sideMask = 1f - Smoothstep(rad * 0.72f, rad * (isWideBug ? 1.25f : 1.48f), alongSide);
                if (sideMask <= 0.02f) continue;

                float radialMask = 1f - Smoothstep(rad * 1.15f, rad * (isWideBug ? 1.80f : 2.08f), dist);
                float fwdMask = Smoothstep(rad * 0.18f, rad * 0.58f, alongFwd);

                if (alongUp > 0.005f)
                {
                    float upBand = Smoothstep(0.005f, rad * 0.24f, alongUp)
                                 * (1f - Smoothstep(rad * 0.72f, rad * 1.38f, alongUp));
                    float wUp = Math.Clamp(upBand * sideMask * radialMask * fwdMask, 0f, 0.96f);
                    if (wUp > 0.025f)
                    {
                        if (!dryRun) BlendHeadVertexToSlot(ref verts[i], headBone, useL ? slotUpL : slotUpR, wUp);
                        upperRigged++;
                    }
                }
                else if (alongUp < -0.005f)
                {
                    float dn = -alongUp;
                    float lowBand = Smoothstep(0.005f, rad * 0.22f, dn)
                                  * (1f - Smoothstep(rad * 0.60f, rad * 1.15f, dn));
                    float wLow = Math.Clamp(lowBand * sideMask * radialMask * fwdMask * 0.78f, 0f, 0.78f);
                    if (wLow > 0.025f)
                    {
                        if (!dryRun) BlendHeadVertexToSlot(ref verts[i], headBone, slotLow, wLow);
                        lowerRigged++;
                    }
                }
            }

            (float maxYaw, float maxPitch, float upBlink, float lowBlink, float zClr) = kind switch
            {
                EyeRaceKind.Humanoid => (0.38f, 0.22f, 0.56f, 0.12f, 0.026f),
                EyeRaceKind.HiverWorker => (0.19f, 0.13f, 0.44f, 0.14f, 0.024f),
                EyeRaceKind.HiverPrince => (0.14f, 0.11f, 0.36f, 0.12f, 0.020f),
                EyeRaceKind.HiverSoldier => (0.13f, 0.11f, 0.34f, 0.12f, 0.020f),
                EyeRaceKind.Fishman => (0.20f, 0.14f, 0.46f, 0.14f, 0.032f),
                _ => (0.34f, 0.20f, 0.50f, 0.12f, 0.024f),
            };

            // Collect unique 1-based morph slot indices on Left & Right eyeballs so AddMorphPostfix
            // can compute each character's exact Kenshi face-slider morphed eye centers!
            int[] CollectMorphSlots(List<int> origVerts)
            {
                var set = new HashSet<int>();
                for (int i = 0; i < origVerts.Count; i++)
                {
                    uint sl = verts[origVerts[i]].MorphSlot;
                    if (sl > 0u && sl < 0x1000000u) set.Add((int)sl);
                }
                if (set.Count == 0) return Array.Empty<int>();
                var arr = new int[set.Count];
                set.CopyTo(arr);
                return arr;
            }
            int[] leftMorphSlots = CollectMorphSlots(leftC.OrigVerts);
            int[] rightMorphSlots = CollectMorphSlots(rightC.OrigVerts);

            (Vector3 Pos, int MorphSlot)[] CollectEyeVerts(List<int> origVerts)
            {
                // Deduplicate welded positions so FitSphere sees uniform dome vertex distribution
                var seen = new HashSet<(int, int, int)>(origVerts.Count);
                var list = new List<(Vector3, int)>(origVerts.Count);
                for (int i = 0; i < origVerts.Count; i++)
                {
                    var v = verts[origVerts[i]];
                    var key = ((int)MathF.Round(v.Position.X * 500f), (int)MathF.Round(v.Position.Y * 500f), (int)MathF.Round(v.Position.Z * 500f));
                    if (!seen.Add(key)) continue;
                    int sl = (v.MorphSlot > 0u && v.MorphSlot < 0x1000000u) ? (int)v.MorphSlot : 0;
                    list.Add((v.Position, sl));
                }
                return list.ToArray();
            }
            var leftEyeVerts = CollectEyeVerts(leftC.OrigVerts);
            var rightEyeVerts = CollectEyeVerts(rightC.OrigVerts);

            return new EyeRigMetadata
            {
                Kind = kind,
                LeftEye = new EyeDomeGeometry(leftC.Center, leftC.Forward, leftC.Radius, leftC.OrigVerts.Count),
                RightEye = new EyeDomeGeometry(rightC.Center, rightC.Forward, rightC.Radius, rightC.OrigVerts.Count),
                HeadBoneIndex = headBone,
                BoneCount = boneCount,
                SlotEyeL = slotEyeL,
                SlotEyeR = slotEyeR,
                SlotUpperLidL = slotUpL,
                SlotUpperLidR = slotUpR,
                SlotLowerLid = slotLow,
                EyeballVerticesRigged = leftC.OrigVerts.Count + rightC.OrigVerts.Count,
                UpperLidVerticesRigged = upperRigged,
                LowerLidVerticesRigged = lowerRigged,
                MaxYawRad = maxYaw,
                MaxPitchRad = maxPitch,
                UpperBlinkRad = upBlink,
                LowerBlinkRad = lowBlink,
                BlinkZForward = zClr,
                LeftEyeMorphSlots = leftMorphSlots,
                RightEyeMorphSlots = rightMorphSlots,
                LeftEyeVerts = leftEyeVerts,
                RightEyeVerts = rightEyeVerts,
            };
        }

        public static void CritDamp(ref float x, ref float v, float target, float omega, float dt)
        {
            if (!float.IsFinite(x)) x = 0f;
            if (!float.IsFinite(v)) v = 0f;
            if (!float.IsFinite(target)) target = 0f;
            if (dt <= 0f) return;
            float w = MathF.Max(1f, omega);
            float e = MathF.Exp(-w * dt);
            float d = x - target;
            float nx = target + e * (d * (1f + w * dt) + v * dt);
            float nv = e * (v * (1f - w * dt) - w * w * d * dt);
            x = float.IsFinite(nx) ? nx : target;
            v = float.IsFinite(nv) ? nv : 0f;
        }

        /// <summary>
        /// Discrete-time Control Barrier Function (CBF) damped spring that smoothly brakes eyeball
        /// velocity inside anatomical orbital socket limits [minVal, maxVal].
        /// </summary>
        public static void CritDampCbf(
            ref float x,
            ref float v,
            float target,
            float omega,
            float dt,
            float minVal,
            float maxVal,
            float barrierAlpha = 22.0f)
        {
            if (minVal > maxVal) (minVal, maxVal) = (maxVal, minVal);
            float prev = float.IsFinite(x) ? x : Math.Clamp(0f, minVal, maxVal);
            float clampedTarget = Math.Clamp(float.IsFinite(target) ? target : 0f, minVal, maxVal);
            CritDamp(ref x, ref v, clampedTarget, omega, dt);

            float a = MathF.Max(1f, float.IsFinite(barrierAlpha) ? barrierAlpha : 22.0f);
            float k = dt > 0f ? (1f - MathF.Exp(-a * dt)) : 1f;
            float e = dt > 0f ? MathF.Exp(-a * dt) : 0f;
            if (prev <= maxVal) { float sMax = prev + (maxVal - prev) * k; if (x > sMax) x = sMax; }
            else { float pMax = maxVal + (prev - maxVal) * e; if (x > pMax) x = pMax; }
            if (prev >= minVal) { float sMin = prev - (prev - minVal) * k; if (x < sMin) x = sMin; }
            else { float pMin = minVal - (minVal - prev) * e; if (x < pMin) x = pMin; }
            x = Math.Clamp(x, minVal, maxVal);
            if (v > 0f) v = MathF.Min(v, a * MathF.Max(0f, maxVal - x));
            else if (v < 0f) v = MathF.Max(v, -a * MathF.Max(0f, x - minVal));
        }

        public static float EvaluateBlinkEnvelope(float u)
        {
            if (u <= 0f || u >= 1f) return 0f;
            if (u < 0.27f)
            {
                float t = u / 0.27f;
                return t * t * (3f - 2f * t);
            }
            if (u < 0.35f) return 1f;
            float r = (u - 0.35f) / 0.65f;
            float inv = 1f - r;
            return inv * inv * (1f + 0.55f * r);
        }

        /// <summary>
        /// Compute effective eye animation delta-time so eyeballs pause when the game is paused,
        /// slow down gracefully in slow-motion (&lt; 1x), and NEVER speed up into frantic blinking or
        /// darting saccades when Kenshi runs at 2x / 3x / 5x fast-forward!
        /// </summary>
        public static float ComputeEffectiveEyeDt(float simDt, float wallDt, out float gameSpeed)
        {
            if (!float.IsFinite(wallDt) || wallDt <= 1e-6f)
            {
                gameSpeed = 0f;
                return 0f;
            }
            float wDt = Math.Clamp(wallDt, 0f, 0.1f);
            if (!float.IsFinite(simDt) || simDt <= 1e-6f)
            {
                // Game simulation is paused -> hold eyes still instead of blinking while frozen
                gameSpeed = 0f;
                return 0f;
            }
            gameSpeed = Math.Clamp(simDt / MathF.Max(wDt, 1e-4f), 0f, 20f);
            if (gameSpeed <= 1.0f)
                return Math.Clamp(simDt, 0f, 0.1f);
            return wDt;
        }

        /// <summary>
        /// True whenever a character should keep their eyes peacefully shut:
        /// unconscious, recovery coma, dead, playing dead, being carried over someone's shoulder,
        /// whole-body down, or sleeping in a bed.
        /// Note: NEVER closes eyes for partial-limb ragdolls (e.g. awake limbless Torso Squad crawlers
        /// or fighters with a broken arm, who have Ragdoll != null while fully conscious!).
        /// </summary>
        public static bool ShouldCloseEyes(
            bool bodyUnconsciousOrDead,
            bool carried,
            bool down,
            bool inBed)
            => bodyUnconsciousOrDead || carried || down || inBed;

        public static void StepController(
            ref CharacterEyeController st,
            EyeRigMetadata rig,
            in EyePresetTuning preset,
            float dt,
            float gazeGain,
            float blinkGain,
            bool hasExternalTarget,
            Vector3 headWorldPos,
            Vector3 headWorldFwd,
            Vector3 headWorldUp,
            Vector3 headWorldLeft,
            Vector3 targetWorldPos,
            bool isRagdollOrUnconscious,
            bool ragdollCloseEyes,
            uint charSeed,
            bool allowNaturalQuirks = true,
            float globalCrossDeg = 0f,
            float globalLazyDeg = 0f,
            float globalDroop = 0f,
            float gameSpeed = 1.0f)
        {
            if (!st.Initialized)
            {
                st.Seed = HashUint(charSeed ^ 0xA53C9E17u);
                if (st.Seed == 0) st.Seed = 0x13579BDFu;
                st.NextScanIn = RandRange(ref st.Seed, 0.3f, preset.IdleScanIntervalMax);
                st.NextBlinkIn = RandRange(ref st.Seed, 0.4f, preset.BlinkIntervalMax);
                st.NextTwitchIn = RandRange(ref st.Seed, 1.0f, 3.2f);
                st.BlinkTimer = -1f;
                st.BlinkDuration = 0.22f;
                st.MicroPhase = RandRange(ref st.Seed, 0f, MathF.Tau);
                st.PrevHeadFwd = headWorldFwd;
                st.HasPrevHead = true;
                if (st.Quirk.Kind == EyeQuirkKind.Normal)
                    st.Quirk = RollNaturalWastelandQuirk(charSeed, allowNaturalQuirks);
                if (isRagdollOrUnconscious && ragdollCloseEyes)
                {
                    // Character entered view already KO'd, dead, sleeping, or being carried -> start with eyes shut immediately!
                    st.RagdollClose = 1.0f;
                    st.BlinkValue = 1.0f;
                    st.BlinkLeft = 1.0f;
                    st.BlinkRight = 1.0f;
                }
                st.Initialized = true;
            }

            dt = Math.Clamp(dt, 0f, 0.1f);
            if (dt <= 1e-6f)
            {
                // A snapshot can change while paused, even after this controller initialized.
                if (isRagdollOrUnconscious && ragdollCloseEyes)
                    st.RagdollClose = st.BlinkValue = st.BlinkLeft = st.BlinkRight = 1f;
                return;
            }

            // High-speed calmness factor: above 1.2x game speed, gently calm idle scans, blinks, VOR,
            // and saccade snap speed so 2.75x / 3x / 5x fast-forward never causes frantic darting or crazy blinking!
            float hiSpeed = MathF.Max(0f, (float.IsFinite(gameSpeed) ? gameSpeed : 1f) - 1.2f);
            float speedCalm = Math.Clamp(1f / (1f + 0.22f * hiSpeed), 0.45f, 1.0f);
            float omegaCalm = Math.Clamp(1f / (1f + 0.28f * hiSpeed), 0.38f, 1.0f);

            var q = st.Quirk;
            float gScale = Math.Clamp(gazeGain * preset.GazeGain, 0f, 2.2f);
            float maxYaw = rig.MaxYawRad * MathF.Min(1.25f, MathF.Max(0.25f, gScale));
            float maxPitch = rig.MaxPitchRad * MathF.Min(1.25f, MathF.Max(0.25f, gScale));

            // 1. Unconscious / Coma / Dead / Playing Dead / Carried / Sleeping / Ragdoll eye closure (100% sealed shut!)
            float wantRagdollClose = (isRagdollOrUnconscious && ragdollCloseEyes) ? 1.00f : 0f;
            float closeRate = wantRagdollClose > st.RagdollClose ? 11f : 7f;
            st.RagdollClose += (wantRagdollClose - st.RagdollClose) * (1f - MathF.Exp(-closeRate * dt));

            // 2. Desired binocular gaze angles
            float goalYawL = 0f, goalYawR = 0f, goalPitchL = 0f, goalPitchR = 0f;
            bool usedExternal = false;

            if (hasExternalTarget && st.RagdollClose < 0.5f && gScale > 0.01f)
            {
                Vector3 toTarget = targetWorldPos - headWorldPos;
                float dist = toTarget.Length();
                if (float.IsFinite(dist) && dist > 1.2f && dist < 140f)
                {
                    float localFwd = Vector3.Dot(toTarget, headWorldFwd);
                    float localLeft = Vector3.Dot(toTarget, headWorldLeft);
                    float localUp = Vector3.Dot(toTarget, headWorldUp);

                    if (localFwd > 0.15f * dist)
                    {
                        float rawYaw = MathF.Atan2(localLeft, localFwd);
                        float rawPitch = MathF.Atan2(-localUp, MathF.Sqrt(localFwd * localFwd + localLeft * localLeft));

                        float halfIpd = 0.5f * MathF.Abs(rig.LeftEye.Center.X - rig.RightEye.Center.X);
                        float vergence = MathF.Atan2(halfIpd, MathF.Max(dist, 3.0f));
                        goalYawL = Math.Clamp((rawYaw - vergence) * gScale, -maxYaw, maxYaw);
                        goalYawR = Math.Clamp((rawYaw + vergence) * gScale, -maxYaw, maxYaw);
                        goalPitchL = goalPitchR = Math.Clamp(rawPitch * gScale, -maxPitch, maxPitch);
                        usedExternal = true;
                    }
                    else if (localFwd > -0.65f * dist && MathF.Abs(localLeft) > 0.05f * dist)
                    {
                        // Partner is beside/behind-side while the head/body is actively turning toward them:
                        // lead with eyeballs toward the turn side instead of dropping to random idle scanning!
                        float leadSide = MathF.Sign(localLeft);
                        float rawPitch = MathF.Atan2(-localUp, MathF.Sqrt(localFwd * localFwd + localLeft * localLeft));
                        goalYawL = goalYawR = leadSide * maxYaw;
                        goalPitchL = goalPitchR = Math.Clamp(rawPitch * gScale, -maxPitch * 0.70f, maxPitch * 0.70f);
                        usedExternal = true;
                    }
                }
            }

            // 3. Idle scanning saccades (slowed gently at high game speeds so eyes never dart around frantically!)
            float scanRate = (q.Maniac ? 2.4f : (q.High ? 0.55f : 1.0f)) * speedCalm;
            st.NextScanIn -= dt * scanRate;
            if (st.NextScanIn <= 0f)
            {
                st.NextScanIn = RandRange(ref st.Seed, preset.IdleScanIntervalMin, preset.IdleScanIntervalMax);
                if (Rand01(ref st.Seed) < 0.42f)
                {
                    st.IdleYaw = RandRange(ref st.Seed, -0.18f, 0.18f) * rig.MaxYawRad;
                    st.IdlePitch = RandRange(ref st.Seed, -0.15f, 0.20f) * rig.MaxPitchRad;
                }
                else
                {
                    st.IdleYaw = RandRange(ref st.Seed, -0.82f, 0.82f) * rig.MaxYawRad;
                    st.IdlePitch = RandRange(ref st.Seed, -0.45f, 0.55f) * rig.MaxPitchRad;
                }
            }

            if (!usedExternal && st.RagdollClose < 0.5f && gScale > 0.01f)
            {
                goalYawL = goalYawR = Math.Clamp(st.IdleYaw * gScale, -maxYaw, maxYaw);
                goalPitchL = goalPitchR = Math.Clamp(st.IdlePitch * gScale, -maxPitch, maxPitch);
            }

            // 4. Apply Eye Alignment Quirks (Cross-Eyed / Wall-Eyed / Lazy / Wandering Lazy / Concussed / Drunk!)
            if (st.RagdollClose < 0.5f)
            {
                const float D2R = MathF.PI / 180f;
                float crossRad = (q.CrossDeg + globalCrossDeg) * D2R;
                goalYawL -= crossRad;
                goalYawR += crossRad;

                float lazyRad = (q.LazyDeg + globalLazyDeg) * D2R;
                if (q.WanderLazy)
                {
                    st.WanderPhase += dt;
                    float cycle = (st.WanderPhase % 5.5f) / 5.5f;
                    float drift = cycle < 0.22f ? 0f : MathF.Sin(MathF.Min(1f, (cycle - 0.22f) / 0.55f) * MathF.PI * 0.5f);
                    lazyRad += drift * 19.0f * D2R;
                    goalPitchL -= drift * 4.5f * D2R;
                }
                if (lazyRad > 0f) goalYawL += lazyRad;
                else if (lazyRad < 0f) goalYawR += lazyRad;

                float skewRad = q.SkewDeg * D2R;
                goalPitchL -= skewRad;
                goalPitchR += skewRad;

                if (q.Drunk)
                {
                    st.DrunkPhase += dt;
                    float sway = MathF.Sin(st.DrunkPhase * 1.15f) * 0.14f + MathF.Sin(st.DrunkPhase * 0.47f) * 0.08f;
                    float wobble = MathF.Max(0f, MathF.Sin(st.DrunkPhase * 0.82f)) * 0.15f;
                    goalYawL += sway - wobble;
                    goalYawR += sway + wobble;
                    goalPitchL += MathF.Cos(st.DrunkPhase * 0.9f) * 0.07f;
                    goalPitchR += MathF.Cos(st.DrunkPhase * 0.9f + 0.6f) * 0.07f;
                }
            }

            // 5. Subtle VOR counter-stabilization (attenuated at fast-forward speeds to avoid walk-bob eye jiggle)
            if (st.HasPrevHead && st.RagdollClose < 0.5f && gScale > 0.01f)
            {
                float dHeadYaw = Vector3.Dot(headWorldFwd - st.PrevHeadFwd, headWorldLeft);
                float dHeadPitch = -Vector3.Dot(headWorldFwd - st.PrevHeadFwd, headWorldUp);
                float vorYaw = Math.Clamp(-dHeadYaw * 0.45f * speedCalm, -0.09f, 0.09f);
                float vorPitch = Math.Clamp(-dHeadPitch * 0.35f * speedCalm, -0.06f, 0.06f);
                goalYawL += vorYaw; goalYawR += vorYaw;
                goalPitchL += vorPitch; goalPitchR += vorPitch;
            }
            st.PrevHeadFwd = headWorldFwd;
            st.HasPrevHead = true;

            // 6. Physiological micro-saccades
            st.MicroPhase += dt * (q.Maniac ? 11.5f : 4.7f) * speedCalm;
            float microRad = preset.MicroSaccadeDeg * (q.Maniac ? 3.0f : 1.0f) * speedCalm * (MathF.PI / 180f) * gScale * (1f - st.RagdollClose);
            float microYaw = microRad * (0.65f * MathF.Sin(st.MicroPhase) + 0.35f * MathF.Sin(st.MicroPhase * 2.31f + 1.1f));
            float microPitch = microRad * 0.6f * MathF.Cos(st.MicroPhase * 1.73f + 0.4f);

            if (st.SaccadeBlinkCooldown > 0f) st.SaccadeBlinkCooldown = MathF.Max(0f, st.SaccadeBlinkCooldown - dt);
            float meanGoalYaw = 0.5f * (goalYawL + goalYawR);
            float yawJump = MathF.Abs(meanGoalYaw - st.LastTargetYaw);
            if (yawJump > 0.24f && st.BlinkTimer < 0f && st.SaccadeBlinkCooldown <= 0f
                && st.RagdollClose < 0.3f && blinkGain > 0.05f && gameSpeed < 3.2f)
            {
                if (Rand01(ref st.Seed) < preset.SaccadeBlinkChance * speedCalm)
                {
                    st.BlinkTimer = 0f;
                    st.BlinkDuration = RandRange(ref st.Seed, 0.20f, 0.26f);
                    st.SaccadeBlinkCooldown = 2.4f;
                }
            }
            st.LastTargetYaw = meanGoalYaw;

            float clampY = rig.MaxYawRad * 1.55f;
            float clampP = rig.MaxPitchRad * 1.55f;
            st.TargetYawL = Math.Clamp(goalYawL + microYaw, -clampY, clampY);
            st.TargetYawR = Math.Clamp(goalYawR + microYaw, -clampY, clampY);
            st.TargetPitchL = Math.Clamp(goalPitchL + microPitch, -clampP, clampP);
            st.TargetPitchR = Math.Clamp(goalPitchR + microPitch, -clampP, clampP);

            float effOmega = (q.Maniac ? preset.SaccadeOmega * 1.45f : ((q.High || q.Drunk) ? 16f : preset.SaccadeOmega)) * omegaCalm;
            CritDampCbf(ref st.YawL, ref st.YawVelL, st.TargetYawL, effOmega, dt, -clampY, clampY, 22.0f);
            CritDampCbf(ref st.YawR, ref st.YawVelR, st.TargetYawR, effOmega, dt, -clampY, clampY, 22.0f);
            CritDampCbf(ref st.PitchL, ref st.PitchVelL, st.TargetPitchL, effOmega, dt, -clampP, clampP, 22.0f);
            CritDampCbf(ref st.PitchR, ref st.PitchVelR, st.TargetPitchR, effOmega, dt, -clampP, clampP, 22.0f);

            // 7. Asymmetric blinking + nervous eyelid twitch + stoned/ptosis independent lids!
            float durMul = (q.High || q.Drunk) ? 1.75f : (q.Maniac ? 0.78f : 1.0f);
            if (blinkGain <= 0.01f)
            {
                st.BlinkValue = st.RagdollClose;
            }
            else
            {
                if (st.BlinkTimer >= 0f)
                {
                    st.BlinkTimer += dt;
                    float u = st.BlinkTimer / MathF.Max(st.BlinkDuration * durMul, 0.12f);
                    if (u >= 1f)
                    {
                        st.BlinkTimer = -1f;
                        st.BlinkValue = 0f;
                        if (st.DoubleBlinkPending)
                        {
                            st.DoubleBlinkPending = false;
                            st.DoubleBlinkDelay = RandRange(ref st.Seed, 0.12f, 0.22f);
                        }
                    }
                    else
                    {
                        st.BlinkValue = EvaluateBlinkEnvelope(u);
                    }
                }
                else if (st.DoubleBlinkDelay > 0f)
                {
                    st.DoubleBlinkDelay -= dt;
                    st.BlinkValue = 0f;
                    if (st.DoubleBlinkDelay <= 0f)
                    {
                        st.BlinkTimer = 0f;
                        st.BlinkDuration = RandRange(ref st.Seed, 0.17f, 0.22f);
                    }
                }
                else
                {
                    st.BlinkValue = 0f;
                    st.NextBlinkIn -= dt * (q.Maniac ? 0.45f : 1.0f) * speedCalm;
                    if (st.NextBlinkIn <= 0f)
                    {
                        st.BlinkTimer = 0f;
                        st.BlinkDuration = RandRange(ref st.Seed, 0.20f, 0.27f);
                        st.NextBlinkIn = RandRange(ref st.Seed, preset.BlinkIntervalMin, preset.BlinkIntervalMax);
                        st.DoubleBlinkPending = Rand01(ref st.Seed) < preset.DoubleBlinkChance * speedCalm;
                        st.SaccadeBlinkCooldown = 2.0f;
                    }
                }

                float scaledBlink = Math.Clamp(st.BlinkValue * blinkGain * preset.BlinkGain, 0f, 1.05f);
                st.BlinkValue = MathF.Max(scaledBlink, st.RagdollClose);
            }

            float twitchL = 0f;
            if (q.Twitch && st.RagdollClose < 0.3f)
            {
                if (st.TwitchTimer > 0f)
                {
                    st.TwitchTimer -= dt;
                    twitchL = MathF.Max(0f, MathF.Sin(st.TwitchTimer * 135f)) * 0.28f;
                }
                else
                {
                    st.NextTwitchIn -= dt;
                    if (st.NextTwitchIn <= 0f)
                    {
                        st.TwitchTimer = RandRange(ref st.Seed, 0.20f, 0.45f);
                        st.NextTwitchIn = RandRange(ref st.Seed, 1.4f, 3.6f);
                    }
                }
            }

            float droop = Math.Clamp(q.DroopBoth + globalDroop, -0.25f, 0.72f);
            float ptL = MathF.Max(0f, q.PtosisLR);
            float ptR = MathF.Max(0f, -q.PtosisLR);
            float baseL = droop + ptL;
            float baseR = droop + ptR;
            float lidL = baseL >= 0f
                ? MathF.Max(st.BlinkValue, baseL)
                : baseL + (1f - baseL) * Math.Clamp(st.BlinkValue, 0f, 1.06f);
            float lidR = baseR >= 0f
                ? MathF.Max(st.BlinkValue, baseR)
                : baseR + (1f - baseR) * Math.Clamp(st.BlinkValue, 0f, 1.06f);
            float rawL = lidL + twitchL;
            float rawR = lidR;
            float outL = rawL < 0f
                ? rawL + (1f - rawL) * st.RagdollClose
                : MathF.Max(rawL, st.RagdollClose);
            float outR = rawR < 0f
                ? rawR + (1f - rawR) * st.RagdollClose
                : MathF.Max(rawR, st.RagdollClose);
            st.BlinkLeft = Math.Clamp(outL, -0.24f, 1.06f);
            st.BlinkRight = Math.Clamp(outR, -0.24f, 1.06f);
        }

        public static Matrix4x4 BuildBindPivotRotation(Vector3 pivot, float yawRad, float pitchRad, Vector3 extraTranslate = default)
        {
            // For row vectors the translation is pivot + offset - pivot * R.
            var rot = Matrix4x4.CreateRotationX(pitchRad);
            if (yawRad != 0f) rot *= Matrix4x4.CreateRotationY(yawRad);
            rot.Translation = pivot + extraTranslate - Vector3.TransformNormal(pivot, rot);
            return rot;
        }

        /// <summary>
        /// Compute a character's exact morphed eyeball sphere centers in bind space by averaging their
        /// permanent Kenshi face-slider morph deltas over the Left and Right eyeball dome slots.
        /// Keeps eyeballs rotating strictly around their real socket centers even with extreme face sliders!
        /// </summary>
        public static void ComputeMorphedEyeCenters(
            EyeRigMetadata rig,
            ReadOnlySpan<Vector4> baseDeltas,
            out Vector3 leftCenter,
            out Vector3 rightCenter)
        {
            leftCenter = rig.LeftEye.Center;
            rightCenter = rig.RightEye.Center;
            if (baseDeltas.IsEmpty) return;

            static Vector3 SafeFallback(Vector3 center, Vector3 delta)
                => delta.LengthSquared() <= 1.25f * 1.25f ? center + delta : center;

            static Vector3 ComputeSingleCenter(
                Vector3 bindCenter,
                float bindRadius,
                (Vector3 Pos, int MorphSlot)[] eyeVerts,
                int[] morphSlots,
                ReadOnlySpan<Vector4> deltas)
            {
                // Prefer exact morphed-dome sphere fit when vertex geometry is available (handles both translation & scaling!)
                if (eyeVerts != null && eyeVerts.Length >= 8)
                {
                    Span<Vector3> pts = eyeVerts.Length <= 256
                        ? stackalloc Vector3[eyeVerts.Length]
                        : new Vector3[eyeVerts.Length];
                    Vector3 deltaSum = Vector3.Zero;
                    int morphedCnt = 0;
                    for (int i = 0; i < eyeVerts.Length; i++)
                    {
                        var p = eyeVerts[i].Pos;
                        int sl = eyeVerts[i].MorphSlot;
                        if (sl > 0)
                        {
                            int idx = sl - 1;
                            if ((uint)idx < (uint)deltas.Length)
                            {
                                var d = deltas[idx];
                                if (float.IsFinite(d.X) && float.IsFinite(d.Y) && float.IsFinite(d.Z))
                                {
                                    var dv = new Vector3(d.X, d.Y, d.Z);
                                    p += dv;
                                    deltaSum += dv;
                                    morphedCnt++;
                                }
                            }
                        }
                        pts[i] = p;
                    }
                    if (morphedCnt == 0) return bindCenter;
                    if (FitSphere(pts, out var fitC, out float fitR, out float fitResid)
                        && fitR >= bindRadius * 0.55f && fitR <= bindRadius * 1.75f
                        && fitResid <= 0.035f
                        && Vector3.Distance(fitC, bindCenter) <= 1.25f)
                    {
                        return fitC;
                    }
                    // Fallback: average delta over ALL dome vertices (including unmorphed = 0)
                    return SafeFallback(bindCenter, deltaSum / eyeVerts.Length);
                }

                if (morphSlots != null && morphSlots.Length > 0)
                {
                    Vector3 sum = Vector3.Zero;
                    int cnt = 0;
                    for (int i = 0; i < morphSlots.Length; i++)
                    {
                        int idx = morphSlots[i] - 1;
                        if ((uint)idx < (uint)deltas.Length)
                        {
                            var d = deltas[idx];
                            if (float.IsFinite(d.X) && float.IsFinite(d.Y) && float.IsFinite(d.Z))
                            {
                                sum += new Vector3(d.X, d.Y, d.Z);
                                cnt++;
                            }
                        }
                    }
                    if (cnt > 0) return SafeFallback(bindCenter, sum / cnt);
                }
                return bindCenter;
            }

            leftCenter = ComputeSingleCenter(rig.LeftEye.Center, rig.LeftEye.Radius, rig.LeftEyeVerts, rig.LeftEyeMorphSlots, baseDeltas);
            rightCenter = ComputeSingleCenter(rig.RightEye.Center, rig.RightEye.Radius, rig.RightEyeVerts, rig.RightEyeMorphSlots, baseDeltas);
        }

        public static void ComputeEyeAndLidMatrices(
            EyeRigMetadata rig,
            in Matrix4x4 headSkin,
            float yawL,
            float yawR,
            float pitchL,
            float pitchR,
            float blinkL,
            float blinkR,
            float lidFollowGazeGain,
            out Matrix4x4 eyeLMat,
            out Matrix4x4 eyeRMat,
            out Matrix4x4 upperLidLMat,
            out Matrix4x4 upperLidRMat,
            out Matrix4x4 lowerLidMat)
            => ComputeEyeAndLidMatrices(
                rig, in headSkin, rig.LeftEye.Center, rig.RightEye.Center,
                yawL, yawR, pitchL, pitchR, blinkL, blinkR, lidFollowGazeGain,
                out eyeLMat, out eyeRMat, out upperLidLMat, out upperLidRMat, out lowerLidMat);

        public static void ComputeEyeAndLidMatrices(
            EyeRigMetadata rig,
            in Matrix4x4 headSkin,
            Vector3 leftPivot,
            Vector3 rightPivot,
            float yawL,
            float yawR,
            float pitchL,
            float pitchR,
            float blinkL,
            float blinkR,
            float lidFollowGazeGain,
            out Matrix4x4 eyeLMat,
            out Matrix4x4 eyeRMat,
            out Matrix4x4 upperLidLMat,
            out Matrix4x4 upperLidRMat,
            out Matrix4x4 lowerLidMat,
            float lowerLidBoost = 0f)
        {
            ComputeLocalEyeAndLidMatrices(rig, leftPivot, rightPivot, yawL, yawR, pitchL, pitchR,
                blinkL, blinkR, lidFollowGazeGain, out eyeLMat, out eyeRMat,
                out upperLidLMat, out upperLidRMat, out lowerLidMat, lowerLidBoost);
            eyeLMat *= headSkin;
            eyeRMat *= headSkin;
            upperLidLMat *= headSkin;
            upperLidRMat *= headSkin;
            lowerLidMat *= headSkin;
        }

        internal static void ComputeLocalEyeAndLidMatrices(
            EyeRigMetadata rig,
            Vector3 leftPivot,
            Vector3 rightPivot,
            float yawL,
            float yawR,
            float pitchL,
            float pitchR,
            float blinkL,
            float blinkR,
            float lidFollowGazeGain,
            out Matrix4x4 eyeLMat,
            out Matrix4x4 eyeRMat,
            out Matrix4x4 upperLidLMat,
            out Matrix4x4 upperLidRMat,
            out Matrix4x4 lowerLidMat,
            float lowerLidBoost = 0f)
        {
            float clampY = rig.MaxYawRad * 1.6f;
            float clampP = rig.MaxPitchRad * 1.6f;
            float yL = float.IsFinite(yawL) ? Math.Clamp(yawL, -clampY, clampY) : 0f;
            float yR = float.IsFinite(yawR) ? Math.Clamp(yawR, -clampY, clampY) : 0f;
            float pL = float.IsFinite(pitchL) ? Math.Clamp(pitchL, -clampP, clampP) : 0f;
            float pR = float.IsFinite(pitchR) ? Math.Clamp(pitchR, -clampP, clampP) : 0f;
            float bL = float.IsFinite(blinkL) ? Math.Clamp(blinkL, -0.25f, 1.06f) : 0f;
            float bR = float.IsFinite(blinkR) ? Math.Clamp(blinkR, -0.25f, 1.06f) : 0f;
            float lBoost = float.IsFinite(lowerLidBoost) ? Math.Clamp(lowerLidBoost, -0.15f, 0.85f) : 0f;

            eyeLMat = BuildBindPivotRotation(leftPivot, yL, pL);
            eyeRMat = BuildBindPivotRotation(rightPivot, yR, pR);

            float gazeLidL = pL * lidFollowGazeGain * (1f - MathF.Max(0f, bL) * 0.85f);
            float gazeLidR = pR * lidFollowGazeGain * (1f - MathF.Max(0f, bR) * 0.85f);
            float upAngL = Math.Clamp(bL * rig.UpperBlinkRad + gazeLidL, -0.24f, rig.UpperBlinkRad * 1.12f);
            float upAngR = Math.Clamp(bR * rig.UpperBlinkRad + gazeLidR, -0.24f, rig.UpperBlinkRad * 1.12f);

            float avgBlk = MathF.Max(0f, 0.5f * (bL + bR));
            float avgPitch = 0.5f * (pL + pR);
            float effLow = MathF.Max(avgBlk, lBoost * 0.72f) + lBoost * 0.25f * (1f - avgBlk);
            float lowAng = Math.Clamp(-effLow * rig.LowerBlinkRad + avgPitch * lidFollowGazeGain * 0.45f, -rig.LowerBlinkRad * 1.65f, 0.08f);

            Vector3 clrL = new Vector3(0f, 0f, rig.BlinkZForward * MathF.Sin(Math.Clamp(bL, 0f, 1f) * MathF.PI * 0.65f));
            Vector3 clrR = new Vector3(0f, 0f, rig.BlinkZForward * MathF.Sin(Math.Clamp(bR, 0f, 1f) * MathF.PI * 0.65f));
            Vector3 clrLow = new Vector3(0f, 0f, rig.BlinkZForward * 0.35f * Math.Clamp(effLow, 0f, 1.15f));

            Vector3 midPivot = 0.5f * (leftPivot + rightPivot);
            upperLidLMat = BuildBindPivotRotation(leftPivot, 0f, upAngL, clrL);
            upperLidRMat = BuildBindPivotRotation(rightPivot, 0f, upAngR, clrR);
            lowerLidMat = BuildBindPivotRotation(midPivot, 0f, lowAng, clrLow);
        }

        // Canonical mood codes matching KlsLipSync.EmotionKind (0..15) so both mods stay 100% decoupled.
        public const byte MoodNeutral = 0;
        public const byte MoodAngry = 1;
        public const byte MoodMocking = 2;
        public const byte MoodManiacal = 3;
        public const byte MoodExcited = 4;
        public const byte MoodPanicked = 5;
        public const byte MoodScared = 6;
        public const byte MoodDisgusted = 7;
        public const byte MoodSurprised = 8;
        public const byte MoodProud = 9;
        public const byte MoodDramatic = 10;
        public const byte MoodSad = 11;
        public const byte MoodHappy = 12;
        public const byte MoodPain = 13;
        public const byte MoodSmug = 14;
        public const byte MoodExhausted = 15;

        public struct EyeActingModifiers
        {
            public float AddYaw;
            public float AddPitch;
            public float UpperLidL;       // + narrows/glare/droop, - peels wide open
            public float UpperLidR;
            public float LowerLidBoost;   // + FACS AU6/AU7 lower-lid tighten/smile
            public float BlinkRateMul;    // < 1 rare intense stare, > 1 anxious rapid blinks
            public float SaccadeSpeedMul; // > 1 sharp panic/maniac snap, < 1 heavy sad/weary
            public float MicroMul;        // micro-saccade energy multiplier
            public bool HoldTargetLock;   // suppresses cognitive glance-aways during locked glare/shock
        }

        /// <summary>
        /// Pure biomechanical mapping from KlsLipSync performance state (emotion, vocal energy, acting gain,
        /// combat pain pulse, fatigue, speaking/listening role) into 3D eyeball &amp; independent L/R eyelid acting!
        /// </summary>
        public static EyeActingModifiers ComputeEmotionalEyeActing(
            byte moodCode,
            float speechEnergy,
            float actingGain,
            float painPulse,
            float fatigue,
            bool isSpeaking,
            bool isListener,
            double wallSec,
            uint charSeed,
            float utteranceElapsed = 0f)
        {
            var m = new EyeActingModifiers
            {
                BlinkRateMul = 1.0f,
                SaccadeSpeedMul = 1.0f,
                MicroMul = 1.0f,
            };

            float rawAct = float.IsFinite(actingGain) ? Math.Clamp(actingGain, 0f, 5.0f) : 1.0f;
            // Smooth saturation so overacted (2.85) reads richly on screen without ever closing eyes shut or breaking anatomy
            float act = rawAct <= 1.25f ? rawAct : 1.25f + 0.55f * MathF.Tanh((rawAct - 1.25f) / 1.4f);
            float e = float.IsFinite(speechEnergy) ? Math.Clamp(speechEnergy, 0f, 1.25f) : 0f;
            float pain = float.IsFinite(painPulse) ? Math.Clamp(painPulse, 0f, 1.0f) : 0f;
            float fat = float.IsFinite(fatigue) ? Math.Clamp(fatigue, 0f, 1.0f) : 0f;
            float t = (float)(wallSec % 3600.0);
            uint h = HashUint(charSeed ^ 0x6C8E9CF5u);
            float ph = (h & 0xFFFFu) / 65535f * MathF.Tau;
            float sideSign = ((h >> 16) & 1u) == 0 ? 1f : -1f;

            if (act > 0.02f)
            {
                switch (moodCode)
                {
                    case MoodAngry:
                        m.UpperLidL = 0.21f * act;
                        m.UpperLidR = 0.21f * act;
                        m.LowerLidBoost = 0.42f * act;
                        m.BlinkRateMul = 0.40f;
                        m.SaccadeSpeedMul = 1.25f;
                        m.HoldTargetLock = true;
                        break;

                    case MoodDramatic:
                        m.UpperLidL = 0.16f * act;
                        m.UpperLidR = 0.16f * act;
                        m.LowerLidBoost = 0.30f * act;
                        m.BlinkRateMul = 0.45f;
                        m.HoldTargetLock = true;
                        break;

                    case MoodMocking:
                    case MoodSmug:
                    {
                        // Classic asymmetric smug brow/eyelid cock + cheeky periodic side-eye glance
                        float heavy = 0.24f * act;
                        float cocked = -0.07f * act;
                        m.UpperLidL = sideSign > 0f ? heavy : cocked;
                        m.UpperLidR = sideSign > 0f ? cocked : heavy;
                        m.LowerLidBoost = 0.26f * act;
                        float eyeRollBeat = Smoothstep(0.60f, 0.85f, MathF.Sin(t * 1.15f + ph));
                        m.AddYaw = sideSign * 0.14f * eyeRollBeat * MathF.Min(act, 1.35f);
                        m.AddPitch = -0.055f * eyeRollBeat * MathF.Min(act, 1.35f);
                        break;
                    }

                    case MoodManiacal:
                    {
                        m.UpperLidL = -0.22f * MathF.Min(act, 1.2f);
                        m.UpperLidR = -0.22f * MathF.Min(act, 1.2f);
                        m.BlinkRateMul = 0.32f;
                        m.SaccadeSpeedMul = 1.55f;
                        m.MicroMul = 2.6f;
                        float dart = MathF.Sin(t * 4.3f + ph) * MathF.Cos(t * 2.1f + ph * 0.7f);
                        m.AddYaw = dart * 0.16f;
                        m.AddPitch = MathF.Sin(t * 3.1f + ph * 1.4f) * 0.08f;
                        break;
                    }

                    case MoodSurprised:
                        m.UpperLidL = -0.24f * MathF.Min(act, 1.15f);
                        m.UpperLidR = -0.24f * MathF.Min(act, 1.15f);
                        m.BlinkRateMul = 0.35f;
                        m.SaccadeSpeedMul = 1.45f;
                        m.HoldTargetLock = true;
                        break;

                    case MoodPanicked:
                    case MoodScared:
                    {
                        float scaredMul = moodCode == MoodPanicked ? 1.0f : 0.72f;
                        m.UpperLidL = -0.19f * scaredMul * MathF.Min(act, 1.2f);
                        m.UpperLidR = -0.19f * scaredMul * MathF.Min(act, 1.2f);
                        m.BlinkRateMul = 1.45f;
                        m.SaccadeSpeedMul = 1.48f;
                        m.MicroMul = 1.9f;
                        // Rapid anxious threat-checking eye darts side to side
                        float stepWave = MathF.Tanh(MathF.Sin(t * 2.6f + ph) * 3.2f);
                        m.AddYaw = stepWave * 0.20f * scaredMul;
                        m.AddPitch = MathF.Sin(t * 1.7f + ph) * 0.05f * scaredMul;
                        break;
                    }

                    case MoodDisgusted:
                        m.UpperLidL = 0.28f * act;
                        m.UpperLidR = 0.28f * act;
                        m.LowerLidBoost = 0.48f * act;
                        m.AddYaw = -sideSign * 0.13f * MathF.Min(act, 1.3f);
                        m.AddPitch = 0.05f * MathF.Min(act, 1.3f);
                        break;

                    case MoodSad:
                    case MoodExhausted:
                    {
                        float droop = (moodCode == MoodExhausted ? 0.38f : 0.28f) * MathF.Min(act, 1.35f);
                        m.UpperLidL = droop;
                        m.UpperLidR = droop;
                        m.BlinkRateMul = 0.72f;
                        m.SaccadeSpeedMul = 0.68f;
                        m.AddPitch = (moodCode == MoodSad ? 0.15f : 0.11f) * MathF.Min(act, 1.3f);
                        m.AddYaw = sideSign * 0.08f * Smoothstep(-0.2f, 0.7f, MathF.Sin(t * 0.65f + ph));
                        break;
                    }

                    case MoodHappy:
                    case MoodExcited:
                    case MoodProud:
                    {
                        // Duchenne smile: warm lower-lid cheek raise + bright alert eyes!
                        m.LowerLidBoost = (moodCode == MoodProud ? 0.22f : 0.40f) * act;
                        m.UpperLidL = -0.05f * MathF.Min(act, 1.3f);
                        m.UpperLidR = -0.05f * MathF.Min(act, 1.3f);
                        m.BlinkRateMul = 1.15f;
                        if (moodCode == MoodProud)
                            m.AddPitch = 0.045f * MathF.Min(act, 1.2f); // slight looking-down-nose confident gaze
                        break;
                    }

                    case MoodPain:
                        m.UpperLidL = 0.48f * MathF.Min(act, 1.2f);
                        m.UpperLidR = 0.38f * MathF.Min(act, 1.2f);
                        m.LowerLidBoost = 0.55f * MathF.Min(act, 1.2f);
                        m.AddPitch = -0.06f;
                        break;
                }
            }

            // Speaking vocal emphasis punctuation + brief natural cognitive thinking glances!
            if (isSpeaking && act > 0.05f)
            {
                // On stressed syllables, subtle lively eye-widening emphasis pop (keeps eyes alert & expressive!)
                float stressPop = Smoothstep(0.30f, 0.85f, e) * 0.075f * MathF.Min(act, 1.4f);
                m.UpperLidL -= stressPop;
                m.UpperLidR -= stressPop;

                // Phrase-start micro-anticipation (first 0.28s): quick alert widening as they begin speaking
                if (utteranceElapsed >= 0f && utteranceElapsed < 0.32f)
                {
                    float startEnv = MathF.Sin(Math.Clamp(utteranceElapsed / 0.32f, 0f, 1f) * MathF.PI);
                    m.UpperLidL -= 0.065f * startEnv * MathF.Min(act, 1.3f);
                    m.UpperLidR -= 0.065f * startEnv * MathF.Min(act, 1.3f);
                }

                // Natural cognitive thinking glance (up-left / up-right ~9 deg for ~0.55s every ~3.5s) unless locked in glare/shock
                if (!m.HoldTargetLock && moodCode != MoodPanicked && moodCode != MoodManiacal && utteranceElapsed > 0.85f)
                {
                    float cyc = ((utteranceElapsed + (ph * 0.4f)) % 3.6f) / 3.6f;
                    float glance = Smoothstep(0.68f, 0.75f, cyc) * (1f - Smoothstep(0.86f, 0.94f, cyc));
                    if (glance > 0.01f)
                    {
                        m.AddYaw += sideSign * 0.14f * glance;
                        m.AddPitch -= 0.075f * glance; // slight upward cognitive recall look!
                    }
                }
            }
            else if (isListener && act > 0.05f)
            {
                // Attentive listener slight open-eye engagement
                m.UpperLidL -= 0.03f;
                m.UpperLidR -= 0.03f;
            }

            // Live combat hit pain wince overrides lids instantaneously!
            if (pain > 0.06f)
            {
                m.UpperLidL = MathF.Max(m.UpperLidL, 0.78f * pain);
                m.UpperLidR = MathF.Max(m.UpperLidR, 0.66f * pain);
                m.LowerLidBoost = MathF.Max(m.LowerLidBoost, 0.62f * pain);
                m.HoldTargetLock = false;
            }

            // Only extreme near-KO exhaustion (>0.85) adds light lid heaviness
            if (fat > 0.85f)
            {
                float f = Smoothstep(0.85f, 1.0f, fat);
                m.UpperLidL = MathF.Max(m.UpperLidL, 0.24f * f);
                m.UpperLidR = MathF.Max(m.UpperLidR, 0.24f * f);
            }

            m.UpperLidL = Math.Clamp(m.UpperLidL, -0.26f, 0.88f);
            m.UpperLidR = Math.Clamp(m.UpperLidR, -0.26f, 0.88f);
            m.LowerLidBoost = Math.Clamp(m.LowerLidBoost, 0f, 0.82f);
            return m;
        }

        /// <summary>
        /// Step a dedicated studio face-cam eye controller for the upper-left 3D talking bust!
        /// Compensates for LivePortraitStage's +9 deg 3/4 camera angle AND live studio head pitch/yaw (true VOR!),
        /// layers emotion-driven eyelids, Duchenne lower-lid smile/glare, cognitive glances, and crisp 3D blinking.
        /// </summary>
        public static void StepPortraitEyePerformance(
            ref CharacterEyeController st,
            EyeRigMetadata rig,
            in EyePresetTuning preset,
            float dt,
            float gazeGain,
            float blinkGain,
            byte moodCode,
            float speechEnergy,
            float actingGain,
            float painPulse,
            float blinkTrigger,
            bool isSpeaking,
            bool isNarrator,
            bool isCameraLook,
            long utteranceId,
            float utteranceElapsed,
            float studioHeadYaw,
            float studioHeadPitch,
            double wallSec,
            uint charSeed)
        {
            if (!st.Initialized)
            {
                st.Seed = HashUint(charSeed ^ 0x4B4C5345u);
                if (st.Seed == 0) st.Seed = 0x2468ACE1u;
                st.NextScanIn = RandRange(ref st.Seed, 0.8f, 2.2f);
                st.NextBlinkIn = RandRange(ref st.Seed, 1.1f, 3.6f);
                st.BlinkTimer = -1f;
                st.BlinkDuration = 0.21f;
                st.MicroPhase = RandRange(ref st.Seed, 0f, MathF.Tau);
                st.Initialized = true;
            }

            dt = Math.Clamp(dt, 0.001f, 0.06f);
            float gScale = Math.Clamp(gazeGain * preset.GazeGain, 0.2f, 2.0f);
            float maxY = rig.MaxYawRad * 1.15f;
            float maxP = rig.MaxPitchRad * 1.15f;

            var emo = ComputeEmotionalEyeActing(
                moodCode, speechEnergy, actingGain, painPulse, 0f,
                isSpeaking, isListener: false, wallSec, charSeed, utteranceElapsed);

            // LivePortraitStage places the studio camera at +9.0 deg (+0.157 rad) conversational 3/4 yaw, eye-level.
            // Counter-rotate by live studioHeadYaw/Pitch so eyeballs hold compelling viewer eye contact while the head acts!
            const float StudioCamYaw = 0.145f;
            const float StudioCamPitch = -0.025f;
            float vorYaw = StudioCamYaw - (float.IsFinite(studioHeadYaw) ? studioHeadYaw * 0.78f : 0f);
            float vorPitch = StudioCamPitch - (float.IsFinite(studioHeadPitch) ? studioHeadPitch * 0.74f : 0f);

            // Conversational gaze rhythm in the face cam: mostly viewer eye contact with natural brief off-axis beats
            st.NextScanIn -= dt * (moodCode == MoodPanicked || moodCode == MoodManiacal ? 2.1f : 1.0f);
            if (st.NextScanIn <= 0f)
            {
                st.NextScanIn = RandRange(ref st.Seed, 1.2f, 3.0f);
                float lookViewerChance = isCameraLook || emo.HoldTargetLock ? 0.88f : (isNarrator ? 0.78f : 0.65f);
                if (Rand01(ref st.Seed) < lookViewerChance)
                {
                    st.IdleYaw = RandRange(ref st.Seed, -0.045f, 0.045f);
                    st.IdlePitch = RandRange(ref st.Seed, -0.03f, 0.03f);
                }
                else
                {
                    // Brief natural glance slightly off camera (thinking / addressing unseen crewmate to the side)
                    float dir = Rand01(ref st.Seed) < 0.5f ? -1f : 1f;
                    st.IdleYaw = dir * RandRange(ref st.Seed, 0.10f, 0.21f);
                    st.IdlePitch = RandRange(ref st.Seed, -0.07f, 0.08f);
                }
            }

            float goalYaw = vorYaw + (emo.HoldTargetLock ? st.IdleYaw * 0.25f : st.IdleYaw) + emo.AddYaw;
            float goalPitch = vorPitch + (emo.HoldTargetLock ? st.IdlePitch * 0.25f : st.IdlePitch) + emo.AddPitch;

            // Subtle natural binocular convergence toward close-up studio camera (~2.2 deg inward)
            const float CloseVergence = 0.034f;
            st.MicroPhase += dt * 4.8f * emo.MicroMul;
            float microRad = preset.MicroSaccadeDeg * emo.MicroMul * (MathF.PI / 180f) * gScale;
            float mYaw = microRad * (0.65f * MathF.Sin(st.MicroPhase) + 0.35f * MathF.Sin(st.MicroPhase * 2.27f + 0.9f));
            float mPitch = microRad * 0.60f * MathF.Cos(st.MicroPhase * 1.69f + 0.5f);

            float tYL = Math.Clamp((goalYaw - CloseVergence) * gScale + mYaw, -maxY, maxY);
            float tYR = Math.Clamp((goalYaw + CloseVergence) * gScale + mYaw, -maxY, maxY);
            float tPL = Math.Clamp(goalPitch * gScale + mPitch, -maxP, maxP);
            float tPR = tPL;

            // Apply subtle permanent character quirk (attenuated gently in face-cam so acting reads first)
            const float D2R = MathF.PI / 180f;
            if (st.Quirk.Kind != EyeQuirkKind.Normal)
            {
                tYL -= st.Quirk.CrossDeg * 0.65f * D2R;
                tYR += st.Quirk.CrossDeg * 0.65f * D2R;
                if (st.Quirk.LazyDeg > 0f) tYL += st.Quirk.LazyDeg * 0.65f * D2R;
                else if (st.Quirk.LazyDeg < 0f) tYR += st.Quirk.LazyDeg * 0.65f * D2R;
            }

            float omega = Math.Clamp(preset.SaccadeOmega * emo.SaccadeSpeedMul, 16f, 68f);
            CritDamp(ref st.YawL, ref st.YawVelL, tYL, omega, dt);
            CritDamp(ref st.YawR, ref st.YawVelR, tYR, omega, dt);
            CritDamp(ref st.PitchL, ref st.PitchVelL, tPL, omega, dt);
            CritDamp(ref st.PitchR, ref st.PitchVelR, tPR, omega, dt);

            // Crisp 3D studio blink state machine (plus external LipSync blink trigger!)
            if (blinkTrigger > 0.35f && st.BlinkTimer < 0f)
            {
                st.BlinkTimer = 0f;
                st.BlinkDuration = 0.21f;
            }
            if (st.BlinkTimer >= 0f)
            {
                st.BlinkTimer += dt;
                float u = st.BlinkTimer / MathF.Max(st.BlinkDuration, 0.14f);
                if (u >= 1f) { st.BlinkTimer = -1f; st.BlinkValue = 0f; }
                else st.BlinkValue = EvaluateBlinkEnvelope(u);
            }
            else
            {
                st.BlinkValue = 0f;
                st.NextBlinkIn -= dt * emo.BlinkRateMul;
                if (st.NextBlinkIn <= 0f)
                {
                    st.BlinkTimer = 0f;
                    st.BlinkDuration = RandRange(ref st.Seed, 0.18f, 0.25f);
                    st.NextBlinkIn = RandRange(ref st.Seed, 2.4f, 5.2f);
                }
            }

            float blk = Math.Clamp(st.BlinkValue * blinkGain * preset.BlinkGain, 0f, 1.04f);
            float baseL = emo.UpperLidL;
            float baseR = emo.UpperLidR;
            float lidL = baseL >= 0f ? MathF.Max(blk, baseL) : baseL + (1f - baseL) * blk;
            float lidR = baseR >= 0f ? MathF.Max(blk, baseR) : baseR + (1f - baseR) * blk;
            st.BlinkLeft = Math.Clamp(lidL, -0.26f, 1.05f);
            st.BlinkRight = Math.Clamp(lidR, -0.26f, 1.05f);
            st.LowerLidBoost += (emo.LowerLidBoost - st.LowerLidBoost) * (1f - MathF.Exp(-14f * dt));
        }
    }
}
