// KLS Living Eyes 0.2.0: DevConsole 'eyes' commands for live tuning, quirks, and previewing.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using Meitou.Game.DevTools;

namespace KlsLivingEyes
{
    internal static class Commands
    {
        static readonly ConditionalWeakTable<DevConsole, object> Seen = new();
        static readonly object Registered = new();

        public static void ExecutePrefix(DevConsole __instance)
        {
            try
            {
                if (__instance == null || Seen.TryGetValue(__instance, out _)) return;
                Seen.AddOrUpdate(__instance, Registered);
                __instance.Register(new ConsoleCommand(
                    "eyes",
                    "status | on | off | preset <subtle|realistic|expressive> | quirk <who|all> <normal|high|bloodshot|lazy_l|lazy_r|wander|crossed|walleyed|concussed|drunk|ptosis_l|ptosis_r|twitch|maniac> [intensity] | quirks <on|off> | cross <deg> | lazy <deg> | droop <val> | gaze <val> | blink <val> | ragdoll <on|off> | camera <on|off> | link <on|off> | test <blink|left|right|camera> | inspect [name]",
                    "KLS Living Eyes " + LivingEyesRuntime.Version + ": Glass-cornea eyeballs, 3D saccades, independent L/R blinking, and wasteland eye quirks.",
                    (args, con) =>
                    {
                        var r = Run(args);
                        if (r.Ok) con.Print(r.Text, DevConsole.Kind.Info);
                        else con.Error(r.Text);
                    }));
            }
            catch (Exception e)
            {
                Log.Error("eyes command register failed: " + e.Message);
            }
        }

        static bool TryParseBool(string s, out bool val)
        {
            if (s == "1" || s.Equals("on", StringComparison.OrdinalIgnoreCase) || s.Equals("true", StringComparison.OrdinalIgnoreCase))
            { val = true; return true; }
            if (s == "0" || s.Equals("off", StringComparison.OrdinalIgnoreCase) || s.Equals("false", StringComparison.OrdinalIgnoreCase))
            { val = false; return true; }
            val = false;
            return false;
        }

        public static (bool Ok, string Text) Run(IReadOnlyList<string> args)
        {
            try
            {
                if (args == null || args.Count == 0 || args[0].Equals("status", StringComparison.OrdinalIgnoreCase))
                    return (true, LivingEyesRuntime.BuildStatusJson());

                string sub = args[0].ToLowerInvariant();
                switch (sub)
                {
                    case "on":
                        LivingEyesRuntime.On = true;
                        return (true, "KLS Living Eyes ON");
                    case "off":
                        LivingEyesRuntime.On = false;
                        return (true, "KLS Living Eyes OFF (restored exact vanilla eye/lid pose)");
                    case "preset":
                        if (args.Count < 2) return (false, "usage: eyes preset <subtle|realistic|expressive>");
                        LivingEyesRuntime.ApplyPreset(args[1]);
                        return (true, "KLS Living Eyes preset = " + LivingEyesRuntime.ActivePreset);
                    case "gaze":
                        if (args.Count < 2 || !float.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float gg))
                            return (false, "usage: eyes gaze <0..2.5>");
                        LivingEyesRuntime.GazeGain = Math.Clamp(gg, 0f, 2.5f);
                        return (true, $"KLS Living Eyes gaze_gain = {LivingEyesRuntime.GazeGain:0.00}");
                    case "blink":
                        if (args.Count < 2 || !float.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float bg))
                            return (false, "usage: eyes blink <0..2.0>");
                        LivingEyesRuntime.BlinkGain = Math.Clamp(bg, 0f, 2.0f);
                        return (true, $"KLS Living Eyes blink_gain = {LivingEyesRuntime.BlinkGain:0.00}");
                    case "quirks":
                        if (args.Count < 2 || !TryParseBool(args[1], out bool qOn)) return (false, "usage: eyes quirks <on|off>");
                        LivingEyesRuntime.NaturalQuirks = qOn;
                        return (true, "KLS Living Eyes natural_quirks = " + LivingEyesRuntime.NaturalQuirks);
                    case "quirk":
                    {
                        if (args.Count < 3)
                            return (false, "usage: eyes quirk <who|all> <normal|high|bloodshot|lazy_l|lazy_r|wander|crossed|walleyed|concussed|drunk|ptosis_l|ptosis_r|twitch|maniac> [intensity]");
                        if (!LivingEyesMath.TryParseQuirkName(args[2], out var qk))
                            return (false, "Unknown quirk '" + args[2] + "'. Try: normal, high, bloodshot, lazy_l, lazy_r, wander, crossed, walleyed, concussed, drunk, ptosis_l, ptosis_r, twitch, maniac");
                        float inten = 1.0f;
                        if (args.Count >= 4 && float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float iv))
                            inten = Math.Clamp(iv, 0.2f, 1.5f);
                        int n = LivingEyesRuntime.SetQuirkOnCharacters(args[1], qk, inten);
                        return (true, $"Applied eye quirk '{qk}' (intensity={inten:0.00}) to {n} character(s) matching '{args[1]}'");
                    }
                    case "cross":
                        if (args.Count < 2 || !float.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float cd))
                            return (false, "usage: eyes cross <-24..28>  (+ = cross-eyed, - = wall-eyed)");
                        LivingEyesRuntime.GlobalCrossDeg = Math.Clamp(cd, -24f, 28f);
                        return (true, $"KLS Living Eyes global_cross_deg = {LivingEyesRuntime.GlobalCrossDeg:+0.0;-0.0} deg");
                    case "lazy":
                        if (args.Count < 2 || !float.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float ld))
                            return (false, "usage: eyes lazy <-28..28>  (+ = left eye drifts out, - = right eye drifts out)");
                        LivingEyesRuntime.GlobalLazyDeg = Math.Clamp(ld, -28f, 28f);
                        return (true, $"KLS Living Eyes global_lazy_deg = {LivingEyesRuntime.GlobalLazyDeg:+0.0;-0.0} deg");
                    case "droop":
                        if (args.Count < 2 || !float.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float dr))
                            return (false, "usage: eyes droop <-0.25..0.72>  (+ = stoned/heavy lids, - = wide maniac)");
                        LivingEyesRuntime.GlobalDroop = Math.Clamp(dr, -0.25f, 0.72f);
                        return (true, $"KLS Living Eyes global_droop = {LivingEyesRuntime.GlobalDroop:0.00}");
                    case "ragdoll":
                        if (args.Count < 2 || !TryParseBool(args[1], out bool rOn)) return (false, "usage: eyes ragdoll <on|off>");
                        LivingEyesRuntime.RagdollCloseEyes = rOn;
                        return (true, "KLS Living Eyes ragdoll_close_eyes = " + LivingEyesRuntime.RagdollCloseEyes);
                    case "camera":
                        if (args.Count < 2 || !TryParseBool(args[1], out bool cOn)) return (false, "usage: eyes camera <on|off>");
                        LivingEyesRuntime.CameraGlances = cOn;
                        return (true, "KLS Living Eyes camera_glances = " + LivingEyesRuntime.CameraGlances);
                    case "link":
                        if (args.Count < 2) return (true, "KLS Living Eyes perf_link = " + LivingEyesRuntime.PerformanceLinkOn);
                        if (!TryParseBool(args[1], out bool lOn)) return (false, "usage: eyes link <on|off>");
                        LivingEyesRuntime.PerformanceLinkOn = lOn;
                        return (true, "KLS Living Eyes perf_link = " + LivingEyesRuntime.PerformanceLinkOn);
                    case "test":
                    {
                        string mode = args.Count >= 2 ? args[1].ToLowerInvariant() : "blink";
                        int cnt = LivingEyesRuntime.TriggerTestAll(mode);
                        return (true, $"KLS Living Eyes test '{mode}' triggered on {cnt} tracked characters");
                    }
                    case "inspect":
                    {
                        string filter = args.Count >= 2 ? args[1] : "";
                        return (true, LivingEyesRuntime.BuildInspectReport(filter));
                    }
                    default:
                        return (false, "usage: eyes [status | on | off | preset <subtle|realistic|expressive> | quirk <who|all> <normal|high|bloodshot|lazy_l|lazy_r|wander|crossed|walleyed|concussed|drunk|ptosis_l|ptosis_r|twitch|maniac> | quirks <on|off> | cross <deg> | lazy <deg> | droop <val> | gaze <val> | blink <val> | ragdoll <on|off> | camera <on|off> | link <on|off> | test <blink|left|right|camera> | inspect [name]]");
                }
            }
            catch (Exception e)
            {
                return (false, "eyes command error: " + e.Message);
            }
        }
    }
}
