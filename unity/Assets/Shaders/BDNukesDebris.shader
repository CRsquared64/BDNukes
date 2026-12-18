// BDNukes baked debris: draws a pre-simulated N-body breakup (RUNA-KSP, .bnbake) as camera-facing billboards.
//
// The whole bake lives in two GPU buffers, uploaded once. Per frame the CPU only sets a snapshot pair and a blend, so
// 100,000+ fragments cost no CPU time at all: this vertex shader reads the two bracketing snapshots, advances each along
// a circular orbit to the current time (so a fragment orbits between snapshots instead of cutting a chord), crossfades,
// colours the fragment from the body's own colour map (by where it sat inside the moon) and billboards it.
// Draw with Graphics.DrawProcedural(material, bounds, Triangles, N * 6) on the scaled-space layer.
Shader "BDNukes/Debris"
{
    Properties
    {
        _BodyTex ("Body colour map", 2D) = "grey" {}
        _Tint ("Fallback tint", Color) = (0.56, 0.55, 0.53, 1)
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "UnityCG.cginc"

            StructuredBuffer<uint> _Snap;       // [(snapshot * _N + i) * 2]: lo16 x | hi16 y, then lo16 z | hi16 status (int16 / 32767 * scale)
            StructuredBuffer<float> _Scale;     // per snapshot
            StructuredBuffer<uint> _Local;      // per fragment: int8 x, y, z (/127): where it sat inside the moon, in moon radii

            sampler2D _BodyTex;
            float4 _Tint;
            float4x4 _ToWorld;                  // bake units -> scaled space (planet position, frame, basis, orbit radius)
            float4x4 _BakeToBody;               // rotation: bake-frame direction -> the body's texture frame
            float4 _Sun;                        // xyz: unit vector from the planet to the sun, w: planet shadow radius (scaled units)
            float3 _Planet;                     // planet centre, scaled space
            float _N;
            float _SA, _SB;                     // snapshot indices
            float _TA, _TB, _TNow;              // normalised times
            float _Blend;
            float _Size;                        // fragment radius, scaled units
            float _MinPx;                       // never smaller than this many pixels (radius)
            float _Heat;                        // 0 cold .. 1 molten interior glowing
            float _HasTex;
            float _Alpha;
            float _Gain;                        // overall brightness

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 q : TEXCOORD0;
                fixed4 col : COLOR;
            };

            float3 Decode(uint2 d, float scale, out uint status)
            {
                int x = ((int)(d.x << 16)) >> 16;
                int y = ((int)d.x) >> 16;
                int z = ((int)(d.y << 16)) >> 16;
                status = d.y >> 16;
                return float3(x, y, z) * (scale / 32767.0);
            }

            float3 Orbit(float3 p, float dt)        // advance along a circular orbit about +z (GM = 1)
            {
                float r = max(length(p.xy), 0.03);
                float a = dt * rsqrt(r * r * r);
                float s, c;
                sincos(a, s, c);
                return float3(c * p.x - s * p.y, s * p.x + c * p.y, p.z);
            }

            float Hash(float n) { return frac(sin(n * 12.9898) * 43758.5453); }

            v2f vert(uint vid : SV_VertexID)
            {
                v2f o;
                uint id = vid / 6u, k = vid % 6u;
                static const float2 corner[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };
                float2 cq = corner[k];
                o.q = cq;
                o.col = 0;
                o.pos = float4(2, 2, 2, 1);          // off-screen unless drawn

                uint sa = (uint)_SA, sb = (uint)_SB, stA, stB;
                uint ia = (sa * (uint)_N + id) * 2u, ib = (sb * (uint)_N + id) * 2u;
                float3 pa = Decode(uint2(_Snap[ia], _Snap[ia + 1u]), _Scale[sa], stA);
                float3 pb = Decode(uint2(_Snap[ib], _Snap[ib + 1u]), _Scale[sb], stB);
                if (stA != 0u || (stB != 0u && _Blend < 0.5)) return o;

                float3 p;
                if (sa == sb) p = Orbit(pa, _TNow - _TA);
                else
                {
                    float3 qa = Orbit(pa, _TNow - _TA);
                    float3 qb = Orbit(pb, _TNow - _TB);
                    float w = _Blend * _Blend * (3.0 - 2.0 * _Blend);
                    p = lerp(qa, qb, w);
                }
                float4 wp = mul(_ToWorld, float4(p, 1));
                float4 c = mul(UNITY_MATRIX_VP, float4(wp.xyz, 1));
                if (c.w <= 0.0) return o;

                // billboard: radius in pixels = max(physical size on screen, _MinPx)
                float projScale = UNITY_MATRIX_P[1][1] * _ScreenParams.y * 0.5;
                float px = max(_MinPx, _Size * projScale / c.w);
                c.xy += cq * px * 2.0 / _ScreenParams.xy * c.w;
                o.pos = c;

                // colour: the body's own map by where the fragment sat inside the moon, a rock-and-molten interior underneath
                uint lp = _Local[id];
                float3 ld = float3((int)(lp << 24) >> 24, (int)(lp << 16) >> 24, (int)(lp << 8) >> 24) / 127.0;
                float depth = max(length(ld), 1e-4);
                float3 dir = ld / depth;
                float3 bd = normalize(mul((float3x3)_BakeToBody, dir));
                float2 uv = float2(0.5 + atan2(bd.z, bd.x) * 0.15915494, 0.5 + asin(clamp(bd.y, -1.0, 1.0)) * 0.31830989);
                float3 surf = _HasTex > 0.5 ? tex2Dlod(_BodyTex, float4(uv, 0, 0)).rgb : _Tint.rgb * (0.78 + 0.4 * Hash(id + 0.3));
                float shell = smoothstep(0.55, 0.97, depth);
                float3 rock = _Tint.rgb * 0.55;
                float3 base = lerp(rock, surf, shell);
                float3 molten = float3(1.0, 0.42, 0.10) * (1.4 - 0.8 * shell);
                float hot = saturate(_Heat * (1.0 - 0.6 * shell));
                float3 col = lerp(base, molten, hot) + molten * hot * 0.18;

                // planet shadow (a cylinder behind the planet) and a little per-fragment variation
                float3 rs = wp.xyz - _Planet;
                float along = dot(rs, _Sun.xyz);
                float sh = 1.0;
                if (along < 0.0) sh = lerp(0.07, 1.0, smoothstep(0.0, 1.0, ((length(rs - _Sun.xyz * along) / _Sun.w) - 0.97) / 0.08));
                col *= _Gain * sh * (0.85 + 0.3 * Hash(id * 1.7));
                o.col = fixed4(col, _Alpha);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float r2 = dot(i.q, i.q);
                if (r2 > 1.0) discard;
                return fixed4(i.col.rgb, i.col.a * (1.0 - 0.45 * r2));
            }
            ENDCG
        }
    }
    Fallback Off
}
