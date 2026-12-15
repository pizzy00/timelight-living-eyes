// KLS Living Eyes 0.2.0: MeitouClient 0.26.x Harmony runtime.
// - Auto-rigs detached 3D eyeball domes & INDEPENDENT Left/Right concentric upper/lower eyelid rings
//   onto 5 conflict-free Bank 1 virtual eye slots (bc + 22/19/6/27/11).
// - Steps biomechanical 3D saccades, binocular vergence, VOR, asymmetric blinking, KO eye closure,
//   AND wasteland eye quirks (lazy eye L/R/wandering, cross-eyed, wall-eyed, concussed, high/stoned,
//   drunk, one-eye ptosis, nervous twitch, wide-eyed maniac!).
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Game;
using Meitou.Game.Rendering.Characters;
using Meitou.Game.Rendering.Frame;
using Meitou.Game.Rendering.Gpu;
using Meitou.Game.Rendering.Objects;

namespace KlsLivingEyes
{
    internal sealed class CharEyeState
    {
        public CharacterEyeController Ctrl;
        public double LastMotionSec = double.NaN;
        public double LastWallSec = double.NaN;
        public long LastPosed = -1;
        public string CharName = "";
        public string RaceName = "";
        public EyeRaceKind Kind;
        public Vector3 LastHeadWorld;
        public float ForcedBlinkTimer;
        public float ForcedLookTimer;
        public float ForcedYaw;
        public float ForcedPitch;
        public bool ForcedCamera;
    }

    internal sealed class MorphedEyeCenters
    {
        public Vector3 Left;
        public Vector3 Right;
        public MorphedEyeCenters(Vector3 left, Vector3 right) { Left = left; Right = right; }
    }

    internal struct CharacterPerfCue
    {
        public double StampWall;
        public byte MoodCode;
        public float SpeechEnergy;
        public float ActingGain;
        public float PainPulse;
        public float Fatigue;
        public float BlinkTrigger;
        public bool IsSpeaking;
        public bool IsListener;
        public bool HasTargetWorld;
        public Vector3 TargetWorldPos;
        public bool TargetIsCamera;
        public long UtteranceId;
        public float UtteranceElapsed;
        public float HeadLagYaw;
        public float HeadLagPitch;
    }

    internal struct PortraitPerfCue
    {
        public double StampWall;
        public long DrawKey;
        public byte MoodCode;
        public float SpeechEnergy;
        public float ActingGain;
        public float PainPulse;
        public float BlinkTrigger;
        public bool IsSpeaking;
        public bool IsNarrator;
        public bool IsCameraLook;
        public long UtteranceId;
        public float UtteranceElapsed;
        public float StudioHeadYaw;
        public float StudioHeadPitch;
        public float StudioHeadRoll;
    }

    /// <summary>
    /// Zero-dependency public static in-process bridge discovered lazily by KlsLipSync via AppDomain.
    /// Allows KlsLipSync to stream live emotion, vocal prosody, exact gaze target, eye-lead lag, and
    /// dedicated 3D face-cam studio cues directly into KlsLivingEyes with zero per-frame allocations!
    /// </summary>
    public static class LivingEyesPerformanceBridge
    {
        const long HiddenHatKeyBit = 1L << 56;
        static readonly ConcurrentDictionary<long, CharacterPerfCue> WorldCues = new();
        static readonly object PortraitLock = new();
        static PortraitPerfCue _portraitCue;

        public static long WorldCuesReceived;
        public static long PortraitCuesReceived;

        public static bool IsActive() => LivingEyesRuntime.On && LivingEyesRuntime.PerformanceLinkOn;

        public static void SetCharacterCue(
            long drawKey,
            byte moodCode,
            float speechEnergy,
            float actingGain,
            float painPulse,
            float fatigue,
            float blinkTrigger,
            bool isSpeaking,
            bool isListener,
            bool hasTargetWorld,
            float tx,
            float ty,
            float tz,
            bool targetIsCamera,
            long utteranceId,
            float utteranceElapsed,
            float headLagYaw,
            float headLagPitch)
        {
            if (drawKey == 0) return;
            double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            var cue = new CharacterPerfCue
            {
                StampWall = now,
                MoodCode = moodCode,
                SpeechEnergy = speechEnergy,
                ActingGain = actingGain,
                PainPulse = painPulse,
                Fatigue = fatigue,
                BlinkTrigger = blinkTrigger,
                IsSpeaking = isSpeaking,
                IsListener = isListener,
                HasTargetWorld = hasTargetWorld && float.IsFinite(tx) && float.IsFinite(ty) && float.IsFinite(tz),
                TargetWorldPos = new Vector3(tx, ty, tz),
                TargetIsCamera = targetIsCamera,
                UtteranceId = utteranceId,
                UtteranceElapsed = utteranceElapsed,
                HeadLagYaw = float.IsFinite(headLagYaw) ? headLagYaw : 0f,
                HeadLagPitch = float.IsFinite(headLagPitch) ? headLagPitch : 0f,
            };
            long baseKey = drawKey & ~HiddenHatKeyBit;
            WorldCues[baseKey] = cue;
            if (WorldCues.Count > 512)
                PruneStale(now);
            System.Threading.Interlocked.Increment(ref WorldCuesReceived);
        }

        public static void SetPortraitCue(
            long drawKey,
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
            float studioHeadRoll)
        {
            double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            var cue = new PortraitPerfCue
            {
                StampWall = now,
                DrawKey = drawKey,
                MoodCode = moodCode,
                SpeechEnergy = speechEnergy,
                ActingGain = actingGain,
                PainPulse = painPulse,
                BlinkTrigger = blinkTrigger,
                IsSpeaking = isSpeaking,
                IsNarrator = isNarrator,
                IsCameraLook = isCameraLook,
                UtteranceId = utteranceId,
                UtteranceElapsed = utteranceElapsed,
                StudioHeadYaw = float.IsFinite(studioHeadYaw) ? studioHeadYaw : 0f,
                StudioHeadPitch = float.IsFinite(studioHeadPitch) ? studioHeadPitch : 0f,
                StudioHeadRoll = float.IsFinite(studioHeadRoll) ? studioHeadRoll : 0f,
            };
            lock (PortraitLock) _portraitCue = cue;
            System.Threading.Interlocked.Increment(ref PortraitCuesReceived);
        }

        internal static bool TryGetCharacterCue(long rawKey, double nowWall, out CharacterPerfCue cue)
        {
            cue = default;
            if (!LivingEyesRuntime.PerformanceLinkOn || rawKey == 0) return false;
            long baseKey = rawKey & ~HiddenHatKeyBit;
            if (WorldCues.TryGetValue(baseKey, out var c) && (nowWall - c.StampWall) <= 0.35)
            {
                cue = c;
                return true;
            }
            return false;
        }

        internal static bool TryGetPortraitCue(long rawKey, double nowWall, out PortraitPerfCue cue)
        {
            cue = default;
            if (!LivingEyesRuntime.PerformanceLinkOn || rawKey == 0) return false;
            PortraitPerfCue p;
            lock (PortraitLock) p = _portraitCue;
            if (p.DrawKey == 0 || (nowWall - p.StampWall) > 0.35) return false;
            long baseRaw = rawKey & ~HiddenHatKeyBit;
            long baseCue = p.DrawKey & ~HiddenHatKeyBit;
            if (p.DrawKey == rawKey || baseCue == baseRaw)
            {
                cue = p;
                return true;
            }
            return false;
        }

        static void PruneStale(double nowWall)
        {
            foreach (var kv in WorldCues)
            {
                if (nowWall - kv.Value.StampWall > 1.5)
                    WorldCues.TryRemove(kv.Key, out _);
            }
        }
    }

    internal static unsafe class LivingEyesRuntime
    {
        public static readonly string Version = typeof(LivingEyesRuntime).Assembly.GetName().Version.ToString(3);

        // Live runtime controls
        public static bool On = true;
        public static bool PerformanceLinkOn = true;
        public static string ActivePreset = "realistic";
        public static EyePresetTuning Preset;
        public static float GazeGain = 1.0f;
        public static float BlinkGain = 1.0f;
        public static bool RagdollCloseEyes = true;
        public static bool CameraGlances = true;
        public static bool NaturalQuirks = false;
        public static float GlobalCrossDeg = 0f;
        public static float GlobalLazyDeg = 0f;
        public static float GlobalDroop = 0f;

        // Telemetry
        public static long MeshesRigged;
        public static long EyeballVertsRigged;
        public static long EyelidVertsRigged;
        public static long MeshesSkipped;
        public static long CharactersStepped;
        public static long PortraitsSynced;
        public static long PerfCuesApplied;
        public static long PortraitPerfApplied;
        public static long MorphedAssetsBound;
        public static long ClosedEyesActive;
        public static long LeafClothYielded;
        public static float LastGameSpeed = 1.0f;
        public static double UsAvg, UsMax;
        public static string LastError = "";

        static GameHost _host;
        static bool _hasHostSnapshot;
        static readonly HashSet<long> ClosedEyeKeys = new(128);
        static CharacterEyeController _portraitEyeCtrl;
        static long _portraitEyeKey;
        static double _portraitEyeLastWall = double.NaN;

        // Keyed by (normalized path or filename, skeleton BoneCount) so meshes shared across different
        // skeleton bone counts (e.g. 28-bone female vs 30-bone male) NEVER overwrite each other!
        static readonly ConcurrentDictionary<(string Key, int BoneCount), EyeRigMetadata> RigByPath = new();
        static readonly ConditionalWeakTable<CharacterAsset, EyeRigMetadata> AssetRigCache = new();
        static readonly ConditionalWeakTable<CharacterAsset, MorphedEyeCenters> AssetMorphedCenters = new();
        static readonly ConditionalWeakTable<object, CharEyeState> CharStates = new();
        static readonly List<WeakReference<CharEyeState>> RecentStates = new();
        static readonly object RecentLock = new();

        const int MaxHeadPeers = 128;
        struct HeadPeer
        {
            public int KeyHash;
            public Vector3 Pos;
            public double Stamp;
        }
        static readonly HeadPeer[] Peers = new HeadPeer[MaxHeadPeers];
        static int _peerCursor;
        static Vector3 _lastCameraEye;
        static double _lastCameraStamp = -100.0;

        static Func<CharacterRenderer, double> _gMotionSeconds;
        static Func<CharacterRenderer, Array> _gLive;
        static Func<CharacterRenderer, int> _gLiveCount;
        static Func<CharacterRenderer, Matrix4x4[]> _gPortraitBones;
        static Func<CharacterRenderer, Transient> _gBones;
        static Func<CharacterRenderer, Transient> _gPrevBones;
        static Func<Array, int, long> _gLiveKeyAt;
        static Func<Array, int, CharacterAsset> _gLiveAssetAt;
        static Func<Array, int, int> _gLiveBoneBaseAt;
        static Func<Array, int, Matrix4x4> _gLiveWorldAt;
        static Func<Array, int, object> _gLiveStateAt;
        static Func<Array, int, CharacterAnchor?> _gLiveAnchorAt;
        static Func<Array, int, bool> _gLiveUnitMoveAt;
        static Func<object, Matrix4x4[]> _gStateBones;
        static Func<object, long> _gStatePosed;
        static Func<object, bool> _gStateOffScreen;
        static Func<object, object> _gStateRagdoll;
        static Func<object, object> _gPreparedMesh;
        static Func<object, PreparedPart[]> _gPreparedParts;
        static bool _bound;

        static LivingEyesRuntime()
        {
            ApplyPreset("realistic");
        }

        public static void ApplyPreset(string name)
        {
            string norm = (name ?? "realistic").Trim().ToLowerInvariant();
            if (norm != "subtle" && norm != "realistic" && norm != "expressive")
                norm = "realistic";
            ActivePreset = norm;
            Preset = LivingEyesMath.GetPreset(norm);
        }

        public static void ConfigureFromModFolder(string folder)
        {
            try
            {
                if (string.IsNullOrEmpty(folder)) return;
                try
                {
                    KlsSkeleton.SkeletonFits.Load(Path.Combine(folder, "skeleton_fits.json"));
                    LivingEyesShaderHook.FaceConstants = KlsSkeleton.SkeletonFits.Constants();
                }
                catch (Exception ex) { Log.Error("Skeleton placements: " + ex.Message); }
                string cfgPath = Path.Combine(folder, "livingeyes_config.json");
                if (!File.Exists(cfgPath)) return;

                using var doc = JsonDocument.Parse(File.ReadAllText(cfgPath));
                var r = doc.RootElement;
                if (r.TryGetProperty("preset", out var pr) && pr.ValueKind == JsonValueKind.String)
                    ApplyPreset(pr.GetString());
                if (r.TryGetProperty("gaze_gain", out var gg) && gg.TryGetSingle(out var ggv))
                    GazeGain = Math.Clamp(ggv, 0f, 2.5f);
                if (r.TryGetProperty("blink_gain", out var bg) && bg.TryGetSingle(out var bgv))
                    BlinkGain = Math.Clamp(bgv, 0f, 2.0f);
                if (r.TryGetProperty("glass_gain", out var glg) && glg.TryGetSingle(out var glv))
                    LivingEyesShaderHook.GlassGain = Math.Clamp(glv, 0f, 2.0f);
                if (r.TryGetProperty("skeleton_slits", out var slits) &&
                    (slits.ValueKind == JsonValueKind.True || slits.ValueKind == JsonValueKind.False))
                    LivingEyesShaderHook.SkeletonSlits = slits.GetBoolean();
                if (r.TryGetProperty("scorch_glow", out var sg) && sg.TryGetSingle(out var sgv))
                    LivingEyesShaderHook.ScorchGlowGain = Math.Clamp(sgv, 0f, 2.0f);
                if (r.TryGetProperty("red_eye_boost", out var re) && re.TryGetSingle(out var rev))
                    LivingEyesShaderHook.RedEyeBoost = Math.Clamp(rev, 0f, 1.0f);
                if (r.TryGetProperty("ragdoll_close_eyes", out var rc) && (rc.ValueKind == JsonValueKind.True || rc.ValueKind == JsonValueKind.False))
                    RagdollCloseEyes = rc.GetBoolean();
                if (r.TryGetProperty("camera_glances", out var cg) && (cg.ValueKind == JsonValueKind.True || cg.ValueKind == JsonValueKind.False))
                    CameraGlances = cg.GetBoolean();
                if (r.TryGetProperty("natural_quirks", out var nq) && (nq.ValueKind == JsonValueKind.True || nq.ValueKind == JsonValueKind.False))
                    NaturalQuirks = nq.GetBoolean();
            }
            catch (Exception e)
            {
                Log.Error("livingeyes_config.json load failed: " + e.Message);
            }
        }

        public static bool BindInternalAccessors()
        {
            if (_bound) return true;
            try
            {
                var cr = typeof(CharacterRenderer);
                _gMotionSeconds = MakeFieldGetter<CharacterRenderer, double>(NeedField(cr, "_motionSeconds"));
                _gLive = MakeFieldGetter<CharacterRenderer, Array>(NeedField(cr, "_live"));
                _gLiveCount = MakeFieldGetter<CharacterRenderer, int>(NeedField(cr, "_liveCount"));
                _gPortraitBones = MakeFieldGetter<CharacterRenderer, Matrix4x4[]>(NeedField(cr, "_portraitBones"));
                _gBones = MakeFieldGetter<CharacterRenderer, Transient>(NeedField(cr, "_bones"));
                _gPrevBones = MakeFieldGetter<CharacterRenderer, Transient>(NeedField(cr, "_previousBones"));

                var liveType = NeedField(cr, "_live").FieldType.GetElementType() ?? throw new MissingMemberException("Live");
                _gLiveKeyAt = MakeStructArrayFieldGetter<long>(liveType, NeedField(liveType, "Key"));
                _gLiveAssetAt = MakeStructArrayFieldGetter<CharacterAsset>(liveType, NeedField(liveType, "Asset"));
                _gLiveBoneBaseAt = MakeStructArrayFieldGetter<int>(liveType, NeedField(liveType, "BoneBase"));
                _gLiveWorldAt = MakeStructArrayFieldGetter<Matrix4x4>(liveType, NeedField(liveType, "World"));
                _gLiveStateAt = MakeStructArrayFieldGetter<object>(liveType, NeedField(liveType, "State"));
                var fAnchor = AccessTools.Field(liveType, "Anchor");
                if (fAnchor != null) _gLiveAnchorAt = MakeStructArrayFieldGetter<CharacterAnchor?>(liveType, fAnchor);
                var fUnitMove = AccessTools.Field(liveType, "UnitMovement");
                if (fUnitMove != null) _gLiveUnitMoveAt = MakeStructArrayFieldGetter<bool>(liveType, fUnitMove);

                var stateType = AccessTools.Inner(cr, "CharState") ?? throw new MissingMemberException("CharState");
                _gStateBones = MakeObjFieldGetter<Matrix4x4[]>(stateType, NeedField(stateType, "Bones"));
                _gStatePosed = MakeObjFieldGetter<long>(stateType, NeedField(stateType, "Posed"));
                _gStateOffScreen = MakeObjFieldGetter<bool>(stateType, NeedField(stateType, "OffScreen"));
                _gStateRagdoll = MakeObjFieldGetter<object>(stateType, NeedField(stateType, "PosedRagdoll"));

                var cc = typeof(CharacterContent);
                var prepType = AccessTools.Inner(cc, "Prepared") ?? throw new MissingMemberException("CharacterContent.Prepared");
                var prepMeshType = AccessTools.Inner(cc, "PreparedMesh") ?? throw new MissingMemberException("CharacterContent.PreparedMesh");
                var pMesh = AccessTools.Property(prepType, "Mesh") ?? throw new MissingMemberException("Prepared.Mesh");
                var pParts = AccessTools.Property(prepMeshType, "Parts") ?? throw new MissingMemberException("PreparedMesh.Parts");
                _gPreparedMesh = MakeObjPropGetter<object>(prepType, pMesh);
                _gPreparedParts = MakeObjPropGetter<PreparedPart[]>(prepMeshType, pParts);

                _bound = true;
                return true;
            }
            catch (Exception e)
            {
                LastError = e.GetType().Name + ": " + e.Message;
                Log.Error("BindInternalAccessors failed: " + LastError);
                return false;
            }
        }

        static FieldInfo NeedField(Type t, string name) =>
            AccessTools.Field(t, name) ?? throw new MissingFieldException(t.Name + "." + name);

        static string NormalizePathKey(string path)
            => string.IsNullOrEmpty(path) ? "" : path.Replace('\\', '/').Trim().ToLowerInvariant();

        static bool RigFitsPalette(EyeRigMetadata rig, int bc, int palCount)
            => rig != null
            && rig.BoneCount == bc
            && (uint)rig.HeadBoneIndex < (uint)bc
            && (uint)(bc + LivingEyesMath.RawSlotEyeL) < (uint)palCount
            && (uint)(bc + LivingEyesMath.RawSlotEyeR) < (uint)palCount
            && (uint)(bc + LivingEyesMath.RawSlotUpperLidL) < (uint)palCount
            && (uint)(bc + LivingEyesMath.RawSlotUpperLidR) < (uint)palCount
            && (uint)(bc + LivingEyesMath.RawSlotLowerLid) < (uint)palCount;

        // AddMorph supplies the same resolved path that Mesh prepared. Filenames alone
        // collide when two race mods each ship their own human_male.mesh.
        static EyeRigMetadata ResolveAssetRig(CharacterAsset asset)
            => AssetRigCache.TryGetValue(asset, out var rig) && rig.BoneCount == asset.Rig.BoneCount ? rig : null;

        static void WriteRestEyeSlots(Span<Matrix4x4> bones, int bc, int headBone)
        {
            if (bones.Length < bc * 2 || (uint)headBone >= (uint)bc) return;
            Matrix4x4 hm = bones[headBone];
            if (LivingEyesMath.RawSlotEyeL < bc) bones[bc + LivingEyesMath.RawSlotEyeL] = hm;
            if (LivingEyesMath.RawSlotEyeR < bc) bones[bc + LivingEyesMath.RawSlotEyeR] = hm;
            if (LivingEyesMath.RawSlotUpperLidL < bc) bones[bc + LivingEyesMath.RawSlotUpperLidL] = hm;
            if (LivingEyesMath.RawSlotUpperLidR < bc) bones[bc + LivingEyesMath.RawSlotUpperLidR] = hm;
            if (LivingEyesMath.RawSlotLowerLid < bc) bones[bc + LivingEyesMath.RawSlotLowerLid] = hm;
        }

        [ThreadStatic]
        static int _buildRigBoneCount;
        [ThreadStatic]
        static SkeletonRig _buildRig;
        [ThreadStatic]
        static bool _buildRigHasLeafCloth;

        static volatile int _leafProbeState; // 0 = unknown, 1 = absent, 2 = loaded
        static object _leafByRigTable;
        static MethodInfo _leafByRigTryGetValue;
        static FieldInfo _leafExtSegmentsField;

        static bool EnsureLeafProbe()
        {
            // Probe once when character preparation starts, after mod initialization.
            if (_leafProbeState != 0) return _leafProbeState == 2;
            try
            {
                var asms = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < asms.Length; i++)
                {
                    var rigStore = asms[i].GetType("PZA.LEAF.Meitou.Cloth.RigStore", throwOnError: false);
                    if (rigStore == null) continue;
                    var fByRig = rigStore.GetField("ByRig", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    var table = fByRig?.GetValue(null);
                    if (table != null)
                    {
                        var extType = asms[i].GetType("PZA.LEAF.Meitou.Cloth.ExtRig", throwOnError: false);
                        _leafByRigTable = table;
                        _leafByRigTryGetValue = table.GetType().GetMethod("TryGetValue");
                        _leafExtSegmentsField = extType?.GetField("Segments", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    }
                    _leafProbeState = 2;
                    return true;
                }
                _leafProbeState = 1;
            }
            catch { return false; }
            return false;
        }

        // Returns true ONLY when LEAF's ClothChar will drive cloth segments on this rig.
        // LEAF 0.6.16 ClothChar checks bones.Length == ext.Rig.BoneCount (strict equality), so
        // enabling SwayPalette on LEAF-cloth rigs causes ClothChar to refuse every step.
        // LEAF hair/beads/glutes/chest/capes already accept doubled SwayPalette, so LEAF-hair-only
        // rigs keep full Living Eyes blinking and gaze!
        internal static bool HasLeafClothSegments(SkeletonRig rig)
        {
            if (rig == null || rig.BoneCount <= 30) return false;
            if (!EnsureLeafProbe()) return false;
            try
            {
                if (_leafByRigTable != null && _leafByRigTryGetValue != null && _leafExtSegmentsField != null)
                {
                    var args = new object[] { rig, null };
                    if (_leafByRigTryGetValue.Invoke(_leafByRigTable, args) is bool found && found && args[1] != null)
                    {
                        if (_leafExtSegmentsField.GetValue(args[1]) is Array segs)
                            return segs.Length > 0;
                    }
                    return false;
                }
            }
            catch { }

            try
            {
                var byHandle = rig.ByHandle;
                int bc = Math.Min(rig.BoneCount, byHandle?.Length ?? 0);
                for (int b = 30; b < bc; b++)
                {
                    string name = byHandle[b]?.Name;
                    if (string.IsNullOrEmpty(name)) continue;
                    if (name.StartsWith("LEAF_cloth_", StringComparison.OrdinalIgnoreCase)
                        || (name.StartsWith("LEAF_chain_", StringComparison.OrdinalIgnoreCase)
                            && !name.StartsWith("LEAF_chain_okr_", StringComparison.OrdinalIgnoreCase)))
                        return true;
                }
            }
            catch { }
            return false;
        }

        // Runs at Priority.Last after LEAF's BodyRigPostfix so we see the final extended rig bone count (e.g. 63).
        public static void BodyRigPostfix(SkeletonRig __result)
        {
            _buildRigBoneCount = __result != null ? __result.BoneCount : 0;
            _buildRig = __result;
            _buildRigHasLeafCloth = HasLeafClothSegments(__result);
        }

        public static Exception BuildFinalizer(Exception __exception)
        {
            _buildRigBoneCount = 0;
            _buildRig = null;
            _buildRigHasLeafCloth = false;
            return __exception;
        }

        // Runs at Priority.Last after LEAF's R2 Mesh prefix. LEAF reduces non-cloth meshes (including the body mesh)
        // back to ext.Nb (30) to share the 30-bone body copy, which would make a 63-bone LEAF wearer read Bank-1 eye
        // slots 36/41/49/52/57 right out of LEAF's cloth bones [30..62]!
        // - For LEAF-cloth wearers: isolate on boneCount=255 (strictly Bank-0, >124 and >TimeLightBounce's 126) so
        //   SwayPalette stays off and LEAF ClothChar runs with zero refused frames.
        // - For LEAF-hair/beads/glutes-only wearers: restore boneCount=rigBc so eye Bank-1 slots sit safely past all
        //   LEAF hair bones and both LEAF hair and Living Eyes run at 100%!
        public static void MeshPrefix(string path, ref int? boneCount, bool icon, bool worn, GearSway.Bake? sway)
        {
            if (worn || icon || sway.HasValue) return;
            int rigBc = _buildRigBoneCount;
            if (rigBc <= 30 || !boneCount.HasValue) return;
            if (string.IsNullOrEmpty(path) || LivingEyesMath.IsExcludedMeshPath(path)) return;
            if (_buildRigHasLeafCloth)
            {
                boneCount = 255;
                return;
            }
            if (boneCount.Value > 30) return;
            boneCount = rigBc;
        }

        public static void BuildAssetPostfix(CharacterAsset __result)
        {
            if (__result == null || __result.Animal || __result.IsIcon || __result.Rig == null) return;
            if (ReferenceEquals(_buildRig, __result.Rig) ? _buildRigHasLeafCloth : HasLeafClothSegments(__result.Rig))
            {
                System.Threading.Interlocked.Increment(ref LeafClothYielded);
                return;
            }
            int bc = __result.Rig.BoneCount;
            if (bc >= 28 && bc <= LivingEyesMath.MaxSupportedRigBones)
                __result.SwayPalette = true;
        }

        public static void PrepareMeshPostfix(
            string path,
            int? boneCount,
            bool icon,
            bool worn,
            GearSway.Bake? sway,
            object __result)
        {
            try
            {
                if (!_bound || __result == null || !boneCount.HasValue || icon || worn || sway.HasValue) return;
                int bc = boneCount.Value;
                if (bc < 28 || bc > LivingEyesMath.MaxSupportedRigBones) return;
                if (LivingEyesMath.IsExcludedMeshPath(path)) return;

                var prepMesh = _gPreparedMesh(__result);
                if (prepMesh == null) return;
                var parts = _gPreparedParts(prepMesh);
                if (parts == null || parts.Length == 0) return;

                EyeRigMetadata bestRig = null;
                for (int pi = 0; pi < parts.Length; pi++)
                {
                    var mp = parts[pi]?.Part;
                    if (mp == null || !mp.Skinned || mp.Vertices == null || mp.Indices == null || mp.Vertices.Length < 400)
                        continue;

                    var src = mp.Vertices;
                    var buf = new EyeVertexData[src.Length];
                    for (int vi = 0; vi < src.Length; vi++)
                    {
                        buf[vi] = new EyeVertexData
                        {
                            Position = src[vi].Position,
                            Normal = src[vi].Normal,
                            Uv = src[vi].Uv,
                            Bones = src[vi].Bones,
                            Weights = src[vi].Weights,
                            MorphSlot = BitConverter.SingleToUInt32Bits(src[vi].Colour.X),
                        };
                    }

                    var rig = LivingEyesMath.AnalyzeAndRigBodyMesh(buf, mp.Indices, bc, path, dryRun: false);
                    if (rig != null)
                    {
                        for (int vi = 0; vi < src.Length; vi++)
                        {
                            src[vi].Bones = buf[vi].Bones;
                            src[vi].Weights = buf[vi].Weights;
                        }
                        bestRig = rig;
                        System.Threading.Interlocked.Increment(ref MeshesRigged);
                        System.Threading.Interlocked.Add(ref EyeballVertsRigged, rig.EyeballVerticesRigged);
                        System.Threading.Interlocked.Add(ref EyelidVertsRigged, rig.UpperLidVerticesRigged + rig.LowerLidVerticesRigged);
                        Log.Info($"Auto-rigged eyes on '{Path.GetFileName(path ?? "")}' bc={bc} kind={rig.Kind} eyeV={rig.EyeballVerticesRigged} lidV={rig.UpperLidVerticesRigged}+{rig.LowerLidVerticesRigged} R={rig.LeftEye.Radius:0.000}");
                        break;
                    }
                }

                if (bestRig != null && !string.IsNullOrEmpty(path))
                {
                    string key = NormalizePathKey(path);
                    RigByPath[(key, bc)] = bestRig;
                }
                else
                {
                    System.Threading.Interlocked.Increment(ref MeshesSkipped);
                }
            }
            catch (Exception e)
            {
                LastError = "PrepareMeshPostfix(" + path + "): " + e.GetType().Name + ": " + e.Message;
                Log.Error(LastError);
            }
        }

        // Harmony Postfix on CharacterContent.AddMorph(CharacterAsset asset, CharacterAppearance c, LoadedMesh body, string bodyPath)
        // Computes each character's exact Kenshi face-slider morphed eyeball sphere centers so eye/lid rotations
        // stay 100% locked inside their real eye sockets regardless of custom face morphs!
        public static void AddMorphPostfix(CharacterAsset asset, CharacterAppearance c, string bodyPath)
        {
            try
            {
                if (asset?.Rig == null || asset.Animal || asset.IsIcon || string.IsNullOrEmpty(bodyPath)) return;
                if (!RigByPath.TryGetValue((NormalizePathKey(bodyPath), asset.Rig.BoneCount), out var rig)) return;
                AssetRigCache.AddOrUpdate(asset, rig);
                if (asset.Morph == null || c == null) return;
                var poses = asset.Morph.Poses;
                if (poses == null) return;

                Vector4[] baseDeltas = poses.Deltas(c.PoseWeights, asset.Morph.CutHorns);
                if (baseDeltas == null || baseDeltas.Length == 0) return;

                LivingEyesMath.ComputeMorphedEyeCenters(rig, baseDeltas, out var leftC, out var rightC);
                AssetMorphedCenters.AddOrUpdate(asset, new MorphedEyeCenters(leftC, rightC));
                System.Threading.Interlocked.Increment(ref MorphedAssetsBound);
            }
            catch (Exception e)
            {
                LastError = "AddMorphPostfix: " + e.Message;
            }
        }

        static void GetEyeCenters(CharacterAsset asset, EyeRigMetadata rig, out Vector3 leftC, out Vector3 rightC)
        {
            if (asset != null && AssetMorphedCenters.TryGetValue(asset, out var mc))
            {
                leftC = mc.Left;
                rightC = mc.Right;
                return;
            }
            leftC = rig.LeftEye.Center;
            rightC = rig.RightEye.Center;
        }

        static System.Reflection.FieldInfo _klsWfrHostField;
        static GameHost KlsResolveHost(object inst)
        {
            if (inst is GameHost gh) return gh;
            if (inst == null) return null;
            if (_klsWfrHostField == null)
            {
                foreach (var f in HarmonyLib.AccessTools.GetDeclaredFields(inst.GetType()))
                    if (f.FieldType == typeof(GameHost)) { _klsWfrHostField = f; break; }
            }
            return _klsWfrHostField?.GetValue(inst) as GameHost;
        }
        public static void DrawFramePostfix(object __instance) { DrawFramePostfixHost(KlsResolveHost(__instance)); }
        static void DrawFramePostfixHost(GameHost __instance)
        {
            if (__instance != null) _host = __instance;
        }

        static bool _drawKeyBound;
        static readonly object _drawKeyLock = new();
        static Func<GameHost, Meitou.Simulation.CharacterId, long> _fnHostDrawKey;

        static long DrawKeyCompat(GameHost host, Meitou.Simulation.CharacterId id)
        {
            if (host == null) return 0L;
            if (!_drawKeyBound)
            {
                lock (_drawKeyLock)
                {
                    if (!_drawKeyBound)
                    {
                        const BindingFlags bf = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                        var ghType = typeof(GameHost);
                        var fChars = ghType.GetField("Characters", bf);
                        var pChars = ghType.GetProperty("Characters", bf);
                        if (fChars == null && pChars == null)
                        {
                            foreach (var fi in ghType.GetFields(bf))
                            {
                                if (fi.FieldType?.FullName == "Meitou.Game.Host.WorldSync.CharacterFeed")
                                {
                                    fChars = fi;
                                    break;
                                }
                            }
                        }
                        var targetType = fChars?.FieldType ?? pChars?.PropertyType ?? ghType;
                        var mDrawKey = targetType.GetMethod("DrawKey", bf, null, new[] { typeof(Meitou.Simulation.CharacterId) }, null)
                                    ?? ghType.GetMethod("DrawKey", bf, null, new[] { typeof(Meitou.Simulation.CharacterId) }, null);
                        if (mDrawKey != null && mDrawKey.ReturnType == typeof(long))
                        {
                            try
                            {
                                bool viaCharacters = mDrawKey.DeclaringType != ghType && (fChars != null || pChars != null);
                                var dm = new DynamicMethod(
                                    "kls_DrawKeyCompat",
                                    typeof(long),
                                    new[] { typeof(GameHost), typeof(Meitou.Simulation.CharacterId) },
                                    mDrawKey.DeclaringType,
                                    true);
                                var il = dm.GetILGenerator();
                                if (viaCharacters)
                                {
                                    var nonNull = il.DefineLabel();
                                    il.Emit(OpCodes.Ldarg_0);
                                    if (fChars != null)
                                        il.Emit(OpCodes.Ldfld, fChars);
                                    else
                                        il.Emit(OpCodes.Callvirt, pChars.GetGetMethod(true));
                                    il.Emit(OpCodes.Dup);
                                    il.Emit(OpCodes.Brtrue_S, nonNull);
                                    il.Emit(OpCodes.Pop);
                                    il.Emit(OpCodes.Ldc_I8, 0L);
                                    il.Emit(OpCodes.Ret);
                                    il.MarkLabel(nonNull);
                                }
                                else
                                {
                                    il.Emit(OpCodes.Ldarg_0);
                                }
                                il.Emit(OpCodes.Ldarg_1);
                                il.Emit(OpCodes.Callvirt, mDrawKey);
                                il.Emit(OpCodes.Ret);
                                _fnHostDrawKey = (Func<GameHost, Meitou.Simulation.CharacterId, long>)dm.CreateDelegate(
                                    typeof(Func<GameHost, Meitou.Simulation.CharacterId, long>));
                            }
                            catch (Exception e)
                            {
                                LastError = "DrawKeyCompat bind: " + e.Message;
                            }
                        }
                        else if (mDrawKey == null)
                        {
                            LastError = "DrawKeyCompat bind: DrawKey(CharacterId) not found";
                        }
                        _drawKeyBound = true;
                    }
                }
            }
            if (_fnHostDrawKey == null) return 0L;
            try { return _fnHostDrawKey(host, id); }
            catch { return 0L; }
        }

        static object _closedSnapshot;
        static long _closedTick;

        static void RefreshClosedEyeKeys()
        {
            var host = _host;
            var snapshot = RagdollCloseEyes && On ? host?.Session?.CurrentSnapshot : null;
            if (ReferenceEquals(snapshot, _closedSnapshot) && (snapshot == null || snapshot.Tick == _closedTick)) return;
            _closedSnapshot = null;
            ClosedEyeKeys.Clear();
            var chars = snapshot?.Characters;
            _hasHostSnapshot = chars != null;
            if (chars == null) return;
            for (int i = 0; i < chars.Count; i++)
            {
                var c = chars[i];
                if (c == null) continue;
                bool bodyClosed = c.Body is { Unconscious: true }
                    || c.Body is { Coma: true }
                    || c.Body is { Dead: true }
                    || c.Body is { PlayingDead: true };
                bool carried = !c.CarriedBy.IsNone || c.Carry.HasValue;
                // NOTE: Never pass c.Ragdoll != null here; awake crawling/limbless characters (e.g. Torso Squad)
                // and fighters with crippled arms have partial-limb ragdolls while 100% conscious!
                if (LivingEyesMath.ShouldCloseEyes(bodyClosed, carried, c.Down, c.InBed))
                {
                    long dk = DrawKeyCompat(host, c.Id);
                    if (dk != 0L)
                    {
                        ClosedEyeKeys.Add(dk & ~(1L << 56));
                    }
                }
            }
            _closedTick = snapshot.Tick;
            _closedSnapshot = snapshot;
        }

        public static void RecordDrawsPrefix(in ViewConstants view)
        {
            if (view.FogDistance >= 0f && float.IsFinite(view.Eye.X) && float.IsFinite(view.Eye.Y) && float.IsFinite(view.Eye.Z))
            {
                _lastCameraEye = view.Eye;
                _lastCameraStamp = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
            }
        }

        static void SyncPortraitEyeSlots(CharacterRenderer ren, int index, bool useLiveGaze)
        {
            if (!_bound || ren == null || index < 0) return;
            var liveArr = _gLive(ren);
            if (liveArr == null || index >= liveArr.Length || index >= _gLiveCount(ren)) return;
            var asset = _gLiveAssetAt(liveArr, index);
            if (asset == null || asset.Animal || asset.IsIcon || asset.Rig == null) return;
            int bc = asset.Rig.BoneCount;
            int palCount = asset.PaletteCount;
            if (bc < 28 || palCount < bc * 2) return;

            var gpuBuf = _gBones(ren);
            if (gpuBuf.Pointer == null) return;

            var span = new Span<Matrix4x4>((void*)gpuBuf.Pointer, palCount);
            var rig = ResolveAssetRig(asset);
            if (!RigFitsPalette(rig, bc, palCount)) return;
            int headBone = rig.HeadBoneIndex;

            if (On)
            {
                GetEyeCenters(asset, rig, out var leftC, out var rightC);
                float yL = 0f, yR = 0f, pL = -0.02f, pR = -0.02f, bL = 0f, bR = 0f, lowBoost = 0f;
                if (useLiveGaze)
                {
                    long rawKey = _gLiveKeyAt != null ? _gLiveKeyAt(liveArr, index) : 0L;
                    double nowWall = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
                    var stObj = _gLiveStateAt(liveArr, index);
                    CharEyeState eState = null;
                    if (stObj != null) CharStates.TryGetValue(stObj, out eState);

                    if (LivingEyesPerformanceBridge.TryGetPortraitCue(rawKey, nowWall, out var pCue))
                    {
                        float pDt = double.IsNaN(_portraitEyeLastWall)
                            ? (1f / 60f)
                            : Math.Clamp((float)(nowWall - _portraitEyeLastWall), 0.001f, 0.06f);
                        _portraitEyeLastWall = nowWall;
                        long baseKey = rawKey & ~(1L << 56);
                        if (_portraitEyeKey != baseKey)
                        {
                            _portraitEyeKey = baseKey;
                            _portraitEyeCtrl = default;
                            if (eState != null) _portraitEyeCtrl.Quirk = eState.Ctrl.Quirk;
                        }
                        else if (eState != null)
                        {
                            _portraitEyeCtrl.Quirk = eState.Ctrl.Quirk;
                        }

                        uint pSeed = (uint)((baseKey ^ (baseKey >> 32)) ^ (pCue.UtteranceId * 2654435761L));
                        LivingEyesMath.StepPortraitEyePerformance(
                            ref _portraitEyeCtrl,
                            rig,
                            in Preset,
                            pDt,
                            GazeGain,
                            BlinkGain,
                            pCue.MoodCode,
                            pCue.SpeechEnergy,
                            pCue.ActingGain,
                            pCue.PainPulse,
                            pCue.BlinkTrigger,
                            pCue.IsSpeaking,
                            pCue.IsNarrator,
                            pCue.IsCameraLook,
                            pCue.UtteranceId,
                            pCue.UtteranceElapsed,
                            pCue.StudioHeadYaw,
                            pCue.StudioHeadPitch,
                            nowWall,
                            pSeed);

                        yL = _portraitEyeCtrl.YawL;
                        yR = _portraitEyeCtrl.YawR;
                        pL = _portraitEyeCtrl.PitchL;
                        pR = _portraitEyeCtrl.PitchR;
                        bL = _portraitEyeCtrl.BlinkLeft;
                        bR = _portraitEyeCtrl.BlinkRight;
                        lowBoost = _portraitEyeCtrl.LowerLidBoost;
                        System.Threading.Interlocked.Increment(ref PortraitPerfApplied);
                    }
                    else if (eState != null)
                    {
                        yL = eState.Ctrl.YawL;
                        yR = eState.Ctrl.YawR;
                        pL = eState.Ctrl.PitchL;
                        pR = eState.Ctrl.PitchR;
                        bL = eState.Ctrl.BlinkLeft;
                        bR = eState.Ctrl.BlinkRight;
                        lowBoost = eState.Ctrl.LowerLidBoost;
                    }

                    bool portraitClosed = RagdollCloseEyes && (
                        (rawKey != 0L && ClosedEyeKeys.Contains(rawKey & ~(1L << 56)))
                        || (eState != null && eState.Ctrl.RagdollClose > 0.5f));
                    if (portraitClosed)
                    {
                        bL = 1.0f;
                        bR = 1.0f;
                        lowBoost = MathF.Max(lowBoost, 0.28f);
                    }
                }
                LivingEyesMath.ComputeEyeAndLidMatrices(
                    rig, in span[headBone], leftC, rightC,
                    yL, yR, pL, pR, bL, bR, Preset.LidFollowGazeGain,
                    out var mL, out var mR, out var mUpL, out var mUpR, out var mLow,
                    lowerLidBoost: lowBoost);
                int sEyeL = bc + LivingEyesMath.RawSlotEyeL;
                int sEyeR = bc + LivingEyesMath.RawSlotEyeR;
                int sUpL = bc + LivingEyesMath.RawSlotUpperLidL;
                int sUpR = bc + LivingEyesMath.RawSlotUpperLidR;
                int sLow = bc + LivingEyesMath.RawSlotLowerLid;
                if ((uint)sEyeL < (uint)span.Length) span[sEyeL] = mL;
                if ((uint)sEyeR < (uint)span.Length) span[sEyeR] = mR;
                if ((uint)sUpL < (uint)span.Length) span[sUpL] = mUpL;
                if ((uint)sUpR < (uint)span.Length) span[sUpR] = mUpR;
                if ((uint)sLow < (uint)span.Length) span[sLow] = mLow;
            }
            else
            {
                WriteRestEyeSlots(span, bc, headBone);
            }
            System.Threading.Interlocked.Increment(ref PortraitsSynced);
        }

        public static void BeginPortraitPosePostfix(CharacterRenderer __instance, int index)
        {
            try
            {
                SyncPortraitEyeSlots(__instance, index, useLiveGaze: false);
            }
            catch (Exception e)
            {
                LastError = "BeginPortraitPosePostfix: " + e.Message;
            }
        }

        // Runs right BEFORE drawing ANY portrait (including KlsLipSync's live upper-left talking bust AFTER
        // LipSyncRuntime.ApplyStudioSpeechBones rotates the head/neck/spine!), keeping portrait eyeballs 100% locked!
        public static void DrawPortraitHdrPrefix(CharacterRenderer __instance, int index)
        {
            try
            {
                SyncPortraitEyeSlots(__instance, index, useLiveGaze: true);
            }
            catch (Exception e)
            {
                LastError = "DrawPortraitHdrPrefix: " + e.Message;
            }
        }

        // Runs at Priority.Last in CharacterRenderer.Update(Vector3), GUARANTEED AFTER both KlsBodyPhysics.SwayPostfix
        // AND KlsLipSync.CharacterUpdatePostfix! Reads the FINAL already-gazed Head bone matrix directly from the GPU
        // bone palette and writes all 5 Bank-1 virtual eye/lid slots into _bones (and _previousBones + state.Bones).
        public static void CharacterUpdatePostfix(CharacterRenderer __instance)
        {
            long t0 = Stopwatch.GetTimestamp();
            try
            {
                if (!_bound || __instance == null) return;
                var liveArr = _gLive(__instance);
                int liveCount = _gLiveCount(__instance);
                if (liveArr == null || liveCount <= 0) return;
                if (liveCount > liveArr.Length) liveCount = liveArr.Length;

                var bonesTransient = _gBones(__instance);
                nint bonePtr = (nint)bonesTransient.Pointer;
                if (bonePtr == 0) return;

                var prevTransient = _gPrevBones(__instance);
                nint prevPtr = (nint)prevTransient.Pointer;
                bool hasPrev = prevPtr != 0 && prevPtr != bonePtr;

                double nowSim = _gMotionSeconds(__instance);
                double nowWall = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
                RefreshClosedEyeKeys();
                int steppedThisFrame = 0;
                int closedThisFrame = 0;

                for (int i = 0; i < liveCount; i++)
                {
                    try
                    {
                    var asset = _gLiveAssetAt(liveArr, i);
                    if (asset == null || asset.Animal || asset.IsIcon || asset.Rig == null) continue;

                    int bc = asset.Rig.BoneCount;
                    int palCount = asset.PaletteCount;
                    if (bc < 28 || palCount < bc * 2) continue;

                    int boneBase = _gLiveBoneBaseAt(liveArr, i);
                    if (boneBase < 0) continue;

                    var span = new Span<Matrix4x4>((byte*)bonePtr + (long)boneBase * 64, palCount);
                    var prevSpan = hasPrev
                        ? new Span<Matrix4x4>((byte*)prevPtr + (long)boneBase * 64, palCount)
                        : Span<Matrix4x4>.Empty;

                    var rig = ResolveAssetRig(asset);
                    if (!RigFitsPalette(rig, bc, palCount)) continue;
                    int headBone = rig.HeadBoneIndex;

                    // ALWAYS restore our 5 Bank-1 eye/lid slots to the FINAL Head bone first!
                    // Protects 100% against KlsBodyPhysics / GearSway Bank-0->Bank-1 copy (L Toe0Nub / Prop1 / Prop2)!
                    WriteRestEyeSlots(span, bc, headBone);
                    if (hasPrev) WriteRestEyeSlots(prevSpan, bc, headBone);

                    var state = _gLiveStateAt(liveArr, i);
                    var sBones = state != null ? _gStateBones(state) : null;
                    if (sBones != null && sBones.Length >= bc * 2)
                        WriteRestEyeSlots(sBones, bc, headBone);

                    if (!On || state == null) continue;
                    if (_gStateOffScreen(state)) continue;

                    var eState = CharStates.GetValue(state, static _ =>
                    {
                        var s = new CharEyeState();
                        lock (RecentLock)
                        {
                            if (RecentStates.Count > 256)
                                RecentStates.RemoveAll(wr => !wr.TryGetTarget(out CharEyeState _));
                            RecentStates.Add(new WeakReference<CharEyeState>(s));
                        }
                        return s;
                    });

                    long posed = _gStatePosed(state);
                    bool snap = posed < 0 || double.IsNaN(eState.LastMotionSec) || double.IsNaN(eState.LastWallSec);
                    float simDt = snap ? 0.016f : (float)(nowSim - eState.LastMotionSec);
                    float wallDt = snap ? 0.016f : (float)(nowWall - eState.LastWallSec);
                    eState.LastMotionSec = nowSim;
                    eState.LastWallSec = nowWall;
                    eState.LastPosed = posed;

                    float dt = LivingEyesMath.ComputeEffectiveEyeDt(simDt, wallDt, out float gameSpeed);
                    if (gameSpeed > 0.01f)
                        LastGameSpeed = LastGameSpeed * 0.90f + gameSpeed * 0.10f;
                    eState.Kind = rig.Kind;
                    if (string.IsNullOrEmpty(eState.CharName))
                    {
                        eState.CharName = asset.Appearance?.Character?.Name ?? "";
                        eState.RaceName = asset.Appearance?.Race?.Name ?? "";
                    }

                    GetEyeCenters(asset, rig, out var leftC, out var rightC);

                    Matrix4x4 world = _gLiveWorldAt(liveArr, i);
                    Matrix4x4 headSkin = span[headBone];
                    Matrix4x4 headWorld = headSkin * world;

                    Vector3 eyeMidLocal = 0.5f * (leftC + rightC);
                    Vector3 headPos = Vector3.Transform(eyeMidLocal, headWorld);
                    eState.LastHeadWorld = headPos;

                    Vector3 fwd = Vector3.TransformNormal(Vector3.UnitZ, headWorld);
                    Vector3 up = Vector3.TransformNormal(Vector3.UnitY, headWorld);
                    if (fwd.LengthSquared() < 1e-6f || up.LengthSquared() < 1e-6f) continue;
                    fwd = Vector3.Normalize(fwd);
                    up = Vector3.Normalize(up);
                    Vector3 left = Vector3.Cross(up, fwd);
                    if (left.LengthSquared() < 1e-6f) continue;
                    left = Vector3.Normalize(left);
                    up = Vector3.Cross(fwd, left);

                    int selfHash = RuntimeHelpers.GetHashCode(state);
                    int slot = (System.Threading.Interlocked.Increment(ref _peerCursor) & (MaxHeadPeers - 1));
                    Peers[slot] = new HeadPeer { KeyHash = selfHash, Pos = headPos, Stamp = nowWall };

                    bool hasTarget = false;
                    Vector3 targetPos = Vector3.Zero;

                    long rawKey = _gLiveKeyAt != null ? _gLiveKeyAt(liveArr, i) : 0L;
                    bool hasPerf = LivingEyesPerformanceBridge.TryGetCharacterCue(rawKey, nowWall, out var perfCue);

                    if (eState.ForcedLookTimer > 0f)
                    {
                        eState.ForcedLookTimer -= dt;
                        if (eState.ForcedCamera) { hasTarget = true; targetPos = _lastCameraEye; }
                    }
                    else if (hasPerf && perfCue.HasTargetWorld)
                    {
                        // Priority 1: Exact KlsLipSync conversational target (addressee, speaker, or confessional camera)!
                        hasTarget = true;
                        targetPos = perfCue.TargetWorldPos;
                    }
                    else
                    {
                        float bestScore = float.MaxValue;
                        for (int pi = 0; pi < MaxHeadPeers; pi++)
                        {
                            var peer = Peers[pi];
                            if (peer.KeyHash == 0 || peer.KeyHash == selfHash) continue;
                            if (Math.Abs(nowWall - peer.Stamp) > 0.45) continue;
                            Vector3 d = peer.Pos - headPos;
                            float d2 = d.LengthSquared();
                            if (d2 < 2.5f || d2 > 6400f) continue;
                            float invD = 1f / MathF.Sqrt(d2);
                            float cosA = Vector3.Dot(d, fwd) * invD;
                            if (cosA < 0.42f || MathF.Abs(d.Y) > 12f) continue;
                            float sc = d2 * (1.35f - cosA);
                            if (sc < bestScore) { bestScore = sc; targetPos = peer.Pos; hasTarget = true; }
                        }

                        if (!hasTarget && CameraGlances)
                        {
                            double camAge = nowWall - _lastCameraStamp;
                            if (camAge < 0.5)
                            {
                                Vector3 dc = _lastCameraEye - headPos;
                                float c2 = dc.LengthSquared();
                                if (c2 > 4f && c2 < 1444f)
                                {
                                    float cosC = Vector3.Dot(dc, fwd) / MathF.Sqrt(c2);
                                    if (cosC > 0.55f) { hasTarget = true; targetPos = _lastCameraEye; }
                                }
                            }
                        }
                    }

                    bool isCarriedAnchor = _gLiveAnchorAt != null && _gLiveAnchorAt(liveArr, i).HasValue;
                    bool isInBed = _gLiveUnitMoveAt != null && _gLiveUnitMoveAt(liveArr, i);
                    bool isSimClosed = rawKey != 0L && ClosedEyeKeys.Contains(rawKey & ~(1L << 56));
                    // Only use PosedRagdoll fallback when no simulation snapshot is available (avoids closing eyes on
                    // awake crawling Torso Squad characters or crippled-arm fighters with partial-limb ragdolls!).
                    bool isRagdollFallback = !_hasHostSnapshot && _gStateRagdoll(state) != null;
                    bool forceClosed = isSimClosed || isCarriedAnchor || isInBed || isRagdollFallback;
                    if (forceClosed && RagdollCloseEyes) closedThisFrame++;
                    uint seed = (uint)(selfHash ^ (eState.CharName?.GetHashCode() ?? 0));

                    LivingEyesMath.StepController(
                        ref eState.Ctrl,
                        rig,
                        in Preset,
                        dt,
                        GazeGain,
                        BlinkGain,
                        hasTarget,
                        headPos,
                        fwd,
                        up,
                        left,
                        targetPos,
                        forceClosed,
                        RagdollCloseEyes,
                        seed,
                        NaturalQuirks,
                        GlobalCrossDeg,
                        GlobalLazyDeg,
                        GlobalDroop,
                        gameSpeed);

                    float yawL = eState.Ctrl.YawL, yawR = eState.Ctrl.YawR;
                    float pitchL = eState.Ctrl.PitchL, pitchR = eState.Ctrl.PitchR;
                    float blkL = eState.Ctrl.BlinkLeft, blkR = eState.Ctrl.BlinkRight;
                    float wantLowBoost = eState.Ctrl.RagdollClose > 0.05f ? 0.28f * eState.Ctrl.RagdollClose : 0f;

                    if (hasPerf && eState.Ctrl.RagdollClose < 0.5f)
                    {
                        var emo = LivingEyesMath.ComputeEmotionalEyeActing(
                            perfCue.MoodCode,
                            perfCue.SpeechEnergy,
                            perfCue.ActingGain,
                            perfCue.PainPulse,
                            perfCue.Fatigue,
                            perfCue.IsSpeaking,
                            perfCue.IsListener,
                            nowWall,
                            seed,
                            perfCue.UtteranceElapsed);

                        // StepController already points geometrically from the current mid-turn head directly into TargetWorldPos!
                        // Only apply HeadLagYaw/Pitch when no 3D TargetWorldPos is active, and soften emo lateral drift during eye contact.
                        float leadYaw = perfCue.HasTargetWorld ? 0f : Math.Clamp(perfCue.HeadLagYaw * 0.78f, -0.24f, 0.24f);
                        float leadPitch = perfCue.HasTargetWorld ? 0f : Math.Clamp(perfCue.HeadLagPitch * 0.65f, -0.14f, 0.14f);
                        float emoYawScale = (perfCue.HasTargetWorld && (perfCue.IsSpeaking || perfCue.IsListener)) ? 0.35f : 1.0f;
                        float clampY = rig.MaxYawRad * 1.45f;
                        float clampP = rig.MaxPitchRad * 1.45f;
                        yawL = Math.Clamp(yawL + leadYaw + emo.AddYaw * emoYawScale, -clampY, clampY);
                        yawR = Math.Clamp(yawR + leadYaw + emo.AddYaw * emoYawScale, -clampY, clampY);
                        pitchL = Math.Clamp(pitchL + leadPitch + emo.AddPitch, -clampP, clampP);
                        pitchR = Math.Clamp(pitchR + leadPitch + emo.AddPitch, -clampP, clampP);

                        // Sync LipSync scripted blink into 3D bone eyelids (single clean blink, zero double-blink!)
                        if (perfCue.BlinkTrigger > 0.35f && eState.ForcedBlinkTimer <= 0f && eState.Ctrl.BlinkTimer < 0f)
                            eState.ForcedBlinkTimer = 0.22f;

                        // Layer emotional 3D upper lids & Duchenne/glare lower lid!
                        blkL = emo.UpperLidL >= 0f
                            ? MathF.Max(blkL, emo.UpperLidL)
                            : Math.Clamp(blkL + emo.UpperLidL * (1f - MathF.Max(0f, blkL)), -0.25f, 1.06f);
                        blkR = emo.UpperLidR >= 0f
                            ? MathF.Max(blkR, emo.UpperLidR)
                            : Math.Clamp(blkR + emo.UpperLidR * (1f - MathF.Max(0f, blkR)), -0.25f, 1.06f);
                        wantLowBoost = emo.LowerLidBoost;
                        System.Threading.Interlocked.Increment(ref PerfCuesApplied);
                    }
                    if (eState.Ctrl.RagdollClose >= 0.99f)
                        eState.Ctrl.LowerLidBoost = MathF.Max(eState.Ctrl.LowerLidBoost, wantLowBoost);
                    else
                        eState.Ctrl.LowerLidBoost += (wantLowBoost - eState.Ctrl.LowerLidBoost) * (1f - MathF.Exp(-12f * dt));

                    if (eState.ForcedLookTimer > 0f && !eState.ForcedCamera)
                    {
                        yawL = yawR = eState.ForcedYaw;
                        pitchL = pitchR = eState.ForcedPitch;
                    }
                    if (eState.ForcedBlinkTimer > 0f)
                    {
                        eState.ForcedBlinkTimer -= dt;
                        float u = 1f - Math.Clamp(eState.ForcedBlinkTimer / 0.26f, 0f, 1f);
                        float fb = LivingEyesMath.EvaluateBlinkEnvelope(u);
                        blkL = MathF.Max(blkL, fb);
                        blkR = MathF.Max(blkR, fb);
                    }

                    // Both palettes use the same eye pose with a different head transform.
                    LivingEyesMath.ComputeLocalEyeAndLidMatrices(rig, leftC, rightC,
                        yawL, yawR, pitchL, pitchR, blkL, blkR, Preset.LidFollowGazeGain,
                        out var eyeL, out var eyeR, out var upL, out var upR, out var low,
                        lowerLidBoost: eState.Ctrl.LowerLidBoost);

                    int sEyeL = bc + LivingEyesMath.RawSlotEyeL;
                    int sEyeR = bc + LivingEyesMath.RawSlotEyeR;
                    int sUpL = bc + LivingEyesMath.RawSlotUpperLidL;
                    int sUpR = bc + LivingEyesMath.RawSlotUpperLidR;
                    int sLow = bc + LivingEyesMath.RawSlotLowerLid;
                    // RigFitsPalette checked all five indices before we touched either buffer.
                    span[sEyeL] = eyeL * headSkin;
                    span[sEyeR] = eyeR * headSkin;
                    span[sUpL] = upL * headSkin;
                    span[sUpR] = upR * headSkin;
                    span[sLow] = low * headSkin;
                    if (hasPrev)
                    {
                        var prevHead = prevSpan[headBone];
                        prevSpan[sEyeL] = eyeL * prevHead;
                        prevSpan[sEyeR] = eyeR * prevHead;
                        prevSpan[sUpL] = upL * prevHead;
                        prevSpan[sUpR] = upR * prevHead;
                        prevSpan[sLow] = low * prevHead;
                    }
                    if (sBones != null && sBones.Length >= bc * 2)
                    {
                        sBones[sEyeL] = span[sEyeL];
                        sBones[sEyeR] = span[sEyeR];
                        sBones[sUpL] = span[sUpL];
                        sBones[sUpR] = span[sUpR];
                        sBones[sLow] = span[sLow];
                    }

                    steppedThisFrame++;
                    }
                    catch (Exception ex)
                    {
                        LastError = "CharacterUpdatePostfix: " + ex.GetType().Name + ": " + ex.Message;
                    }
                }

                ClosedEyesActive = closedThisFrame;
                if (steppedThisFrame > 0)
                {
                    System.Threading.Interlocked.Add(ref CharactersStepped, steppedThisFrame);
                    double us = (Stopwatch.GetTimestamp() - t0) * 1_000_000.0 / Stopwatch.Frequency;
                    UsAvg = UsAvg == 0.0 ? us : UsAvg * 0.98 + us * 0.02;
                    if (us > UsMax) UsMax = us;
                }
            }
            catch (Exception e)
            {
                LastError = "CharacterUpdatePostfix: " + e.GetType().Name + ": " + e.Message;
            }
        }

        public static int SetQuirkOnCharacters(string targetFilter, EyeQuirkKind kind, float intensity = 1.0f)
        {
            int n = 0;
            bool all = string.IsNullOrEmpty(targetFilter) || targetFilter.Equals("all", StringComparison.OrdinalIgnoreCase);
            var qp = LivingEyesMath.BuildQuirkParams(kind, intensity);
            lock (RecentLock)
            {
                for (int i = 0; i < RecentStates.Count; i++)
                {
                    if (!RecentStates[i].TryGetTarget(out var st)) continue;
                    if (!all && (st.CharName == null || st.CharName.IndexOf(targetFilter, StringComparison.OrdinalIgnoreCase) < 0))
                        continue;
                    st.Ctrl.Quirk = qp;
                    n++;
                }
            }
            return n;
        }

        public static int TriggerTestAll(string mode)
        {
            int n = 0;
            lock (RecentLock)
            {
                for (int i = 0; i < RecentStates.Count; i++)
                {
                    if (!RecentStates[i].TryGetTarget(out var st)) continue;
                    if (mode == "blink") { st.ForcedBlinkTimer = 0.26f; n++; }
                    else if (mode == "left") { st.ForcedLookTimer = 2.5f; st.ForcedCamera = false; st.ForcedYaw = 0.36f; st.ForcedPitch = 0f; n++; }
                    else if (mode == "right") { st.ForcedLookTimer = 2.5f; st.ForcedCamera = false; st.ForcedYaw = -0.36f; st.ForcedPitch = 0f; n++; }
                    else if (mode == "camera") { st.ForcedLookTimer = 4.0f; st.ForcedCamera = true; n++; }
                }
            }
            return n;
        }

        public static string BuildInspectReport(string filter)
        {
            var lines = new List<string>();
            lock (RecentLock)
            {
                for (int i = 0; i < RecentStates.Count; i++)
                {
                    if (!RecentStates[i].TryGetTarget(out var st)) continue;
                    if (!string.IsNullOrEmpty(filter) && (st.CharName == null || st.CharName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0))
                        continue;
                    float yL = st.Ctrl.YawL * (180f / MathF.PI), yR = st.Ctrl.YawR * (180f / MathF.PI);
                    lines.Add($"{st.CharName} ({st.RaceName}/{st.Kind}) quirk={st.Ctrl.Quirk.Kind}: yaw=({yL:+0.0;-0.0},{yR:+0.0;-0.0})deg blk=({st.Ctrl.BlinkLeft:0.00},{st.Ctrl.BlinkRight:0.00})");
                    if (lines.Count >= 12) break;
                }
            }
            return lines.Count > 0 ? string.Join("\n", lines) : "No tracked eye characters match.";
        }

        public static string BuildStatusJson()
        {
            return JsonSerializer.Serialize(new
            {
                ok = true,
                version = Version,
                on = On,
                preset = ActivePreset,
                gaze_gain = GazeGain,
                blink_gain = BlinkGain,
                natural_quirks = NaturalQuirks,
                global_cross_deg = GlobalCrossDeg,
                global_lazy_deg = GlobalLazyDeg,
                global_droop = GlobalDroop,
                ragdoll_close = RagdollCloseEyes,
                camera_glances = CameraGlances,
                shader_patched = LivingEyesShaderHook.FragmentPatched,
                skeleton_slits = LivingEyesShaderHook.SkeletonSlits,
                red_eye_boost = LivingEyesShaderHook.RedEyeBoost,
                meshes_rigged = MeshesRigged,
                eyeball_verts = EyeballVertsRigged,
                eyelid_verts = EyelidVertsRigged,
                meshes_skipped = MeshesSkipped,
                morphed_assets = MorphedAssetsBound,
                closed_eyes = ClosedEyesActive,
                leaf_detected = _leafProbeState == 2,
                leaf_cloth_yielded = LeafClothYielded,
                game_speed = Math.Round(LastGameSpeed, 2),
                stepped = CharactersStepped,
                portraits = PortraitsSynced,
                perf_link = PerformanceLinkOn,
                world_cues = PerfCuesApplied,
                portrait_cues = PortraitPerfApplied,
                us_avg = Math.Round(UsAvg, 2),
                us_max = Math.Round(UsMax, 2),
                error = LastError,
            });
        }

        static Func<TObj, TField> MakeFieldGetter<TObj, TField>(FieldInfo fi)
        {
            var dm = new DynamicMethod("get_" + fi.Name, typeof(TField), new[] { typeof(TObj) }, fi.DeclaringType, true);
            var il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, fi);
            il.Emit(OpCodes.Ret);
            return (Func<TObj, TField>)dm.CreateDelegate(typeof(Func<TObj, TField>));
        }

        static Func<object, TField> MakeObjFieldGetter<TField>(Type ownerType, FieldInfo fi)
        {
            var dm = new DynamicMethod("oget_" + fi.Name, typeof(TField), new[] { typeof(object) }, ownerType, true);
            var il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, ownerType);
            il.Emit(OpCodes.Ldfld, fi);
            il.Emit(OpCodes.Ret);
            return (Func<object, TField>)dm.CreateDelegate(typeof(Func<object, TField>));
        }

        static Func<object, TProp> MakeObjPropGetter<TProp>(Type ownerType, PropertyInfo pi)
        {
            var dm = new DynamicMethod("pget_" + pi.Name, typeof(TProp), new[] { typeof(object) }, ownerType, true);
            var il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, ownerType);
            il.Emit(OpCodes.Callvirt, pi.GetGetMethod(true));
            il.Emit(OpCodes.Ret);
            return (Func<object, TProp>)dm.CreateDelegate(typeof(Func<object, TProp>));
        }

        static Func<Array, int, TField> MakeStructArrayFieldGetter<TField>(Type elemType, FieldInfo fi)
        {
            var dm = new DynamicMethod("aget_" + fi.Name, typeof(TField), new[] { typeof(Array), typeof(int) }, elemType, true);
            var il = dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Castclass, elemType.MakeArrayType());
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldelema, elemType);
            il.Emit(OpCodes.Ldfld, fi);
            il.Emit(OpCodes.Ret);
            return (Func<Array, int, TField>)dm.CreateDelegate(typeof(Func<Array, int, TField>));
        }
    }
}
