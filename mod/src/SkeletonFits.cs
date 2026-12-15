// Read the same immutable face layout in LipSync and Living Eyes at game startup.
using System;
using System.IO;
using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace KlsSkeleton
{
    internal static class SkeletonFits
    {
        static readonly string[] Keys = { "skeleton_v2", "skeleton_v3", "skeleton_classic", "",
            "skeleton", "skeleton_screamer", "skeleton_v1", "skeleton_log" };
        static readonly float[] Heights = {18.047f,19.443f,18.703f,0f,17.767f,18.742f,19.063f,19.046f};
        static readonly string[] Names = {"left","right","mouth"};
        internal sealed record Fit(float X,float Y,float Z,float Width,float Height,float Tilt,bool Enabled);
        static Fit[][] models = new Fit[8][];

        internal static void Load(string file)
        {
            var next = new Fit[8][];
            if (File.Exists(file))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                if (doc.RootElement.GetProperty("version").GetInt32() != 1) return;
                var all = doc.RootElement.GetProperty("models");
                for (int id=0; id<Keys.Length; id++)
                {
                    if (Keys[id] == "" || !all.TryGetProperty(Keys[id],out var model)) continue;
                    for (int n=0; n<3; n++)
                    {
                        if (!model.TryGetProperty(Names[n],out var row)) continue;
                        float Get(string k,float lo,float hi)
                        {
                            float v = row.GetProperty(k).GetSingle();
                            if (!float.IsFinite(v) || v < lo || v > hi) throw new FormatException(k);
                            return v;
                        }
                        next[id] ??= new Fit[3];
                        next[id][n] = new Fit(Get("x",-1.45f,1.45f), Get("y",16.6f,20.2f),
                            Get("z",.35f,2.35f),Get("width",.035f,1.1f),Get("height",.015f,.32f),
                            Get("tilt",-60,60),row.GetProperty("enabled").GetBoolean());
                    }
                }
            }
            models = next;
        }

        // Include all three corners of every triangle touching a custom mark.
        internal static int Extend(float eyeY,Vector3[] pos,uint[] idx,bool[] mask)
        {
            int id=Array.IndexOf(Heights,eyeY);
            if (id<0 || models[id]==null) return 0;
            foreach (var f in models[id])
            {
                if (f==null || !f.Enabled) continue;
                float r=f.Width*.68f+f.Height;
                for(int i=0; i+2<idx.Length; i+=3)
                {
                    uint a=idx[i],b=idx[i+1],c=idx[i+2];
                    if(a>=pos.Length || b>=pos.Length || c>=pos.Length) continue;
                    var lo=Vector3.Min(pos[a],Vector3.Min(pos[b],pos[c]));
                    var hi=Vector3.Max(pos[a],Vector3.Max(pos[b],pos[c]));
                    if (hi.X<f.X-r || lo.X>f.X+r || hi.Y<f.Y-r || lo.Y>f.Y+r ||
                        hi.Z<f.Z-.19f || lo.Z>f.Z+.19f) continue;
                    mask[a]=mask[b]=mask[c]=true;
                }
            }
            return id+1;
        }

        // Only validated numbers become GLSL constants. Never load executable code from the settings.
        internal static string Constants()
        {
            string s="";
            static string N(float v)=>v.ToString("0.0####",CultureInfo.InvariantCulture);
            for (int id=0; id<models.Length; id++)
            {
                if (models[id]==null) continue;
                s+="if (klsModel == "+id+") {\n";
                for (int n=0; n<3; n++)
                {
                    var f=models[id][n];
                    if (f==null) continue;
                    s+="klsMark["+n+"]=vec4("+N(f.X)+","+N(f.Y)+","+N(f.Z)+","+(f.Enabled?N(f.Width):"0.0")+");\n";
                    s+="klsSize["+n+"]=vec2("+N(f.Height)+","+N(f.Tilt)+");\n";
                }
                s+="}\n";
            }
            return s;
        }
    }
}
