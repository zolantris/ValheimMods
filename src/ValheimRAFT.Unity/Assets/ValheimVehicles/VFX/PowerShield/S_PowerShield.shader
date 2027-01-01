Shader "Custom/PowerShield"
{
    Properties
    {
        [HDR] _ShieldColor ("Shield Health Color", Color) = (0.18, 0.68, 1.0, 0.62)
        _Opacity ("Opacity", Range(0.05, 1.0)) = 0.62
        _FresnelPower ("Fresnel Rim Power", Range(0.5, 8.0)) = 2.4
        _TileScale ("Adaptive World Tile Scale", Range(0.1, 4.0)) = 0.75
        _CrackIntensity ("Damage Crack Intensity", Range(0.0, 1.0)) = 0.0
        _DistortionStrength ("Impact Distortion Strength", Range(0.0, 1.0)) = 0.0
        _HitPoint ("World Hit Point", Vector) = (0, 0, 0, 0)
        _RippleRadius ("Impact Ripple Radius", Range(0.5, 15.0)) = 4.5
        _PulseSpeed ("Energy Pulse Speed", Range(0.0, 8.0)) = 1.6
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+2"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
        }

        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off
        Lighting Off
        ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                float3 viewDir : TEXCOORD2;
                float hitFactor : TEXCOORD3;
                UNITY_FOG_COORDS(4)
            };

            half4 _ShieldColor;
            half _Opacity;
            half _FresnelPower;
            float _TileScale;
            half _CrackIntensity;
            half _DistortionStrength;
            float4 _HitPoint;
            float _RippleRadius;
            float _PulseSpeed;

            float2 Hash22(float2 p)
            {
                p = float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)));
                return frac(sin(p) * 43758.5453);
            }

            // Procedural Voronoi edge distance for adaptive energy grid and progressive damage cracks.
            float VoronoiEdge(float2 uv)
            {
                float2 n = floor(uv);
                float2 f = frac(uv);
                float md1 = 8.0;
                float md2 = 8.0;
                for (int j = -1; j <= 1; j++)
                {
                    for (int i = -1; i <= 1; i++)
                    {
                        float2 g = float2((float)i, (float)j);
                        float2 o = Hash22(n + g);
                        float2 r = g + o - f;
                        float d = dot(r, r);
                        if (d < md1)
                        {
                            md2 = md1;
                            md1 = d;
                        }
                        else if (d < md2)
                        {
                            md2 = d;
                        }
                    }
                }
                return sqrt(md2) - sqrt(md1);
            }

            float TriplanarVoronoi(float3 worldPos, float3 worldNormal, float scale)
            {
                float3 blend = abs(worldNormal);
                blend = pow(blend, 4.0);
                blend /= max(dot(blend, float3(1.0, 1.0, 1.0)), 1e-4);

                float vx = VoronoiEdge(worldPos.zy * scale);
                float vy = VoronoiEdge(worldPos.xz * scale);
                float vz = VoronoiEdge(worldPos.xy * scale);
                return vx * blend.x + vy * blend.y + vz * blend.z;
            }

            v2f vert (appdata v)
            {
                v2f o;
                float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                float3 worldNormal = UnityObjectToWorldNormal(v.normal);

                // Impact distortion wave centered at _HitPoint.
                float distToHit = length(worldPos - _HitPoint.xyz);
                float safeRadius = max(_RippleRadius, 0.5);
                float falloff = saturate(1.0 - distToHit / safeRadius);
                float rippleWave = sin(distToHit * 6.0 - _Time.y * 18.0) * falloff * _DistortionStrength;
                worldPos += normalize(worldNormal + 1e-5) * (rippleWave * 0.18);

                o.worldPos = worldPos;
                o.worldNormal = normalize(worldNormal + 1e-5);
                o.viewDir = normalize(_WorldSpaceCameraPos - worldPos);
                o.hitFactor = falloff * _DistortionStrength;
                o.vertex = mul(UNITY_MATRIX_VP, float4(worldPos, 1.0));
                UNITY_TRANSFER_FOG(o, o.vertex);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float3 n = normalize(i.worldNormal);
                float3 v = normalize(i.viewDir);
                float ndotv = abs(dot(n, v));
                float fresnel = pow(saturate(1.0 - ndotv), _FresnelPower);

                // Adaptive world-space triplanar energy lattice.
                float3 animatedPos = i.worldPos + float3(0.0, _Time.y * _PulseSpeed * 0.12, 0.0);
                float cellEdge = TriplanarVoronoi(animatedPos, n, _TileScale);
                float gridLine = 1.0 - smoothstep(0.03, 0.10, cellEdge);

                // Progressive cracks appear and widen as _CrackIntensity ramps from 0 -> 1.
                float crackEdge = TriplanarVoronoi(i.worldPos * 1.35 + float3(3.1, 7.4, 2.2), n, _TileScale * 0.85);
                float crackThreshold = lerp(0.015, 0.14, _CrackIntensity);
                float crackMask = (1.0 - smoothstep(0.005, crackThreshold, crackEdge)) * step(0.01, _CrackIntensity) * _CrackIntensity;

                // Impact ripple highlight ring around _HitPoint.
                float distToHit = length(i.worldPos - _HitPoint.xyz);
                float rippleRing = saturate(sin(distToHit * 8.0 - _Time.y * 22.0) * 0.5 + 0.5) * i.hitFactor;

                half3 baseRgb = _ShieldColor.rgb;
                half3 rimRgb = lerp(baseRgb, half3(1.0, 1.0, 1.0), 0.35);
                half3 crackRgb = half3(1.0, 0.35, 0.12);
                half3 hitRgb = half3(1.0, 0.92, 0.78);

                half3 finalRgb = baseRgb * (0.45 + 0.55 * gridLine) + rimRgb * fresnel * 0.9;
                finalRgb = lerp(finalRgb, crackRgb * 1.6, saturate(crackMask * 0.9));
                finalRgb += hitRgb * rippleRing * 1.35;

                half alpha = saturate((0.18 + fresnel * 0.55 + gridLine * 0.22 + crackMask * 0.35 + rippleRing * 0.4) * _Opacity);
                half4 col = half4(finalRgb, alpha);
                UNITY_APPLY_FOG(i.fogCoord, col);
                return col;
            }
            ENDCG
        }
    }
}
