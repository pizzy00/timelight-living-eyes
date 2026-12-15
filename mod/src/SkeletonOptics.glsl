// Locate each optic in its original housing. The two halves share UVs
// on the MkII, Screamer and Log meshes, so retain the bind-space side.
{
    float side = sign(klsBind.x);
    float h = klsBind.y;
    vec2 p = vec2(9.0);
    int fallback = 0;
    vec3 klsSurface = klsBind;
    // V2 and MkII share a pair of round glass inserts below the centre vent.
    if (abs(klsUv.x - 0.843) < 0.048 && abs(klsUv.y + 0.860) < 0.027 &&
        h > 17.69 && h < 18.12 && klsBind.z < 1.54) {
        bool v2 = h > 17.91;
        p = vec2(abs(klsBind.x + 0.045) - (v2 ? 0.382 : 0.374),
                 h - (v2 ? 18.047 : 17.767)) / vec2(0.065,0.084);
        fallback = v2 ? 0 : 4;
    // Project a recessed slit onto the inner cylinder and its back plate.
    // This keeps it at the tube opening as the camera crosses the rim.
    } else if (klsRay.z > 0.12 && klsBind.z > 1.60 && h > 18.65 && h < 19.15 &&
               ((abs(klsUv.x - 0.977) < 0.019 && abs(klsUv.y + 0.041) < 0.014) ||
                (klsUv.x > 0.036 && klsUv.x < 0.091 && abs(klsUv.y + 0.948) < 0.028))) {
        bool v1 = h > 18.90;
        vec2 centre = v1 ? vec2(-0.045 + side*0.544,19.063) : vec2(0.016 + side*0.522,18.742);
        vec2 delta = klsBind.xy - centre;
        // The Log visor shares these UVs but lacks the tube's axial depth.
        float wallZ = (v1 ? 1.639 : 1.734) + (klsUv.x - 0.037) * (v1 ? 6.29 : 6.04);
        bool tube = klsUv.x > 0.95 || abs(klsBind.z - wallZ) < 0.009;
        if (tube && dot(delta,delta) < 0.0055) {
            float depth = (v1 ? 1.965 : 2.048) - klsBind.z;
            delta += klsRay.xy * (depth / klsRay.z);
            klsSurface = vec3(centre + delta,klsBind.z + depth);
            p = vec2(side * delta.x, delta.y) / vec2(0.035,0.054);
        }
        fallback = v1 ? 6 : 5;
    // V3 and Log have two separate front-facing lenses on stalks.
    } else if (abs(klsUv.x - 0.5793) < 0.011 && abs(klsUv.y + 0.1846) < 0.011 &&
               h > 19.0 && h < 19.49 && klsBind.z > 1.6) {
        bool v3 = h > 19.25;
        p = vec2(abs(klsBind.x + (v3 ? 0.084 : 0.046)) - 0.892,
                 h - (v3 ? 19.443 : 19.046)) / vec2(0.029,0.051);
        fallback = v3 ? 1 : 7;
    // Leave the top grille on the Classic face unlit.
    } else if (abs(klsUv.x - 0.502) < 0.028 && abs(klsUv.y - 0.167) < 0.012 && klsBind.z > 1.56) {
        p = vec2(abs(klsBind.x + 0.071) - 0.388, h - 18.703) / vec2(0.090,0.105);
        fallback = 2;
    }
    // A negative width inherits the factory position. Zero hides the feature.
    float klsPacked = -klsSignal / 32.0;
    int klsPage = int(floor(max(klsPacked,0.0) / 16.0));
    int klsModel = klsPage > 0 ? klsPage-1 : (abs(p.x)<1.85 && abs(p.y)<0.73 ? fallback : -1);
    vec4 klsMark[3];
    vec2 klsSize[3];
    for (int j=0;j<3;j++) { klsMark[j]=vec4(-1.0); klsSize[j]=vec2(0.0); }
    // KLS_FACE_CONSTANTS
    bool klsMouth = false;
    bool klsMoved = false;
    if (klsMark[side<0.0 ? 0 : 1].w >= 0.0) p = vec2(9.0);
    for(int j=0;j<3;j++) {
        vec4 mark = klsMark[j];
        if (mark.w <= 0.0) continue;
        vec3 offset = klsSurface - mark.xyz;
        float reach = clamp(0.04 + mark.w*0.24,0.065,0.18);
        if(abs(offset.z)>reach) continue;
        float roll = radians(klsSize[j].y);
        vec2 u = vec2(cos(roll),sin(roll));
        vec2 q = vec2(dot(offset.xy,u),dot(offset.xy,vec2(-u.y,u.x)));
        vec2 localP = q * vec2(2.8/mark.w,0.67/klsSize[j].x);
        if(abs(localP.x)<1.85 && abs(localP.y)<0.73) {
            side = j==0 ? -1.0 : 1.0;
            p = vec2(localP.x*side,localP.y);
            klsMouth = j==2;
            klsMoved = true;
        }
    }
    if (abs(p.x) < 1.85 && abs(p.y) < 0.73 && (klsMoved || klsBind.z > 1.37) && klsRay.z > 0.08) {
        vec2 slope = vec2(side * klsRay.x, klsRay.y) / max(0.42, klsRay.z);
        // Chamfered cut in the existing casting. Its lower lip catches light from above.
        float x = abs(p.x + 0.12 * p.y);
        float y = abs(p.y) + 0.038 * p.x;
        float d = max(max(x - 1.40, y - 0.335), 0.7071 * (x + y - 1.51));
        float cover = (1.0 - smoothstep(0.16, 0.26, d)) * (klsMoved ? 1.0 : smoothstep(1.37, 1.40, klsBind.z));
        float lower = 1.0 - smoothstep(-0.34, 0.01, p.y);
        vec3 steel = min(klsBase, vec3(0.31)) * 0.72 + vec3(0.043,0.033,0.023);
        vec3 bevel = steel * (0.12 + 0.94 * lower) * (1.0 - smoothstep(0.012, 0.092, abs(d - 0.102)));
        vec3 slot = mix(vec3(0.0017,0.0013,0.0011) + bevel, klsBase * 0.48, smoothstep(0.14,0.24,d));
        // Project the emitter behind the opening so the walls hide it on a turn.
        vec2 g = p - vec2(0.23,0.19) * slope;
        float inset = max(abs(g.x) - 1.21, abs(g.y) - 0.225);
        float well = 1.0 - smoothstep(-0.06,0.035,d);
        float back = 1.0 - smoothstep(-0.05,0.025,inset);
        // A compact voice track rides the existing per-instance morph channel.
        // Standalone Living Eyes, frozen LODs and silent previews use the stock lens tint.
        float payload = klsPacked - 16.0*float(klsPage) - 3.0;
        bool activeLens = payload >= -0.0001 && payload < 7.94;
        float drive = payload - floor(payload + 0.001);
        bool atRest = activeLens && drive >= 0.62;
        int tint = activeLens ? int(floor(payload + 0.001)) : fallback;
        int bits = activeLens ? int(clamp(round((payload - float(tint)) * 8192.0), 0.0, 4095.0)) : 0;
        vec3 bands = vec3(float(bits & 15), float((bits >> 4) & 15), float((bits >> 8) & 15)) / 15.0;
        vec3 lens = tint == 0 ? vec3(1.0,0.008,0.018)
                  : tint == 1 ? vec3(0.008,0.69,1.0)
                  : tint == 2 ? vec3(1.0,0.28,0.008)
                  : tint == 3 ? vec3(0.56,0.075,1.0)
                  : tint == 4 ? vec3(0.015,1.0,0.40)
                  : tint == 5 ? vec3(0.14,0.29,1.0)
                  : tint == 6 ? vec3(1.0,0.065,0.39)
                              : vec3(0.58,1.0,0.045);
        // Bass in the centre, vowel energy across the rail and treble near the tips.
        float edge = smoothstep(0.07,1.03,abs(g.x));
        float heat = dot(bands, vec3(0.55-0.38*edge,0.39,0.13+0.34*edge));
        // Keep the quiet lens intact. Carry syllables out to the ends of the inset.
        float voice = min(heat,1.0);
        // Only the eyes breathe. The segmented mouth remains quiet between lines.
        if (atRest) voice = klsMouth ? 0.0 : clamp(drive - 0.625,0.0,0.30);
        else if (activeLens && !klsMouth) voice = max(0.085,voice);
        float peak = voice * voice;
        float endFade = 1.0 - smoothstep(0.80+0.23*voice,1.24+0.13*voice,abs(g.x));
        float core = 1.0 - smoothstep(0.040+0.090*voice,0.136+0.103*voice,abs(g.y));
        float leak = exp(-28.0*g.y*g.y);
        vec3 glow = lens * (leak*(0.11+0.70*voice) + core*(0.61+3.45*voice+1.40*peak));
        glow += vec3(0.38) * peak * core;
        if (klsMouth) {
            float segments = 1.0-smoothstep(0.36,0.48,abs(fract(g.x*5.0+0.5)-0.5));
            glow *= segments * (0.055 + smoothstep(0.012,0.30,voice));
        }
        float bounce = lower * (1.0 - smoothstep(0.8,1.45,x));
        slot += well * (glow * back * endFade + lens * (0.045 + 0.64*voice) * bounce * (1.0 - back));
        // Coloured light catches the lip of the cut and falls away on the plate.
        // Stay inside the existing optical footprint at every viewing angle.
        float spill = (1.0 - smoothstep(0.015,0.385,d)) * smoothstep(-0.20,0.035,d);
        float reflection = (0.26*voice + 0.62*peak) * (0.46 + 0.54*lower);
        klsBase = mix(klsBase, slot, cover) + lens * (spill * reflection * endFade);
    }
}
