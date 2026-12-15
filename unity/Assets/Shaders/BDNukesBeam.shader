// BDNukes railgun beam, drawn additively on the camera-facing ribbon a LineRenderer builds from muzzle to tip.
//
// The ribbon's UVs are the beam's frame: u runs 0 at the muzzle to 1 at the impact point, v runs 0..1 across the
// ribbon's width. The vertex colour carries the live tint and fade the C# animates (core thread vs halo). This
// shader turns that flat ribbon into a glowing round beam:
//  - a soft cross-section: brightness falls off from the ribbon's centre line (v = 0.5) to its edges, so the beam
//    reads as a hot filament with a soft glow around it rather than a flat strip;
//  - energy running along the length: 3D value-noise fBm scrolling from muzzle to tip, plus a fast flicker, so the
//    beam shimmers and crackles instead of sitting still;
//  - a brighter, whiter core near the muzzle end that cools towards the impact end;
//  - additive, no depth write, so it stacks with the scene and with the muzzle/impact glows.
// Falls back to the plain additive line material when the shader bundle is missing (see RailgunBeam).
Shader "BDNukes/Beam"
{
    Properties
    {
        _Color ("Beam colour", Color) = (0.55, 0.78, 1, 1)
        _CoreColor ("Core colour", Color) = (0.9, 0.97, 1, 1)
        _Intensity ("Intensity", Float) = 1
        _NoiseScale ("Noise scale along the beam", Float) = 6
        _NoiseSpeed ("Noise scroll speed", Float) = 9
        _Flicker ("Flicker amount", Range(0, 1)) = 0.35
        _CoreSharpness ("Cross-section softness", Range(0.5, 6)) = 2.4
        _Seed ("Noise seed", Float) = 0
    }
    SubShader
    {
        Tags { "Queue" = "Transparent+4" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend One One

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            float4 _Color;
            float4 _CoreColor;
            float _Intensity;
            float _NoiseScale;
            float _NoiseSpeed;
            float _Flicker;
            float _CoreSharpness;
            float _Seed;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            // ---- procedural noise (sin-free hash, stable at the ribbon-scale coordinates used here) ----
            float Hash3(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.zyx + 31.32);
                return frac((p.x + p.y) * p.z);
            }

            float ValueNoise3(float3 p)
            {
                float3 i = floor(p);
                float3 f = frac(p);
                float3 u = f * f * (3.0 - 2.0 * f);
                float n000 = Hash3(i);
                float n100 = Hash3(i + float3(1, 0, 0));
                float n010 = Hash3(i + float3(0, 1, 0));
                float n110 = Hash3(i + float3(1, 1, 0));
                float n001 = Hash3(i + float3(0, 0, 1));
                float n101 = Hash3(i + float3(1, 0, 1));
                float n011 = Hash3(i + float3(0, 1, 1));
                float n111 = Hash3(i + float3(1, 1, 1));
                float a = lerp(lerp(n000, n100, u.x), lerp(n010, n110, u.x), u.y);
                float b = lerp(lerp(n001, n101, u.x), lerp(n011, n111, u.x), u.z);
                return lerp(a, b, u.z);
            }

            float Fbm3(float3 p)
            {
                float sum = 0.0;
                float amp = 0.5;
                [unroll] for (int k = 0; k < 3; k++)
                {
                    sum += amp * ValueNoise3(p);
                    p = p * 2.03 + float3(17.1, 5.3, 11.7);
                    amp *= 0.5;
                }
                return sum / 0.875;
            }

            float4 frag(v2f i) : SV_Target
            {
                float along = i.uv.x;          // 0 at the muzzle, 1 at the impact end
                float across = abs(i.uv.y - 0.5) * 2.0;   // 0 on the centre line, 1 at the ribbon edges

                // soft cross-section: a hot filament down the middle falling off to nothing at the edges
                float profile = exp(-across * across * _CoreSharpness);

                // energy running along the beam: noise scrolling muzzle -> tip, plus a fast flicker
                float scroll = _Time.y * _NoiseSpeed;
                float n = Fbm3(float3(along * _NoiseScale - scroll, _Seed * 13.7, _Seed * 5.1));
                float shimmer = lerp(1.0, 0.45 + 1.25 * n, saturate(_Flicker * 2.0));
                float flick = 1.0 - _Flicker * 0.5 * (0.5 + 0.5 * sin(_Time.y * 47.0 + _Seed * 3.0))
                                 - _Flicker * 0.25 * n;

                // colour: the white-hot core near the muzzle cooling into the beam colour towards the tip
                float3 col = lerp(_CoreColor.rgb, _Color.rgb, saturate(along * 1.4));
                // a touch of extra brightness pulsing down the length, like charge moving along the rails
                float pulse = 0.85 + 0.15 * sin(along * 40.0 - _Time.y * 30.0);

                float3 outCol = col * profile * shimmer * flick * pulse * _Intensity;
                // keep the very centre hot and white
                outCol += _CoreColor.rgb * pow(profile, 3.0) * 0.6;

                return float4(max(outCol, 0.0) * i.color, 0.0);
            }
            ENDCG
        }
    }
    Fallback Off
}