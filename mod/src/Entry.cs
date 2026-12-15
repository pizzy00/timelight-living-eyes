// KLS Living Eyes 0.3.0: standalone MeitouClient 0.26.x mod entry point.
// Runs at Priority.Last in CharacterRenderer.Update, BeginPortraitPose, and DrawPortraitHdr so
// Bank-1 virtual eye/lid slots are ALWAYS synced AFTER KlsBodyPhysics AND KlsLipSync head gaze!
// Off switch: create an empty file named 'off' inside the mod folder (or run console 'eyes off').
using System;
using System.IO;
using System.Numerics;
using HarmonyLib;
using Meitou.Game.DevTools;
using Meitou.Game.Rendering.Characters;
using Meitou.Modding;

namespace KlsLivingEyes
{
    public sealed class LivingEyesEntry : IMod
    {
        public void Initialize(ModContext context)
        {
            Log.Bind(context?.Id);
            try
            {
                if (!string.IsNullOrEmpty(context?.Folder) && File.Exists(Path.Combine(context.Folder, "off")))
                {
                    Log.Info("KLS Living Eyes " + LivingEyesRuntime.Version + " is OFF ('off' file in mod folder): 0 patches");
                    return;
                }
            }
            catch { }

            var h = context?.Harmony;
            if (h == null) { Log.Error("ModContext.Harmony is null; cannot patch"); return; }
            if (!string.IsNullOrEmpty(context.Id))
            {
                try { h.UnpatchAll(context.Id); } catch { }
            }

            LivingEyesRuntime.ConfigureFromModFolder(context.Folder);

            if (!LivingEyesRuntime.BindInternalAccessors())
            {
                Log.Error("Internal renderer bind failed: " + LivingEyesRuntime.LastError);
                return;
            }

            int ok = 0, failed = 0;
            void Try(string what, Action patch)
            {
                try { patch(); ok++; }
                catch (Exception e)
                {
                    failed++;
                    Log.Error("patch " + what + " failed: " + e.GetType().Name + ": " + e.Message);
                }
            }

            Try("DevConsole.Execute (eyes command)", () =>
            {
                var m = AccessTools.Method(typeof(DevConsole), nameof(DevConsole.Execute), new[] { typeof(string) })
                    ?? throw new MissingMethodException("DevConsole.Execute(string)");
                h.Patch(m, new HarmonyMethod(typeof(Commands), nameof(Commands.ExecutePrefix)), null, null, null);
            });

            Try("CharacterShaders.FragmentBody (optical glass-cornea & skeleton-lens PBR shader)", () =>
            {
                var m = AccessTools.Method(typeof(CharacterShaders), "FragmentBody", new[] { typeof(bool) })
                    ?? throw new MissingMethodException("CharacterShaders.FragmentBody(bool)");
                h.Patch(m, null, new HarmonyMethod(typeof(LivingEyesShaderHook), nameof(LivingEyesShaderHook.FragmentBodyPostfix)), null, null);
            });

            Try("CharacterContent.Build (enable native SwayPalette Bank 1 for virtual eye/lid slots + clear LEAF thread state)", () =>
            {
                var m = AccessTools.Method(typeof(CharacterContent), nameof(CharacterContent.Build), new[] { typeof(Meitou.Data.Characters.CharacterAppearance) })
                    ?? throw new MissingMethodException("CharacterContent.Build(CharacterAppearance)");
                h.Patch(
                    m,
                    null,
                    new HarmonyMethod(typeof(LivingEyesRuntime), nameof(LivingEyesRuntime.BuildAssetPostfix)),
                    null,
                    new HarmonyMethod(typeof(LivingEyesRuntime), nameof(LivingEyesRuntime.BuildFinalizer)));
            });

            Try("CharacterContent.BodyRig (track LEAF extended rig bone count after LEAF BodyRigPostfix)", () =>
            {
                var m = AccessTools.Method(typeof(CharacterContent), "BodyRig")
                    ?? throw new MissingMethodException("CharacterContent.BodyRig");
                var post = new HarmonyMethod(typeof(LivingEyesRuntime), nameof(LivingEyesRuntime.BodyRigPostfix))
                {
                    priority = Priority.Last,
                    after = new[] { "pza.leaf" }
                };
                h.Patch(m, null, post, null, null);
            });

            Try("CharacterContent.Mesh (keep LEAF body meshes on their own extended boneCount so eye Bank-1 slots never overlap LEAF cloth bones)", () =>
            {
                var m = AccessTools.Method(typeof(CharacterContent), "Mesh")
                    ?? throw new MissingMethodException("CharacterContent.Mesh");
                var pre = new HarmonyMethod(typeof(LivingEyesRuntime), nameof(LivingEyesRuntime.MeshPrefix))
                {
                    priority = Priority.Last,
                    after = new[] { "pza.leaf", "timelight-bounce" }
                };
                h.Patch(m, pre, null, null, null);
            });

            Try("CharacterContent.PrepareMesh (auto-rig 3D eyeball domes & independent L/R eyelid rings)", () =>
            {
                var m = AccessTools.Method(typeof(CharacterContent), "PrepareMesh")
                    ?? throw new MissingMethodException("CharacterContent.PrepareMesh");
                h.Patch(m, null, new HarmonyMethod(typeof(LivingEyesRuntime), nameof(LivingEyesRuntime.PrepareMeshPostfix)), null, null);
            });

            Try("CharacterContent.AddMorph (cache per-character morphed eyeball centers from Kenshi face sliders)", () =>
            {
                var m = AccessTools.Method(typeof(CharacterContent), "AddMorph")
                    ?? throw new MissingMethodException("CharacterContent.AddMorph");
                var post = new HarmonyMethod(typeof(LivingEyesRuntime), nameof(LivingEyesRuntime.AddMorphPostfix))
                {
                    priority = Priority.Last
                };
                h.Patch(m, null, post, null, null);
            });

            Try("GameHost.DrawFrame (bind host for live unconscious/coma/carried/bed simulation state)", () =>
            {
                var ht = AccessTools.TypeByName("Meitou.Game.GameHost") ?? throw new MissingMemberException("Meitou.Game.GameHost");
                var rt = ht.Assembly.GetType("Meitou.Game.Host.WorldFrameRunner");
                var dm = AccessTools.Method(ht, "DrawFrame", new[] { typeof(int), typeof(int) })
                    ?? (rt != null ? AccessTools.Method(rt, "DrawFrame", new[] { typeof(int), typeof(int) }) : null)
                    ?? throw new MissingMethodException("GameHost.DrawFrame(int,int)");
                h.Patch(dm, null, new HarmonyMethod(typeof(LivingEyesRuntime), nameof(LivingEyesRuntime.DrawFramePostfix)), null, null);
            });

            Try("CharacterRenderer.RecordDraws (capture main camera eye pos for natural close-up glances)", () =>
            {
                var m = AccessTools.Method(typeof(CharacterRenderer), "RecordDraws")
                    ?? throw new MissingMethodException("CharacterRenderer.RecordDraws");
                h.Patch(m, new HarmonyMethod(typeof(LivingEyesRuntime), nameof(LivingEyesRuntime.RecordDrawsPrefix)), null, null, null);
            });

            Try("CharacterRenderer.Update (Priority.Last GPU bone sync after KlsBodyPhysics & KlsLipSync)", () =>
            {
                var m = AccessTools.Method(typeof(CharacterRenderer), nameof(CharacterRenderer.Update), new[] { typeof(Vector3) })
                    ?? throw new MissingMethodException("CharacterRenderer.Update(Vector3)");
                var post = new HarmonyMethod(typeof(LivingEyesRuntime), nameof(LivingEyesRuntime.CharacterUpdatePostfix))
                {
                    priority = Priority.Last
                };
                h.Patch(m, null, post, null, null);
            });

            Try("CharacterRenderer.BeginPortraitPose (Priority.Last portrait Bank 1 eye/lid sync)", () =>
            {
                var m = AccessTools.Method(typeof(CharacterRenderer), "BeginPortraitPose")
                    ?? throw new MissingMethodException("CharacterRenderer.BeginPortraitPose");
                var post = new HarmonyMethod(typeof(LivingEyesRuntime), nameof(LivingEyesRuntime.BeginPortraitPosePostfix))
                {
                    priority = Priority.Last
                };
                h.Patch(m, null, post, null, null);
            });

            Try("CharacterRenderer.DrawPortraitHdr (Priority.Last live talking-bust eye/lid sync after LipSync)", () =>
            {
                var m = AccessTools.Method(typeof(CharacterRenderer), "DrawPortraitHdr")
                    ?? throw new MissingMethodException("CharacterRenderer.DrawPortraitHdr");
                var pre = new HarmonyMethod(typeof(LivingEyesRuntime), nameof(LivingEyesRuntime.DrawPortraitHdrPrefix))
                {
                    priority = Priority.Last
                };
                h.Patch(m, pre, null, null, null);
            });

            Log.Info($"KLS Living Eyes {LivingEyesRuntime.Version} ready: {ok} patches, {failed} failed; preset={LivingEyesRuntime.ActivePreset}; command: eyes");
        }
    }
}
