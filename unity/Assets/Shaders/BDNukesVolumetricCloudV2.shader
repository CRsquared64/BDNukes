// BDNukes volumetric nuclear cloud: fireball, cap, stem, dust skirt, base surge, Wilson cloud, condensation
// rings and stem collars, all in one raymarched volume.
//
// The cloud is drawn on a box around it. Each pixel marches a density field built from soft signed-distance
// shapes (a torus-and-dome cap that starts as a ball, a bent round cone for the stem, a ring of dust on the
// ground, thin shells and rings of condensation), displaced and eroded by tiling 3D billow noise.
//
// Motion: the noise is sampled in metres at a fixed physical scale (so billows don't "zoom" as the cap grows)
// and moved by a flow field, the cap's poloidal roll and expansion, the stem's updraft and twist, the skirt's
// outflow, using two phase-offset copies that crossfade (a flow map), so it churns forever without smearing.
//
// Fire: a temperature field hottest along the cap's ring core, flickering with faster convective noise, shown as
// blackbody emission, with soot darkening the outer shell while it burns.
//
// Light: sun through a shadow march with a multiple-scattering approximation (several octaves of falling
// extinction and phase anisotropy), sky light occluded by the cloud above, warm ground bounce from below, the
// fireball's own light, the haze and the EVE overcast. A hue-preserving shoulder keeps the white-hot core from
// clipping to flat white.
//
// KSP renders with more than one camera (near and far): the march is clipped to the current camera's range and to
// the scene depth, so the cameras composite it and terrain hides what's behind it.
Shader "BDNukes/VolumetricCloudV2"
{
    Properties
    {
        _Noise ("Billow noise (3D)", 3D) = "white" {}
        _SimA ("Fireball sim frame A (3D)", 3D) = "black" {}
        _SimB ("Fireball sim frame B (3D)", 3D) = "black" {}
    }
    SubShader
    {
        Tags { "Queue" = "Transparent+10" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always
            Blend One OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 5.0
            #include "UnityCG.cginc"
            #include "BDNukesCloudCommonV2.cginc"

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float4 screenPos : TEXCOORD1;
            };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.pos = UnityWorldToClipPos(o.worldPos);
                o.screenPos = ComputeScreenPos(o.pos);
                return o;
            }

            // ------------------------------------------------------------------------------------------------
            // helpers
            // ------------------------------------------------------------------------------------------------

            float _BDNDbg;   // test only: 1 no sun shadow march, 2 no sky/glow occlusion, 4 cheap first shadow sample, 8 half the samples lit
            sampler2D _BDNukesPartDepth;   // eye depth of the vessels' parts (BDNukes/PartDepth)
            float _BDNukesPartDepthOn;

            fixed4 frag(v2f i, float face : VFACE) : SV_Target
            {
                float3 camW = _WorldSpaceCameraPos;
                float3 rdW = normalize(i.worldPos - camW);
                float3 ro = mul(_WorldToCloud, float4(camW, 1.0)).xyz;
                float3 rd = normalize(mul((float3x3)_WorldToCloud, rdW));

                float2 hit = BoxHit(ro, rd);
                if (hit.y <= max(hit.x, 0.0)) discard;

                float3 camFwd = -UNITY_MATRIX_V[2].xyz;
                float cosA = max(dot(rdW, camFwd), 1e-3);
                float nearT = _ProjectionParams.y / cosA;
                float farT = _ProjectionParams.z / cosA;
                bool front = face > 0;
                if (front != (hit.x >= nearT)) discard;

                float2 uv = i.screenPos.xy / i.screenPos.w;
                float sceneT = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv)) / cosA;
                // parts whose shaders skip the camera depth texture still hide the cloud behind them
                if (_BDNukesPartDepthOn > 0.5) sceneT = min(sceneT, tex2Dlod(_BDNukesPartDepth, float4(uv, 0, 0)).r / cosA);
                float t0 = max(hit.x, nearT);
                float t1 = min(min(hit.y, farT), sceneT);
                // from orbit the planet is drawn by the scaled-space camera, which leaves no depth here: stop the
                // ray where it meets the planet itself, so clouds behind the horizon or limb stay hidden
                if (_Planet.w > 0.0)
                {
                    float3 oc = ro - _Planet.xyz;
                    float b = dot(oc, rd);
                    float c = dot(oc, oc) - _Planet.w * _Planet.w;
                    float disc = b * b - c;
                    if (disc > 0.0)
                    {
                        float tp = -b - sqrt(disc);
                        if (tp > 0.0) t1 = min(t1, tp);
                    }
                }
                // the terrain round the burst, as a height field: nothing is drawn below it. Terrain whose shader leaves no
                // depth (Parallax) can't hide dust under a slope or hill, so the rays stop at the surface themselves
                if (_GroundInfo.z > 0.0)
                {
                    float tLo = t0, tHi = -1.0;
                    bool wasAbove = false;
                    [loop] for (int gi = 0; gi <= 24; gi++)
                    {
                        float tt = lerp(t0, t1, gi / 24.0);
                        float3 q = ro + rd * tt;
                        float2 gu = (q.xz - _GroundInfo.xy) / (2.0 * _GroundInfo.z) + 0.5;
                        bool inside = all(gu > 0.0) && all(gu < 1.0);
                        bool below = inside && q.y < tex2Dlod(_GroundTex, float4(gu, 0, 0)).r;
                        // only a ray that has been above the ground can hit it: a camera on the ground, or a coarse grid
                        // reading a little high at the camera, must not cut the whole ray
                        if (below && wasAbove) { tHi = tt; break; }
                        if (!below) { wasAbove = true; tLo = tt; }
                    }
                    if (tHi > 0.0)
                    {
                        [loop] for (int gb = 0; gb < 5; gb++)
                        {
                            float tm = 0.5 * (tLo + tHi);
                            float3 q = ro + rd * tm;
                            float2 gu = (q.xz - _GroundInfo.xy) / (2.0 * _GroundInfo.z) + 0.5;
                            bool below = all(gu > 0.0) && all(gu < 1.0) && q.y < tex2Dlod(_GroundTex, float4(gu, 0, 0)).r;
                            if (below) tHi = tm; else tLo = tm;
                        }
                        t1 = min(t1, tHi);
                    }
                }
                if (t1 <= t0) discard;

                int steps = (int)_March.x;
                float dt = (t1 - t0) / steps;
                float jitter = IGN(uv * _ScreenParams.xy);
                float sJitter = Hash12(uv * _ScreenParams.xy, 7u);   // the shadow rays' own offset, uncorrelated
                float t = t0 + dt * jitter;

                float sigmaK = _Density.y;
                float3 sun = normalize(_SunDir.xyz);
                float cosSun = dot(rd, sun);
                float cs = _CapCenter.w;
                float shadowLen = 0.45 * cs;
                int sSteps = (int)_March.y;

                float T = 1.0;
                float A = 0.0;   // coverage as seen past the EVE deck
                float3 col = 0.0;
                // adaptive stepping: coarse steps through empty space, half-size steps once inside the cloud (backing
                // up to the entry so the surface isn't stepped over), back to coarse after a few empty samples
                float dtFine = dt * 0.5;
                bool inCloud = false;
                int empty = 0;
                // v2: the expensive light terms (sun shadow march, sky occlusion, fireball occlusion) change slowly along
                // a ray, so they are worked out every other lit sample and reused in between
                float cMs = 0.0, cPowderK = 1.0, cSky = 1.0, cGlowOcc = 1.0, cProbe = 0.0;
                int cAge = 99;
                [loop]
                for (int k = 0; k < 200; k++)
                {
                    if (t >= t1 || T < 0.03) break;   // v2: 0.03 (was 0.015): the last 3 % of the light is invisible
                    float3 p = ro + rd * t;
                    Sample sm = Cloud(p, true);
                    float d = sm.density;
                    if (d > 0.002 && !inCloud)
                    {
                        inCloud = true;
                        empty = 0;
                        float back = dt - dtFine;
                        if (k > 0 && back > 0.0)
                        {
                            t = max(t0, t - back);
                            p = ro + rd * t;
                            sm = Cloud(p, true);
                            d = sm.density;
                        }
                    }
                    float stepLen = inCloud ? dtFine : dt;
                    // Soften dust where the camera depth buffer meets actual ground or structures.
                    // This also follows raised scenery whose surface differs from the planet's PQS altitude.
                    float contactWidth = max(5.0, min(_Skirt.x, _Surge.y) * 0.085);
                    d *= lerp(1.0, smoothstep(0.0, contactWidth, sceneT - t), sm.dust);
                    if (d > 0.002) empty = 0;
                    if (_March.w > 0.5 && d > 0.002) return fixed4(sm.fireN, sm.fireN, sm.fireN, 1.0);
                    if (d > 0.002)
                    {
                        // sunlight through the cloud (refreshed every other lit sample)
                        if (cAge >= 3)
                        {
                            cAge = 0;
                            float od = 0.0;
                            float sl = shadowLen / sSteps;
                            float3 spos = p + sun * sl * frac(sJitter + 0.618034 * k);
                            [loop]
                            for (int j = 0; j < 8; j++)
                            {
                                if (j >= sSteps || fmod(_BDNDbg, 2.0) > 0.5) break;
                                spos += sun * sl;
                                // near the sample the billows themselves cast the shadow (cauliflower relief),
                                // further out the smooth shape is enough
                                od += (j < 1 && _BDNDbg < 3.5 ? Cloud(spos, false).density : CloudCheap(spos)) * sl;
                                sl *= 1.55;
                            }
                            // each lump shades its own far side: a short probe toward the sun
                            if (sm.cap > 0.05)
                            {
                                float h = 0.05 * cs;
                                od += Cloud(p + sun * h, false).density * h * 0.8 * sm.cap;
                            }
                            // multiple scattering: octaves of weaker extinction, softer phase, less energy
                            float msS = 0.0;
                            float ea = 1.0, eb = 1.0, ec = 1.0;
                            [unroll] for (int o = 0; o < 3; o++)
                            {
                                float ph = lerp(HG(cosSun, 0.6 * ec), HG(cosSun, -0.25 * ec), 0.3) * 12.566;
                                msS += eb * exp(-sigmaK * od * ea) * ph;
                                ea *= 0.45; eb *= 0.42; ec *= 0.5;
                            }
                            cMs = msS;
                            // sky from above, occluded by the cloud over this point
                            float occ = _BDNDbg > 1.5 && fmod(_BDNDbg, 4.0) > 1.5 ? 0.0 : 2.0 * CloudCheap(p + float3(0.0, 0.5 * cs, 0.0));
                            cSky = exp(-sigmaK * occ * 0.3 * cs);
                            cGlowOcc = 1.0;
                            float3 fv0 = p - _CapCenter.xyz;
                            float fd20 = dot(fv0, fv0) / max(_Glow.a * _Glow.a, 1.0);
                            if (1.0 / (1.0 + 3.0 * fd20) > 0.02 && sm.cap < 0.5)
                            {
                                float fl = sqrt(dot(fv0, fv0));
                                float3 fdir = -fv0 / max(fl, 1.0);
                                float gl = min(fl, 0.6 * cs) * 0.5;
                                float godd = (CloudCheap(p + fdir * (gl * 0.5)) + CloudCheap(p + fdir * (gl * 1.5))) * gl;
                                cGlowOcc = exp(-sigmaK * godd) * lerp(0.35, 1.0, saturate(0.5 + 0.5 * fdir.y));
                            }
                        }
                        cAge++;
                        float3 ms = cMs;
                        float powder = 1.0 - exp(-2.0 * d * sigmaK * shadowLen * 0.25);
                        float vis = lerp(_SunLow.x, _SunCol.a, sm.hf);
                        float3 direct = _SunCol.rgb * (_SunDir.w * vis) * ms * lerp(0.55, 1.0, powder);

                        // sky from above, occluded by the cloud over this point; ground bounce from below
                        float skyVis = cSky;
                        float3 amb = _Ambient.rgb * lerp(0.55, 1.15, skyVis) + _GroundCol.rgb * (1.0 - sm.hf) * 0.6;
                        // cauliflower shading: the folds between the cap's lumps see little sky and bounce, the lump
                        // tops see it all, so each billow reads as a rounded form (only where the cap is)
                        float fold = smoothstep(0.15, 0.95, sm.billow);
                        float ao = lerp(1.0, lerp(0.48, 1.12, fold), sm.cap);
                        amb *= ao;
                        direct *= lerp(1.0, lerp(0.72, 1.06, fold), sm.cap);
                        // a dusty head (small bursts): the multiple-scattering energy that makes ice cloud glow white would
                        // blow a dust cloud out to cotton, so it takes less direct and sky light, and its lump tops stay tan
                        float dusty = saturate(_Pileus.w) * sm.cap;
                        direct *= lerp(1.0, 0.55, dusty);
                        amb *= lerp(1.0, 0.8, dusty);
                        // ground dust: the bottom of the layer sees little sky (it's under the rest of the dust) and the
                        // folds between its rolling lumps are shaded, so the skirt and surge read as heaped, churning
                        // dust instead of an evenly lit sheet
                        if (sm.dust > 0.01)
                        {
                            float lump = smoothstep(0.2, 0.9, sm.dustLump);
                            amb *= lerp(1.0, lerp(0.72, 1.0, sm.dustUp) * lerp(0.83, 1.08, lump), sm.dust);
                            direct *= lerp(1.0, lerp(0.65, 1.0, sm.dustUp) * lerp(0.70, 1.05, lump), sm.dust);
                        }

                        // soot on the burning shell (where the flicker noise is low), fresh debris colour elsewhere
                        float fireMask = smoothstep(0.3, 0.8, sm.fireN);
                        float3 alb = sm.albedo * lerp(1.0, 0.96, sm.dust);
                        // the lump tops are fresher, paler cloud; the folds hold darker dust
                        alb *= lerp(1.0, lerp(0.82, 1.08, fold), sm.cap);
                        alb = lerp(alb, float3(0.07, 0.06, 0.055), _Fire.w * sm.cap * saturate(0.4 + sm.core) * (1.0 - 0.7 * fireMask));
                        float3 lit = alb * (direct + amb);

                        // the fireball lights its own smoke, the stem and the skirt
                        float3 fv = p - _CapCenter.xyz;
                        float fd2 = dot(fv, fv) / max(_Glow.a * _Glow.a, 1.0);
                        // shadowed by whatever cloud lies between the sample and the fireball (two cheap steps), and
                        // brighter on the side facing it, so the surge and skirt read as lumpy forms, not lit discs
                        float glowFall = 1.0 / (1.0 + 3.0 * fd2);
                        if (glowFall > 0.02 && sm.cap < 0.5) glowFall *= cGlowOcc;
                        lit += alb * _Glow.rgb * glowFall;
                        // the vapour above catches the fire's light from far further: the glowing underside of the veil
                        lit += alb * _Glow.rgb * sm.cond * 0.7 / (1.0 + 0.35 * fd2);

                        // the burning ring: a band of fire inside the cap's vortex core that outlives the fireball,
                        // glimpsed through gaps in the smoke and lighting the cap from inside
                        if (_Ember.x > 0.001 && sm.cap > 0.01)
                        {
                            // hottest along the vortex core, a dull red-orange glow reaching out to the surface,
                            // strongest on the underside and the hanging lobes, broken up by the smoke
                            float ring = exp(-(sm.core * sm.core) / 1.1);
                            float under = lerp(0.35, 1.0, smoothstep(0.35, -0.35, sm.capY));
                            float flick = smoothstep(0.25, 0.85, sm.fireN);
                            float eh = _Ember.y * ring * lerp(0.4, 1.2, flick);
                            lit += Blackbody(eh) * (_Ember.x * sm.cap * ring * under * lerp(0.3, 1.0, flick));
                        }

                        // the simulated fireball's own flame: white-hot where it burns hardest, through yellow and
                        // orange to dull red, with soot darkening the cooled smoke
                        if (sm.simHeat > 0.002)
                        {
                            // saturated fire: the mid temperatures (orange, yellow) carry most of the surface, white only
                            // in the hottest cores; the cooler smoke between the flames goes dark with soot
                            float sh = saturate(pow(saturate(sm.simHeat * 1.15), 0.8));
                            lit = lerp(lit, lit * 0.25, saturate(sh * 2.5));
                            float3 fc = Blackbody(sh);
                            float lum = dot(fc, float3(0.3, 0.59, 0.11));
                            fc = lerp(float3(lum, lum, lum), fc, 1.25);       // a touch more saturation
                            lit += max(fc, 0.0) * _Sim.z;
                        }

                        // the ground fire: flame tongues over the scorched ground, dark smoke between them
                        if (sm.groundHeat > 0.002)
                        {
                            float gh = sm.groundHeat;
                            lit = lerp(lit, lit * 0.3, saturate(gh * 2.0));
                            float3 fc = Blackbody(gh);
                            float lum = dot(fc, float3(0.3, 0.59, 0.11));
                            lit += max(lerp(float3(lum, lum, lum), fc, 1.3), 0.0) * _GroundFire.x;
                        }

                        // incandescence
                        if (_Fire.x > 0.001 && sm.cap > 0.01)
                        {
                            float heat = _Fire.y * saturate(1.0 - 0.5 * sm.core * sm.core);
                            // tongues of flame through the soot: hot where the convective noise is high
                            heat *= lerp(1.0, 0.15 + 1.05 * fireMask, _Fire.z);
                            float3 em = Blackbody(heat) * _Fire.x * sm.cap;
                            lit = lit * (1.0 - saturate(_Fire.x * 0.6) * sm.cap) + em;
                        }

                        float sigma = d * sigmaK;
                        float stepT = exp(-sigma * stepLen);
                        float dk = DeckT(ro, p);
                        col += T * (1.0 - stepT) * lit * dk;
                        A += T * (1.0 - stepT) * dk;
                        T *= stepT;
                        t += stepLen;
                    }
                    else if (inCloud && ++empty < 4)
                    {
                        t += dtFine;                 // a gap between billows: keep the fine steps for a little
                    }
                    else
                    {
                        inCloud = false;
                        t += max(dt * 1.6, sm.skip); // jump across empty space
                    }
                }

                float a = A * _March.z;
                col *= _March.z;
                col = lerp(col, _HazeCol.rgb * a, _HazeCol.a);
                // hue-preserving shoulder: the white-hot core keeps its gradient instead of clipping
                float m = max(max(col.r, col.g), col.b);
                if (m > 0.85) col *= (0.85 + (1.0 - exp(-(m - 0.85) * 1.6)) * 0.6) / m;
                return fixed4(col, a);
            }
            ENDCG
        }
    }
    Fallback Off
}
