// Offline unit + quirk kinematics + speed scaling + real-Kenshi-mesh + real-MeitouClient-GLSL verification suite for KLS Living Eyes 0.3.1.
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Text;
using KlsLivingEyes;

internal static class Program
{
    const string KenshiData = @"G:\SteamLibrary\steamapps\common\Kenshi\data";
    const string MeitouCharShaders = @"c:\Users\PatrickMcKee\Documents\Dev-Fun\MeitouClient\src\Meitou.Game\Rendering\Characters\CharacterShaders.cs";

    static int _passed, _failed;

    static void Check(bool cond, string msg)
    {
        if (cond) { _passed++; Console.WriteLine("  [PASS] " + msg); }
        else { _failed++; Console.Error.WriteLine("  [FAIL] " + msg); }
    }

    static int Main()
    {
        Console.WriteLine("=== KLS Living Eyes Verification Suite ===");

        TestBank1SlotDisjointness();
        TestBlinkAndSaccadeKinematics();
        TestWastelandEyeQuirks();
        TestMorphAndPoseRegressions();
        TestShaderHookAgainstRealMeitouClient();
        TestRealKenshiRaceMeshes();

        Console.WriteLine($"\nSummary: {_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    static void TestMorphAndPoseRegressions()
    {
        Check(LivingEyesMath.IsExcludedMeshPath(@"cache\meitou\chest.mesh")
            && LivingEyesMath.IsExcludedMeshPath("body.LEAFBODY.1.mesh"), "Skip generated LEAF meshes before rigging");
        var rig = CreateTestHumanoidRig();
        var center = rig.LeftEye.Center;
        var shift = new Vector3(0.28f, -0.17f, 0.09f);
        var deltas = new Vector4[64];
        rig.LeftEyeVerts = new (Vector3, int)[64];
        for (int i = 0; i < deltas.Length; i++)
        {
            var dir = Vector3.Normalize(new Vector3(MathF.Cos(i), MathF.Sin(i), 0.1f + i * 0.03f));
            var offset = rig.LeftEye.Radius * dir;
            rig.LeftEyeVerts[i] = (center + offset, i + 1);
            deltas[i] = new Vector4(shift + 0.65f * offset, 0f);
        }
        LivingEyesMath.ComputeMorphedEyeCenters(rig, deltas, out var fitL, out var fitR);
        Check(Vector3.Distance(fitL, center + shift) < 0.0001f && fitR == rig.RightEye.Center,
            "Scaled and shifted dome preserves its pivot independently of the other eye");
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++)
            LivingEyesMath.ComputeMorphedEyeCenters(rig, deltas, out _, out _);
        Check(GC.GetAllocatedBytesForCurrentThread() == before, "64-vertex eye refits allocate no managed memory");
        Array.Fill(deltas, new Vector4(float.MaxValue, 1, 1, 0));
        LivingEyesMath.ComputeMorphedEyeCenters(rig, deltas, out fitL, out _);
        Check(fitL == center, "Overflowing dome deltas fall back to the bind pivot");
        var translate = new Vector3(0f, 0f, 0.02f);
        bool matches = true;
        foreach (float yaw in new[] { -0.43f, 0f, 0.32f })
        {
            var rot = Matrix4x4.CreateRotationX(0.53f) * Matrix4x4.CreateRotationY(yaw);
            var reference = Matrix4x4.CreateTranslation(-center) * rot * Matrix4x4.CreateTranslation(center + translate);
            var actual = LivingEyesMath.BuildBindPivotRotation(center, yaw, 0.53f, translate);
            foreach (var pt in new[] { center, center + Vector3.UnitX, center + Vector3.UnitZ })
                matches &= Vector3.Distance(Vector3.Transform(pt, reference), Vector3.Transform(pt, actual)) < 0.00001f;
        }
        Check(matches, "Fast pivot transform matches the original matrix composition for eyes and lids");

        var st = new CharacterEyeController { Initialized = true };
        var preset = LivingEyesMath.GetPreset("realistic");
        void Step(float dt, bool carried) => LivingEyesMath.StepController(
            ref st, rig, in preset, dt, 1, 1, false, Vector3.Zero, Vector3.UnitZ, Vector3.UnitY,
            Vector3.UnitX, Vector3.Zero, carried, true, 42u, allowNaturalQuirks: false);
        Step(0f, true);
        Check(st.BlinkLeft == 1f && st.BlinkRight == 1f, "Already-visible character closes both eyes on paused carry");
        for (int i = 0; i < 60; i++) Step(1f / 60f, false);
        Check(st.RagdollClose < 0.01f, "Awake character releases forced closure after being put down");
    }

    static void TestBank1SlotDisjointness()
    {
        Console.WriteLine("\n[1] Bank-1 Virtual Bone Slot Disjointness (5 Slots)");
        int[] ourSlots =
        {
            LivingEyesMath.RawSlotEyeL,
            LivingEyesMath.RawSlotEyeR,
            LivingEyesMath.RawSlotUpperLidL,
            LivingEyesMath.RawSlotUpperLidR,
            LivingEyesMath.RawSlotLowerLid,
        };
        int[] otherModSlots = { 1, 2, 7, 12, 13, 14, 20, 21 }; // GearSway + KlsBodyPhysics + KlsHairPhysics
        var set = new HashSet<int>(ourSlots);
        Check(set.Count == 5, "All 5 eye/lid Bank-1 slots are unique (22, 19, 6, 27, 11)");
        bool overlap = false;
        foreach (int o in otherModSlots) if (set.Contains(o)) overlap = true;
        Check(!overlap, "Zero overlap with GearSway / KlsBodyPhysics / KlsHairPhysics Bank-1 slots");
        bool fitsFemale = true;
        foreach (int s in ourSlots) if (s >= 28) fitsFemale = false;
        Check(fitsFemale, "All 5 slots < 28 (valid on female_skeleton=28, male_skeleton=30, Hive_Queen=30)");
    }

    static EyeRigMetadata CreateTestHumanoidRig() => new EyeRigMetadata
    {
        Kind = EyeRaceKind.Humanoid,
        LeftEye = new EyeDomeGeometry(new Vector3(0.285f, 18.043f, 0.894f), Vector3.UnitZ, 0.151f, 180),
        RightEye = new EyeDomeGeometry(new Vector3(-0.354f, 18.043f, 0.894f), Vector3.UnitZ, 0.151f, 180),
        HeadBoneIndex = 21, BoneCount = 30,
        SlotEyeL = 52, SlotEyeR = 49, SlotUpperLidL = 36, SlotUpperLidR = 57, SlotLowerLid = 41,
        MaxYawRad = 0.38f, MaxPitchRad = 0.22f, UpperBlinkRad = 0.56f, LowerBlinkRad = 0.12f, BlinkZForward = 0.026f,
    };

    static void TestBlinkAndSaccadeKinematics()
    {
        Console.WriteLine("\n[2] Biomechanical Blink, Saccade, Vergence & Lid-Clearance Kinematics");
        Check(LivingEyesMath.EvaluateBlinkEnvelope(0f) == 0f, "Blink envelope(0) == 0");
        Check(LivingEyesMath.EvaluateBlinkEnvelope(0.30f) == 1f, "Blink envelope(0.30) == 1 (peak contact dwell)");
        Check(LivingEyesMath.EvaluateBlinkEnvelope(1f) == 0f, "Blink envelope(1) == 0");
        Check(LivingEyesMath.EvaluateBlinkEnvelope(0.15f) > LivingEyesMath.EvaluateBlinkEnvelope(0.75f),
            "Asymmetric blink: faster close than open");

        var rig = CreateTestHumanoidRig();
        var preset = LivingEyesMath.GetPreset("realistic");
        var st = new CharacterEyeController();

        // Target straight ahead at close distance (5 units = 0.5m) -> test binocular vergence!
        for (int i = 0; i < 60; i++)
        {
            LivingEyesMath.StepController(
                ref st, rig, in preset, 0.016f, 1.0f, 1.0f,
                hasExternalTarget: true,
                headWorldPos: new Vector3(0f, 18f, 0f),
                headWorldFwd: Vector3.UnitZ,
                headWorldUp: Vector3.UnitY,
                headWorldLeft: Vector3.UnitX,
                targetWorldPos: new Vector3(0f, 18f, 5.0f),
                isRagdollOrUnconscious: false,
                ragdollCloseEyes: true,
                charSeed: 12345u,
                allowNaturalQuirks: false);
        }
        Check(st.YawL < -0.02f && st.YawR > 0.02f, $"Binocular vergence converges inward on close face (yawL={st.YawL:0.000}, yawR={st.YawR:0.000})");

        // Target to character's left (+X) -> both eyes turn +yaw
        for (int i = 0; i < 60; i++)
        {
            LivingEyesMath.StepController(
                ref st, rig, in preset, 0.016f, 1.0f, 1.0f,
                hasExternalTarget: true,
                headWorldPos: new Vector3(0f, 18f, 0f),
                headWorldFwd: Vector3.UnitZ,
                headWorldUp: Vector3.UnitY,
                headWorldLeft: Vector3.UnitX,
                targetWorldPos: new Vector3(8f, 18f, 16f),
                isRagdollOrUnconscious: false,
                ragdollCloseEyes: true,
                charSeed: 12345u,
                allowNaturalQuirks: false);
        }
        Check(st.YawL > 0.20f && st.YawR > 0.20f, $"Saccade tracks left target smoothly (yawL={st.YawL:0.000}, yawR={st.YawR:0.000})");

        // Verify upper eyelid wraps OUTSIDE curved eyeball sphere at full blink, independently for Left vs Right!
        LivingEyesMath.ComputeEyeAndLidMatrices(rig, Matrix4x4.Identity, 0f, 0f, 0f, 0f, 1.0f, 0.0f, 0.30f,
            out _, out _, out var upLidLMat, out var upLidRMat, out _);
        Vector3 lidVertL = rig.LeftEye.Center + new Vector3(0f, rig.LeftEye.Radius * 0.72f, rig.LeftEye.Radius * 0.85f);
        Vector3 lidVertR = rig.RightEye.Center + new Vector3(0f, rig.RightEye.Radius * 0.72f, rig.RightEye.Radius * 0.85f);
        Vector3 lidBlinkedL = Vector3.Transform(lidVertL, upLidLMat);
        Vector3 lidOpenR = Vector3.Transform(lidVertR, upLidRMat);
        float distAfterL = (lidBlinkedL - rig.LeftEye.Center).Length();
        Check(lidBlinkedL.Y < lidVertL.Y - 0.04f && distAfterL >= rig.LeftEye.Radius * 1.02f,
            $"Left upper eyelid drops downward and stays outside glass eyeball sphere (dY={lidBlinkedL.Y - lidVertL.Y:0.000}, r={distAfterL:0.000} > R={rig.LeftEye.Radius:0.000})");
        Check(MathF.Abs(lidOpenR.Y - lidVertR.Y) < 0.002f,
            $"Independent L/R lids: Right upper lid stays open while Left blinks (dYR={lidOpenR.Y - lidVertR.Y:0.000})");

        // Verify ragdoll / unconscious closes eyes cleanly and produces zero NaNs
        bool anyNan = false;
        for (int i = 0; i < 200; i++)
        {
            LivingEyesMath.StepController(
                ref st, rig, in preset, 0.016f, 1.0f, 1.0f,
                false, Vector3.Zero, Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX, Vector3.Zero,
                isRagdollOrUnconscious: true, ragdollCloseEyes: true, charSeed: 12345u, allowNaturalQuirks: false);
            if (!float.IsFinite(st.YawL) || !float.IsFinite(st.BlinkLeft) || !float.IsFinite(st.BlinkRight)) anyNan = true;
        }
        Check(!anyNan && st.BlinkLeft > 0.85f && st.BlinkRight > 0.85f,
            $"KO/Ragdoll smoothly closes both eyes (blinkL={st.BlinkLeft:0.00}, blinkR={st.BlinkRight:0.00}, NaN=false)");
    }

    static CharacterEyeController StepQuirkStraightAhead(EyeRigMetadata rig, EyeQuirkKind kind, int frames = 90, float blinkGain = 0f)
    {
        var preset = LivingEyesMath.GetPreset("realistic");
        var st = new CharacterEyeController { Quirk = LivingEyesMath.BuildQuirkParams(kind, 1.0f) };
        for (int i = 0; i < frames; i++)
        {
            LivingEyesMath.StepController(
                ref st, rig, in preset, 0.016f, 1.0f, blinkGain,
                hasExternalTarget: true,
                headWorldPos: new Vector3(0f, 18f, 0f),
                headWorldFwd: Vector3.UnitZ,
                headWorldUp: Vector3.UnitY,
                headWorldLeft: Vector3.UnitX,
                targetWorldPos: new Vector3(0f, 18f, 40.0f),
                isRagdollOrUnconscious: false,
                ragdollCloseEyes: true,
                charSeed: 7777u,
                allowNaturalQuirks: false);
        }
        return st;
    }

    static void TestWastelandEyeQuirks()
    {
        Console.WriteLine("\n[3] Wasteland Eye Quirks & Independent Ptosis Kinematics");
        var rig = CreateTestHumanoidRig();

        var crossed = StepQuirkStraightAhead(rig, EyeQuirkKind.CrossEyed);
        Check(crossed.YawL < -0.25f && crossed.YawR > 0.25f,
            $"CrossEyed converges inward (yawL={crossed.YawL:0.000}, yawR={crossed.YawR:0.000})");

        var walled = StepQuirkStraightAhead(rig, EyeQuirkKind.WallEyed);
        Check(walled.YawL > 0.20f && walled.YawR < -0.20f,
            $"WallEyed diverges outward (yawL={walled.YawL:0.000}, yawR={walled.YawR:0.000})");

        var lazyL = StepQuirkStraightAhead(rig, EyeQuirkKind.LazyLeft);
        Check(lazyL.YawL > lazyL.YawR + 0.18f,
            $"LazyLeft drifts Left eye outward (yawL={lazyL.YawL:0.000}, yawR={lazyL.YawR:0.000})");

        var lazyR = StepQuirkStraightAhead(rig, EyeQuirkKind.LazyRight);
        Check(lazyR.YawR < lazyR.YawL - 0.18f,
            $"LazyRight drifts Right eye outward (yawL={lazyR.YawL:0.000}, yawR={lazyR.YawR:0.000})");

        var concussed = StepQuirkStraightAhead(rig, EyeQuirkKind.Concussed);
        Check(concussed.PitchL < -0.08f && concussed.PitchR > 0.08f,
            $"Concussed produces opposing vertical skew (pitchL={concussed.PitchL:0.000}, pitchR={concussed.PitchR:0.000})");

        var ptosisL = StepQuirkStraightAhead(rig, EyeQuirkKind.PtosisLeft);
        Check(ptosisL.BlinkLeft > ptosisL.BlinkRight + 0.30f,
            $"PtosisLeft droops Left upper lid independently (blinkL={ptosisL.BlinkLeft:0.00}, blinkR={ptosisL.BlinkRight:0.00})");

        var high = StepQuirkStraightAhead(rig, EyeQuirkKind.High);
        Check(high.BlinkLeft > 0.35f && high.BlinkRight > 0.35f,
            $"High/Stoned droops both lids to half-mast (blinkL={high.BlinkLeft:0.00}, blinkR={high.BlinkRight:0.00})");

        var maniac = StepQuirkStraightAhead(rig, EyeQuirkKind.Maniac, frames: 60, blinkGain: 0f);
        Check(maniac.BlinkLeft < -0.05f && maniac.BlinkRight < -0.05f,
            $"Maniac peels both lids wide open (blinkL={maniac.BlinkLeft:0.00}, blinkR={maniac.BlinkRight:0.00})");

        // Stress-test dynamic quirks over 240 frames for finite values
        bool dynOk = true;
        foreach (var qk in new[] { EyeQuirkKind.WanderLazy, EyeQuirkKind.Drunk, EyeQuirkKind.Twitch, EyeQuirkKind.Maniac })
        {
            var s = StepQuirkStraightAhead(rig, qk, frames: 240, blinkGain: 1.0f);
            if (!float.IsFinite(s.YawL) || !float.IsFinite(s.YawR) || !float.IsFinite(s.PitchL)
                || !float.IsFinite(s.PitchR) || !float.IsFinite(s.BlinkLeft) || !float.IsFinite(s.BlinkRight))
                dynOk = false;
        }
        Check(dynOk, "Dynamic quirks (WanderLazy, Drunk, Twitch, Maniac) produce zero NaNs over 240 frames");

        // Verify morphed eye center pivot tracking (Kenshi face sliders!)
        rig.LeftEyeMorphSlots = new[] { 1, 2 };
        rig.RightEyeMorphSlots = new[] { 3, 4 };
        var morphDeltas = new Vector4[]
        {
            new Vector4(0.10f, 0.20f, 0.05f, 0f),
            new Vector4(0.14f, 0.20f, 0.07f, 0f),
            new Vector4(-0.12f, 0.20f, 0.06f, 0f),
            new Vector4(-0.08f, 0.20f, 0.06f, 0f),
        };
        LivingEyesMath.ComputeMorphedEyeCenters(rig, morphDeltas, out var mL, out var mR);
        Check(MathF.Abs((mL - rig.LeftEye.Center).X - 0.12f) < 0.001f
            && MathF.Abs((mL - rig.LeftEye.Center).Y - 0.20f) < 0.001f
            && MathF.Abs((mR - rig.RightEye.Center).X + 0.10f) < 0.001f,
            $"Morphed eye center tracking applies exact Kenshi face-slider offsets (dL={mL - rig.LeftEye.Center}, dR={mR - rig.RightEye.Center})");

        // Verify game-speed-aware wall-clock timing (paused, slow-mo 0.5x, 1x, 3x, 5x)
        float dtPause = LivingEyesMath.ComputeEffectiveEyeDt(0f, 0.016f, out float spPause);
        float dtSlow = LivingEyesMath.ComputeEffectiveEyeDt(0.008f, 0.016f, out float spSlow);
        float dt1x = LivingEyesMath.ComputeEffectiveEyeDt(0.016f, 0.016f, out float sp1x);
        float dt3x = LivingEyesMath.ComputeEffectiveEyeDt(0.048f, 0.016f, out float sp3x);
        float dt5x = LivingEyesMath.ComputeEffectiveEyeDt(0.080f, 0.016f, out float sp5x);
        Check(dtPause == 0f && spPause == 0f, "Paused simulation freezes eye dt cleanly (dt=0)");
        Check(MathF.Abs(dtSlow - 0.008f) < 1e-4f && MathF.Abs(spSlow - 0.5f) < 0.02f, "0.5x slow-mo scales eye dt down proportionally");
        Check(MathF.Abs(dt1x - 0.016f) < 1e-4f && MathF.Abs(sp1x - 1.0f) < 0.02f, "1x normal speed preserves real-time eye dt");
        Check(MathF.Abs(dt3x - 0.016f) < 1e-4f && MathF.Abs(sp3x - 3.0f) < 0.05f, "3x fast-forward caps eye dt to wall-clock time (no crazy blinking)");
        Check(MathF.Abs(dt5x - 0.016f) < 1e-4f && MathF.Abs(sp5x - 5.0f) < 0.05f, "5x fast-forward caps eye dt to wall-clock time (no frantic darting)");

        // Verify blink count over 15 real seconds at 5x game speed stays calm (not 5x multiplied!)
        int CountBlinks(float simSpeed)
        {
            var pr = LivingEyesMath.GetPreset("realistic");
            var c = new CharacterEyeController();
            int blinks = 0;
            bool wasBlinking = false;
            for (int f = 0; f < 900; f++) // 15 real seconds @ 60 fps
            {
                float wDt = 1f / 60f;
                float effDt = LivingEyesMath.ComputeEffectiveEyeDt(wDt * simSpeed, wDt, out float gs);
                LivingEyesMath.StepController(
                    ref c, rig, in pr, effDt, 1.0f, 1.0f,
                    false, Vector3.Zero, Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX, Vector3.Zero,
                    false, true, 4242u, allowNaturalQuirks: false, gameSpeed: gs);
                bool nowBlinking = c.BlinkValue > 0.5f;
                if (nowBlinking && !wasBlinking) blinks++;
                wasBlinking = nowBlinking;
            }
            return blinks;
        }
        int blinks1x = CountBlinks(1.0f);
        int blinks5x = CountBlinks(5.0f);
        Check(blinks5x <= blinks1x && blinks5x <= 5, $"5x game speed keeps calm blink count over 15 real sec (1x={blinks1x}, 5x={blinks5x})");

        // Verify unconscious, carried, coma, dead, sleeping, and awake crawling Torso Squad eye behavior
        Check(!LivingEyesMath.ShouldCloseEyes(false, false, false, false), "Awake standing/crawling Torso Squad character keeps eyes OPEN");
        Check(LivingEyesMath.ShouldCloseEyes(true, false, false, false), "Unconscious/Coma/Dead/PlayingDead closes eyes");
        Check(LivingEyesMath.ShouldCloseEyes(false, true, false, false), "Being carried over shoulder closes eyes");
        Check(LivingEyesMath.ShouldCloseEyes(false, false, true, false), "Whole-body Down/knocked-out character closes eyes");
        Check(LivingEyesMath.ShouldCloseEyes(false, false, false, true), "Sleeping in bed closes eyes");

        var carriedManiac = new CharacterEyeController { Quirk = LivingEyesMath.BuildQuirkParams(EyeQuirkKind.Maniac, 1.2f) };
        var prTest = LivingEyesMath.GetPreset("realistic");
        LivingEyesMath.StepController(
            ref carriedManiac, rig, in prTest, 0.0f, 1.0f, 1.0f,
            false, Vector3.Zero, Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX, Vector3.Zero,
            isRagdollOrUnconscious: true, ragdollCloseEyes: true, charSeed: 9999u, allowNaturalQuirks: false);
        Check(carriedManiac.BlinkLeft >= 0.99f && carriedManiac.BlinkRight >= 0.99f,
            $"Carried/KO'd Maniac immediately seals eyes 100% shut even on paused first frame (blkL={carriedManiac.BlinkLeft:0.00}, blkR={carriedManiac.BlinkRight:0.00})");

        // Verify alias parsing
        bool parseOk = LivingEyesMath.TryParseQuirkName("baked", out var q1) && q1 == EyeQuirkKind.High
            && LivingEyesMath.TryParseQuirkName("crossed", out var q2) && q2 == EyeQuirkKind.CrossEyed
            && LivingEyesMath.TryParseQuirkName("lazy_l", out var q3) && q3 == EyeQuirkKind.LazyLeft
            && LivingEyesMath.TryParseQuirkName("grog", out var q4) && q4 == EyeQuirkKind.Drunk
            && LivingEyesMath.TryParseQuirkName("droopy_r", out var q5) && q5 == EyeQuirkKind.PtosisRight
            && LivingEyesMath.TryParseQuirkName("tweaked", out var q6) && q6 == EyeQuirkKind.Maniac
            && LivingEyesMath.TryParseQuirkName("clear", out var q7) && q7 == EyeQuirkKind.Normal
            && !LivingEyesMath.TryParseQuirkName("not_a_real_quirk", out _);
        Check(parseOk, "TryParseQuirkName resolves wasteland aliases and rejects unknown names");

        // Verify KlsLipSync <-> KlsLivingEyes emotional acting & studio portrait VOR kinematics
        var mAngry = LivingEyesMath.ComputeEmotionalEyeActing(LivingEyesMath.MoodAngry, 0.5f, 2.0f, 0f, 0f, true, false, 10.0, 123u, 0.6f);
        Check(mAngry.UpperLidL > 0.15f && mAngry.LowerLidBoost > 0.30f && mAngry.HoldTargetLock && mAngry.BlinkRateMul < 0.6f,
            $"Angry eye acting narrows glare + raises lower lid + locks target (up={mAngry.UpperLidL:0.00}, lo={mAngry.LowerLidBoost:0.00})");

        var mMock = LivingEyesMath.ComputeEmotionalEyeActing(LivingEyesMath.MoodMocking, 0.4f, 1.8f, 0f, 0f, true, false, 10.0, 123u, 0.6f);
        Check(MathF.Abs(mMock.UpperLidL - mMock.UpperLidR) > 0.20f,
            $"Mocking/Smug produces asymmetric smug eyebrow/eyelid cock (L={mMock.UpperLidL:0.00}, R={mMock.UpperLidR:0.00})");

        var mSurp = LivingEyesMath.ComputeEmotionalEyeActing(LivingEyesMath.MoodSurprised, 0.6f, 1.8f, 0f, 0f, true, false, 10.0, 123u, 0.2f);
        Check(mSurp.UpperLidL < -0.15f && mSurp.UpperLidR < -0.15f,
            $"Surprised peels both eyelids wide open (L={mSurp.UpperLidL:0.00}, R={mSurp.UpperLidR:0.00})");

        var mHappy = LivingEyesMath.ComputeEmotionalEyeActing(LivingEyesMath.MoodHappy, 0.5f, 1.8f, 0f, 0f, true, false, 10.0, 123u, 0.6f);
        Check(mHappy.LowerLidBoost > 0.30f && mHappy.UpperLidL <= 0f,
            $"Happy produces Duchenne lower-lid eye smile while keeping upper lids open (up={mHappy.UpperLidL:0.00}, lo={mHappy.LowerLidBoost:0.00})");

        var mSad = LivingEyesMath.ComputeEmotionalEyeActing(LivingEyesMath.MoodSad, 0.3f, 1.8f, 0f, 0f, true, false, 10.0, 123u, 0.6f);
        Check(mSad.UpperLidL > 0.20f && mSad.AddPitch > 0.08f,
            $"Sad droops upper lids and casts gaze downward (up={mSad.UpperLidL:0.00}, pitch={mSad.AddPitch:0.00})");

        var mPain = LivingEyesMath.ComputeEmotionalEyeActing(LivingEyesMath.MoodNeutral, 0.2f, 1.0f, 0.9f, 0f, true, false, 10.0, 123u, 0.4f);
        Check(mPain.UpperLidL > 0.60f && mPain.LowerLidBoost > 0.45f,
            $"Combat pain pulse triggers immediate wince-squeeze reflex (L={mPain.UpperLidL:0.00}, lo={mPain.LowerLidBoost:0.00})");

        // Studio portrait VOR test: when studio head turns left (+0.22 rad), eyeballs counter-rotate right to maintain viewer eye contact!
        var pCtrl = new CharacterEyeController();
        var prStudio = LivingEyesMath.GetPreset("realistic");
        for (int f = 0; f < 90; f++)
        {
            LivingEyesMath.StepPortraitEyePerformance(
                ref pCtrl, rig, in prStudio, 1f / 60f, 1.0f, 1.0f,
                LivingEyesMath.MoodAngry, 0.55f, 2.0f, 0f, 0f,
                isSpeaking: true, isNarrator: false, isCameraLook: true,
                utteranceId: 77L, utteranceElapsed: f / 60f,
                studioHeadYaw: 0.22f, studioHeadPitch: 0.10f,
                wallSec: 50.0 + f / 60.0, charSeed: 999u);
        }
        Check(float.IsFinite(pCtrl.YawL) && float.IsFinite(pCtrl.PitchL) && pCtrl.PitchL < 0f && pCtrl.LowerLidBoost > 0.25f,
            $"Studio portrait VOR counter-rotates gaze cleanly with active lower-lid glare (yawL={pCtrl.YawL:0.000}, pitchL={pCtrl.PitchL:0.000}, lo={pCtrl.LowerLidBoost:0.00})");

        // Squad eye-to-eye convergence + side-angle eye-lead tests
        var eyeCtrl = new CharacterEyeController();
        var headEye = new Vector3(0f, 17.8f, 0f);
        float targetYawSide = 0.25f; // +14.3 deg left
        var partnerEyePos = headEye + new Vector3(MathF.Sin(targetYawSide), 0f, MathF.Cos(targetYawSide)) * 18f;
        for (int f = 0; f < 60; f++)
        {
            LivingEyesMath.StepController(
                ref eyeCtrl, rig, in prStudio, 1f / 60f, 1.0f, 1.0f,
                hasExternalTarget: true, headEye, Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX, partnerEyePos,
                isRagdollOrUnconscious: false, ragdollCloseEyes: true, charSeed: 707u, allowNaturalQuirks: false);
        }
        float meanEyeYaw = 0.5f * (eyeCtrl.YawL + eyeCtrl.YawR);
        Check(MathF.Abs(meanEyeYaw - targetYawSide) < 0.04f && eyeCtrl.YawR > eyeCtrl.YawL,
            $"Binocular eye convergence tracks partnerWorldPos accurately with vergence (eye={meanEyeYaw:0.000}, target={targetYawSide:0.000})");

        // Side-angle (105 deg off-axis while head is still turning toward left): eyes lead toward turn side (+X) instead of idle scan!
        var sideCtrl = new CharacterEyeController();
        var sideBehindLeft = headEye + new Vector3(MathF.Sin(1.83f), 0f, MathF.Cos(1.83f)) * 20f;
        for (int f = 0; f < 30; f++)
        {
            LivingEyesMath.StepController(
                ref sideCtrl, rig, in prStudio, 1f / 60f, 1.0f, 1.0f,
                hasExternalTarget: true, headEye, Vector3.UnitZ, Vector3.UnitY, Vector3.UnitX, sideBehindLeft,
                isRagdollOrUnconscious: false, ragdollCloseEyes: true, charSeed: 808u, allowNaturalQuirks: false);
        }
        Check(sideCtrl.TargetYawL > 0.25f && sideCtrl.YawL > 0.20f,
            $"Off-axis side partner (105 deg) triggers clean eyeball lead toward turn side (target={sideCtrl.TargetYawL:0.000}, yaw={sideCtrl.YawL:0.000})");

        // CBF orbital socket limit check under aggressive velocity impulse
        float eyP = 0.22f, eyV = 6.5f;
        float eyMax = rig.MaxYawRad * 1.55f;
        bool eySafe = true;
        for (int f = 0; f < 30; f++)
        {
            LivingEyesMath.CritDampCbf(ref eyP, ref eyV, eyMax, 42f, 1f / 60f, -eyMax, eyMax, 22f);
            if (!float.IsFinite(eyP) || MathF.Abs(eyP) > eyMax + 1e-5f) eySafe = false;
        }
        Check(eySafe && eyP <= eyMax + 1e-5f && eyV <= 0.1f,
            $"CBF orbital limit holds saccades strictly inside [-maxYaw, +maxYaw] with smooth braking (pos={eyP:0.000}/{eyMax:0.000}, vel={eyV:0.000})");
    }

    static void TestShaderHookAgainstRealMeitouClient()
    {
        Console.WriteLine("\n[4] Real MeitouClient 0.26.2 CharacterShaders.FragmentBody GLSL Hook");
        Check(File.Exists(MeitouCharShaders), "Located real MeitouClient CharacterShaders.cs");
        if (!File.Exists(MeitouCharShaders)) return;

        string src = File.ReadAllText(MeitouCharShaders);
        LivingEyesShaderHook.RedEyeBoost = 0.65f;
        string patched = LivingEyesShaderHook.PatchFragmentBodyGlsl(src);
        LivingEyesShaderHook.RedEyeBoost = 0.0f;
        Check(!ReferenceEquals(patched, src), "FragmentBody GLSL anchors matched & patched cleanly");
        Check(patched.Contains("klsEyeGlow", StringComparison.Ordinal)
            && patched.Contains("klsLens", StringComparison.Ordinal)
            && patched.Contains("klsRedBase = 0.65", StringComparison.Ordinal),
            "Patched GLSL contains Scorchlander klsEyeGlow + Glass Cornea + Red-Eye Vascularity + Skeleton klsLens");
        Check(patched.Split("float klsSignal = vColour.w").Length == 2, "Skeleton slits installed once");
        LivingEyesShaderHook.SkeletonSlits = false;
        Check(!LivingEyesShaderHook.PatchFragmentBodyGlsl(src).Contains("float klsSignal = vColour.w"), "Skeleton slits disabled");
        LivingEyesShaderHook.SkeletonSlits = true;
        string patched2 = LivingEyesShaderHook.PatchFragmentBodyGlsl(patched);
        Check(ReferenceEquals(patched2, patched), "Shader patch is 100% idempotent");
        // Verify brace balance preserved!
        int deltaOpen = CountChar(patched, '{') - CountChar(src, '{');
        int deltaClose = CountChar(patched, '}') - CountChar(src, '}');
        Check(deltaOpen == deltaClose && deltaOpen > 0, $"Injected GLSL braces balanced (+{deltaOpen} open / +{deltaClose} close)");
    }

    static int CountChar(string s, char ch)
    {
        int c = 0;
        for (int i = 0; i < s.Length; i++) if (s[i] == ch) c++;
        return c;
    }

    static void TestRealKenshiRaceMeshes()
    {
        Console.WriteLine("\n[5] Real Kenshi Ogre .mesh Auto-Rigging Verification (ALL Races)");
        var organicExpected = new (string Label, string Rel, int Bones, EyeRaceKind ExpectedKind)[]
        {
            ("Human Male", @"character\meshes\human\human_male.mesh", 30, EyeRaceKind.Humanoid),
            ("Human Female", @"character\meshes\human\human_female.mesh", 28, EyeRaceKind.Humanoid),
            ("Shek Male", @"character\meshes\bone\bone_male.mesh", 30, EyeRaceKind.Humanoid),
            ("Shek Female", @"character\meshes\bone\bone_female.mesh", 28, EyeRaceKind.Humanoid),
            ("Hiver Worker (Beep)", @"character\meshes\stick_person\Stick_person.mesh", 30, EyeRaceKind.HiverWorker),
            ("Hiver Prince", @"character\meshes\stick_person\Stick_person2.mesh", 30, EyeRaceKind.HiverPrince),
            ("Hiver Soldier", @"character\meshes\stick_person\Stick_person3.mesh", 30, EyeRaceKind.HiverSoldier),
            ("Hive Queen", @"character\meshes\stick_person\Hive_Queen.mesh", 30, EyeRaceKind.HiverWorker),
            ("Fishman (Gurgler)", @"character\meshes\fishman\Fishman.mesh", 30, EyeRaceKind.Fishman),
        };

        foreach (var (label, rel, bc, expKind) in organicExpected)
        {
            string full = Path.Combine(KenshiData, rel);
            if (!File.Exists(full)) { Check(false, $"Missing {label}: {full}"); continue; }
            var (verts, indices) = ParseOgreMeshFirstSub(full, bc);
            var rig = LivingEyesMath.AnalyzeAndRigBodyMesh(verts, indices, bc, rel, dryRun: false);
            Check(rig != null, $"{label}: auto-rigged successfully");
            if (rig == null) continue;
            Check(rig.Kind == expKind, $"{label}: kind={rig.Kind} (expected {expKind}), eyeV={rig.EyeballVerticesRigged}, lidV={rig.UpperLidVerticesRigged}+{rig.LowerLidVerticesRigged}, R={rig.LeftEye.Radius:0.000}");
            Check(rig.EyeballVerticesRigged >= 300, $"{label}: rigged >= 300 eyeball dome vertices ({rig.EyeballVerticesRigged})");
            Check(rig.UpperLidVerticesRigged >= 10, $"{label}: rigged >= 10 upper eyelid skin vertices ({rig.UpperLidVerticesRigged})");

            // Verify EVERY rigged vertex has valid bone indices (< 2*bc) and unit weight sum!
            bool weightsOk = true;
            for (int i = 0; i < verts.Length; i++)
            {
                var w = verts[i].Weights;
                float s = w.X + w.Y + w.Z + w.W;
                if (!float.IsFinite(s) || MathF.Abs(s - 1f) > 0.02f) { weightsOk = false; break; }
                uint b = verts[i].Bones;
                if ((w.X > 0 && (b & 0xFF) >= 2 * bc)
                    || (w.Y > 0 && ((b >> 8) & 0xFF) >= 2 * bc)
                    || (w.Z > 0 && ((b >> 16) & 0xFF) >= 2 * bc)
                    || (w.W > 0 && ((b >> 24) & 0xFF) >= 2 * bc))
                { weightsOk = false; break; }
            }
            Check(weightsOk, $"{label}: all vertex weights normalized & bone indices in [0..{2 * bc - 1}]");
        }

        // Verify Robots / Skeletons are cleanly excluded with ZERO false positives!
        foreach (string rrel in new[]
        {
            @"character\meshes\robot\robot.mesh",
            @"character\meshes\robot\Robot_Variant01.mesh",
            @"character\meshes\robot\Skeleton_MkII.mesh",
        })
        {
            string full = Path.Combine(KenshiData, rrel);
            if (!File.Exists(full)) continue;
            var (verts, indices) = ParseOgreMeshFirstSub(full, 30);
            var rig = LivingEyesMath.AnalyzeAndRigBodyMesh(verts, indices, 30, rrel, dryRun: false);
            Check(rig == null, $"Robot excluded cleanly (zero false positive): {Path.GetFileName(rrel)}");
        }
    }

    // Minimal binary Ogre .mesh reader for unit testing against real Kenshi mesh files (including bone assignments!)
    static (EyeVertexData[] Verts, uint[] Indices) ParseOgreMeshFirstSub(string path, int defaultBones)
    {
        byte[] raw = File.ReadAllBytes(path);
        int pos = 2;
        while (pos < raw.Length && raw[pos] != (byte)'\n') pos++;
        pos++;

        EyeVertexData[] sharedV = null;
        EyeVertexData[] subV = null;
        uint[] subIdx = null;
        var boneAss = new Dictionary<int, List<(int Bone, float Weight)>>();

        static string ReadLine(byte[] b, ref int p)
        {
            int s = p;
            while (p < b.Length && b[p] != (byte)'\n') p++;
            string r = Encoding.Latin1.GetString(b, s, p - s);
            if (p < b.Length) p++;
            return r;
        }

        static EyeVertexData[] ReadGeom(byte[] b, int start, int end)
        {
            int vc = BitConverter.ToInt32(b, start);
            int p = start + 4;
            var elems = new List<(ushort Src, ushort Type, ushort Sem, ushort Off, ushort Idx)>();
            var bufs = new Dictionary<ushort, (ushort Stride, int DataOff)>();
            while (p + 6 <= end)
            {
                ushort cid = BitConverter.ToUInt16(b, p);
                int clen = BitConverter.ToInt32(b, p + 2);
                int cend = Math.Min(end, p + clen);
                int cp = p + 6;
                if (cid == 0x5100)
                {
                    while (cp + 6 <= cend)
                    {
                        ushort ecid = BitConverter.ToUInt16(b, cp);
                        int eclen = BitConverter.ToInt32(b, cp + 2);
                        if (ecid == 0x5110)
                            elems.Add((BitConverter.ToUInt16(b, cp + 6), BitConverter.ToUInt16(b, cp + 8),
                                BitConverter.ToUInt16(b, cp + 10), BitConverter.ToUInt16(b, cp + 12), BitConverter.ToUInt16(b, cp + 14)));
                        cp += Math.Max(eclen, 6);
                    }
                }
                else if (cid == 0x5200)
                {
                    ushort bind = BitConverter.ToUInt16(b, cp);
                    ushort stride = BitConverter.ToUInt16(b, cp + 2);
                    int dp = cp + 4;
                    if (dp + 6 <= cend && BitConverter.ToUInt16(b, dp) == 0x5210)
                        bufs[bind] = (stride, dp + 6);
                }
                p = clen >= 6 ? cend : end;
            }

            var verts = new EyeVertexData[vc];
            for (int i = 0; i < vc; i++) { verts[i].Bones = 21; verts[i].Weights = new Vector4(1, 0, 0, 0); }
            foreach (var e in elems)
            {
                if (!bufs.TryGetValue(e.Src, out var buf)) continue;
                if (e.Sem == 1 && e.Type == 2)
                    for (int i = 0; i < vc; i++)
                    {
                        int o = buf.DataOff + i * buf.Stride + e.Off;
                        verts[i].Position = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
                    }
                else if (e.Sem == 4 && e.Type == 2)
                    for (int i = 0; i < vc; i++)
                    {
                        int o = buf.DataOff + i * buf.Stride + e.Off;
                        verts[i].Normal = new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
                    }
                else if (e.Sem == 7 && e.Idx == 0 && (e.Type == 1 || e.Type == 2))
                    for (int i = 0; i < vc; i++)
                    {
                        int o = buf.DataOff + i * buf.Stride + e.Off;
                        verts[i].Uv = new Vector2(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4));
                    }
            }
            return verts;
        }

        while (pos + 6 <= raw.Length)
        {
            ushort cid = BitConverter.ToUInt16(raw, pos);
            int clen = BitConverter.ToInt32(raw, pos + 2);
            int cend = Math.Min(raw.Length, pos + clen);
            if (cid == 0x3000)
            {
                int p = pos + 7;
                while (p + 6 <= cend)
                {
                    ushort scid = BitConverter.ToUInt16(raw, p);
                    int sclen = BitConverter.ToInt32(raw, p + 2);
                    int scend = Math.Min(cend, p + sclen);
                    int sp = p + 6;
                    if (scid == 0x5000) sharedV = ReadGeom(raw, sp, scend);
                    else if (scid == 0x4000 && subIdx == null)
                    {
                        ReadLine(raw, ref sp);
                        bool useShared = raw[sp++] != 0;
                        int idxCnt = BitConverter.ToInt32(raw, sp); sp += 4;
                        bool idx32 = raw[sp++] != 0;
                        subIdx = new uint[idxCnt];
                        if (idx32) { for (int k = 0; k < idxCnt; k++) { subIdx[k] = BitConverter.ToUInt32(raw, sp); sp += 4; } }
                        else { for (int k = 0; k < idxCnt; k++) { subIdx[k] = BitConverter.ToUInt16(raw, sp); sp += 2; } }
                        while (sp + 6 <= scend)
                        {
                            ushort sscid = BitConverter.ToUInt16(raw, sp);
                            int ssclen = BitConverter.ToInt32(raw, sp + 2);
                            int sscend = Math.Min(scend, sp + ssclen);
                            if (sscid == 0x5000) subV = ReadGeom(raw, sp + 6, sscend);
                            else if (sscid == 0x4100)
                            {
                                int vi = BitConverter.ToInt32(raw, sp + 6);
                                ushort bi = BitConverter.ToUInt16(raw, sp + 10);
                                float bw = BitConverter.ToSingle(raw, sp + 12);
                                if (!boneAss.TryGetValue(vi, out var lst)) { lst = new List<(int, float)>(4); boneAss[vi] = lst; }
                                lst.Add((bi, bw));
                            }
                            sp = ssclen >= 6 ? sscend : scend;
                        }
                        if (useShared) subV = sharedV;
                    }
                    else if (scid == 0x7000)
                    {
                        int vi = BitConverter.ToInt32(raw, sp);
                        ushort bi = BitConverter.ToUInt16(raw, sp + 4);
                        float bw = BitConverter.ToSingle(raw, sp + 6);
                        if (!boneAss.TryGetValue(vi, out var lst)) { lst = new List<(int, float)>(4); boneAss[vi] = lst; }
                        lst.Add((bi, bw));
                    }
                    p = sclen >= 6 ? scend : cend;
                }
            }
            pos = clen >= 6 ? cend : raw.Length;
        }

        var vOut = subV ?? sharedV ?? Array.Empty<EyeVertexData>();
        foreach (var kv in boneAss)
        {
            if ((uint)kv.Key >= (uint)vOut.Length) continue;
            var lst = kv.Value;
            lst.Sort((a, b) => b.Weight.CompareTo(a.Weight));
            uint pb = 0;
            float[] ww = new float[4];
            float tot = 0f;
            int cnt = Math.Min(4, lst.Count);
            for (int k = 0; k < cnt; k++) { pb |= (uint)(lst[k].Bone & 0xFF) << (k * 8); ww[k] = lst[k].Weight; tot += ww[k]; }
            if (tot > 1e-5f) { for (int k = 0; k < cnt; k++) ww[k] /= tot; vOut[kv.Key].Bones = pb; vOut[kv.Key].Weights = new Vector4(ww[0], ww[1], ww[2], ww[3]); }
        }
        return (vOut, subIdx ?? Array.Empty<uint>());
    }
}
