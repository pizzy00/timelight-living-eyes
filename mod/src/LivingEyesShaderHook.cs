// KLS Living Eyes 0.2.0: Optical Glass-Cornea, Bloodshot/High Red-Eye Vascularity & Skeleton Camera-Lens
// PBR GLSL Shader Hook on MeitouClient 0.26.x CharacterShaders.FragmentBody(bool lateDepth).
// Automatically applies to Main World (Visibility Buffer Resolve), Forward Pass, Studio, AND 3D Portraits!
using System;
using System.Globalization;

namespace KlsLivingEyes
{
    internal static class LivingEyesShaderHook
    {
        public static bool FragmentPatched;
        public static float GlassGain = 1.0f;
        public static float ScorchGlowGain = 1.0f;
        // Optional global wasteland red-eye / high-eye vascularity boost baked at shader compile (0.0..1.0, configurable in livingeyes_config.json!)
        public static float RedEyeBoost = 0.0f;

        const string HeadGlossDeclAnchor =
            "float headTone = 1.0, headGloss = 0.0;";

        const string HeadGlossDeclReplacement =
            "float headTone = 1.0, headGloss = 0.0, klsEyeGlow = 0.0;";

        const string HeadMaskAnchor =
            "if (flag(f, 32u)) tone += TEXG(m.tex[5], huv, vUvGx, vUvGy).r;";

        const string HeadMaskReplacementScoped =
            "if (flag(f, 32u)) { vec4 klsHm = TEXG(m.tex[5], huv, vUvGx, vUvGy); tone += klsHm.r; klsEyeGlow = klsHm.g; }";

        const string GlowAnchor =
            "if (vGlow.a != 0.0 && abs(vGlow.a) < 100.0)";

        static string F(float v) => v.ToString("0.0###", CultureInfo.InvariantCulture);

        public static string FaceConstants = "";
        public static bool SkeletonSlits = true;

        static string BuildSkeletonEyes()
        {
            if (!SkeletonSlits) return "";
            using var stream = typeof(LivingEyesShaderHook).Assembly.GetManifestResourceStream("KlsLivingEyes.SkeletonOptics.glsl");
            if (stream == null) return "";
            using var reader = new System.IO.StreamReader(stream);
            return """
                if (m.shading == 1u && flag(f, 8388608u) && (view.fogDistance >= 0.0 || view.fogDistance <= -1.5) &&
                    ((vBlood.x > 17.69 && vBlood.x < 19.49 && abs(vBind.x) < 1.05 && vBind.z > 1.37) || vColour.w < -500.0)) {
                    vec3 klsBind = vec3(vBind.x, vBlood.x, vBind.z);
                    vec2 klsUv = uv;
                    vec3 klsRight = normalize(vAxisX);
                    vec3 klsUp = normalize(vColour.xyz);
                    vec3 klsRay = vec3(dot(v,klsRight), dot(v,klsUp), dot(v,normalize(cross(klsRight,klsUp))));
                    float klsSignal = vColour.w;
                    vec3 klsBase = colour;
                """ + "\n" + reader.ReadToEnd().Replace("// KLS_FACE_CONSTANTS", FaceConstants) + "\n    colour = klsBase;\n}\n";
        }

        static string BuildGlassBlock() =>
            "// KLS Living Eyes 0.2.0: Optical Glass Cornea + Red-Eye Vascularity + Refractive Caustic + Scorchlander Glow + Skeleton Lens\n" +
            "            if (m.shading == 1u && uv.y < 0.0 && view.fogDistance > -4.5 && (view.fogDistance >= 0.0 || view.fogDistance <= -1.5)) {\n" +
            "                bool klsMech = flag(f, 8388608u);\n" +
            "                float klsEye = 0.0;\n" +
            "                float klsLens = 0.0;\n" +
            "                if (!klsMech) {\n" +
            "                    klsEye = (1.0 - smoothstep(0.02, 0.14, headTone)) * smoothstep(0.84, 0.94, headGloss) * smoothstep(1.15, 2.75, curvature);\n" +
            "                } else {\n" +
            "                    klsLens = smoothstep(0.88, 0.96, headGloss);\n" +
            "                }\n" +
            "                if (klsEye > 0.01) {\n" +
            "                    vec3 klsL = (view.fogDistance > 0.0 && uAtmoParams.x > 0.5) ? normalize(uAtmoLight.xyz) : normalize(view.lightDir);\n" +
            "                    vec3 klsUp = normalize(vColour.xyz + vec3(0.0, 1e-4, 0.0));\n" +
            "                    float klsNV = clamp(dot(n, v), 0.0, 1.0);\n" +
            "                    float klsNL = clamp(dot(n, klsL), 0.0, 1.0);\n" +
            "                    vec3 klsH = normalize(klsL + v);\n" +
            "                    float klsNH = clamp(dot(n, klsH), 0.0, 1.0);\n" +
            "                    // 0. Optional Red-Eye / High-Stoned / Bloodshot Sclera Flush & Fine Capillary Veins (sclera only, preserves iris!)\n" +
            "                    float klsRedBase = " + F(Math.Clamp(RedEyeBoost, 0f, 1f)) + ";\n" +
            "                    if (klsRedBase > 0.01) {\n" +
            "                        float klsLum = dot(albedo, vec3(0.299, 0.587, 0.114));\n" +
            "                        float klsSat = (max(albedo.r, max(albedo.g, albedo.b)) - min(albedo.r, min(albedo.g, albedo.b))) / max(klsLum, 0.05);\n" +
            "                        float klsSclera = smoothstep(0.18, 0.42, klsLum) * (1.0 - smoothstep(0.28, 0.55, klsSat));\n" +
            "                        float klsVein = pow(0.5 + 0.5 * sin(vBind.x * 165.0 + sin(vBind.y * 190.0) * 2.2), 14.0);\n" +
            "                        vec3 klsRedTint = mix(colour * vec3(1.18, 0.36, 0.32), vec3(0.38, 0.02, 0.02), klsVein * 0.7);\n" +
            "                        colour = mix(colour, klsRedTint, klsEye * klsSclera * klsRedBase * 0.85);\n" +
            "                    }\n" +
            "                    // 1. Subtle upper-eyelid orbital socket shadow\n" +
            "                    float klsLidAO = 1.0 - 0.30 * smoothstep(0.28, 0.82, dot(smoothNormal, klsUp));\n" +
            "                    colour *= mix(1.0, klsLidAO, klsEye);\n" +
            "                    // 2. Optical glass cornea Fresnel reflection of sky dome & warm desert horizon (IOR ~1.385)\n" +
            "                    vec3 klsR = reflect(-v, n);\n" +
            "                    float klsHoriz = smoothstep(-0.22, 0.42, klsR.y);\n" +
            "                    vec3 klsSkyCol = (view.fogDistance > 0.0 && uAtmoParams.x > 0.5)\n" +
            "                        ? mix(vec3(0.24, 0.19, 0.15), vec3(0.62, 0.72, 0.86), klsHoriz) * clamp(uAtmoLight.y * 1.4 + 0.35, 0.18, 1.15)\n" +
            "                        : mix(vec3(0.22, 0.18, 0.14), vec3(0.70, 0.78, 0.90), klsHoriz);\n" +
            "                    float klsFres = 0.026 + 0.974 * pow(1.0 - klsNV, 4.6);\n" +
            "                    float klsIndoors = vInterior != 0u ? 0.42 : 1.0;\n" +
            "                    colour += klsEye * klsSkyCol * klsFres * 0.58 * klsIndoors * klsLidAO * " + F(Math.Clamp(GlassGain, 0f, 2f)) + ";\n" +
            "                    // 3. Dual-lobe wet corneal catchlights (razor-sharp sun/key glint + soft aqueous tear halo)\n" +
            "                    float klsGlintTight = pow(klsNH, 380.0) * 1.55;\n" +
            "                    float klsGlintSoft = pow(klsNH, 58.0) * 0.14;\n" +
            "                    vec3 klsSunCol = (view.fogDistance > 0.0 && uAtmoParams.x > 0.5)\n" +
            "                        ? clamp(uAtmoSunLight * 0.45 + vec3(0.35), vec3(0.15), vec3(1.4))\n" +
            "                        : vec3(1.0, 0.96, 0.90);\n" +
            "                    colour += klsEye * (klsGlintTight + klsGlintSoft) * (0.25 + 0.75 * klsNL) * klsSunCol * klsIndoors * " + F(Math.Clamp(GlassGain, 0f, 2f)) + ";\n" +
            "                    // 4. Subtle refractive anterior-chamber caustic bounce (opposite side of curved iris bowl)\n" +
            "                    float klsCaustic = clamp(dot(smoothNormal, -klsL) * 0.65 + 0.35, 0.0, 1.0) * (1.0 - klsFres);\n" +
            "                    colour += klsEye * albedo * klsCaustic * klsNL * 0.24 * " + F(Math.Clamp(GlassGain, 0f, 2f)) + ";\n" +
            "                    // 5. Faithful Scorchlander glowing amber-gold eyes (headMask.g) gleaming through glass cornea\n" +
            "                    if (klsEyeGlow > 0.02) {\n" +
            "                        float klsGlowPow = smoothstep(0.03, 0.75, klsEyeGlow);\n" +
            "                        colour += klsEye * klsGlowPow * vec3(1.18, 0.74, 0.16) * (0.65 + 0.35 * klsNV) * " + F(Math.Clamp(ScorchGlowGain, 0f, 2f)) + ";\n" +
            "                    }\n" +
            "                } else if (klsLens > 0.01) {\n" +
            "                    vec3 klsL = (view.fogDistance > 0.0 && uAtmoParams.x > 0.5) ? normalize(uAtmoLight.xyz) : normalize(view.lightDir);\n" +
            "                    float klsNV = clamp(dot(n, v), 0.0, 1.0);\n" +
            "                    float klsNH = clamp(dot(n, normalize(klsL + v)), 0.0, 1.0);\n" +
            "                    float klsFres = 0.04 + 0.96 * pow(1.0 - klsNV, 4.2);\n" +
            "                    colour += klsLens * (vec3(0.16, 0.42, 0.48) * klsFres * 0.65 + vec3(0.95, 0.98, 1.0) * pow(klsNH, 320.0) * 1.25) * " + F(Math.Clamp(GlassGain, 0f, 2f)) + ";\n" +
            "                }\n" +
            "            }\n" +
            BuildSkeletonEyes() +
            "            " + GlowAnchor;

        public static string PatchFragmentBodyGlsl(string glsl)
        {
            if (string.IsNullOrEmpty(glsl) || glsl.Contains("klsEyeGlow", StringComparison.Ordinal))
                return glsl;
            if (!glsl.Contains(HeadGlossDeclAnchor, StringComparison.Ordinal)
                || !glsl.Contains(HeadMaskAnchor, StringComparison.Ordinal)
                || !glsl.Contains(GlowAnchor, StringComparison.Ordinal))
                return glsl;

            return glsl
                .Replace(HeadGlossDeclAnchor, HeadGlossDeclReplacement, StringComparison.Ordinal)
                .Replace(HeadMaskAnchor, HeadMaskReplacementScoped, StringComparison.Ordinal)
                .Replace(GlowAnchor, BuildGlassBlock(), StringComparison.Ordinal);
        }

        public static void FragmentBodyPostfix(ref string __result)
        {
            try
            {
                string patched = PatchFragmentBodyGlsl(__result);
                if (!ReferenceEquals(patched, __result))
                {
                    __result = patched;
                    if (!FragmentPatched)
                    {
                        FragmentPatched = true;
                        Log.Info("Optical glass-cornea, red-eye vascularity & skeleton-lens PBR fragment shader hook active");
                    }
                }
            }
            catch (Exception e)
            {
                Log.Error("LivingEyesShaderHook.FragmentBody: " + e.Message);
            }
        }
    }
}
