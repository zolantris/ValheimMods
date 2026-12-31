Shader "Custom/EitrTransferBeam"
{
    Properties
    {
        [MainTexture] _MainTex ("Mask Texture (Black = Transparent, White = Glow)", 2D) = "white" {}
        [HDR] _Color ("HDR Glow Tint", Color) = (0.7, 0.25, 1.8, 1.0)
        _ScrollSpeed ("Scroll Speed (X, Y)", Vector) = (-2.5, 0.0, 0.0, 0.0)
        _Intensity ("Glow Multiplier", Range(0.0, 10.0)) = 1.8
        _Contrast ("Mask Contrast / Power", Range(0.2, 5.0)) = 1.2
        _PulseSpeed ("Energy Pulse Speed", Range(0.0, 15.0)) = 2.5
        _PulseWidth ("Energy Pulse Width", Range(0.05, 1.0)) = 0.35
        _PulseIntensity ("Energy Pulse Boost", Range(0.0, 5.0)) = 1.5
        _EdgeFade ("Endpoint Soft Fade", Range(0.0, 0.25)) = 0.08
        _RadialSoftness ("Cross-Beam Radial Softness", Range(0.2, 6.0)) = 1.85
        _CoreOpacity ("Core Opacity", Range(0.05, 1.0)) = 0.72
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Blend Source", Float) = 5 // SrcAlpha
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Blend Destination", Float) = 1 // One (Additive)
        [Enum(UnityEngine.Rendering.BlendOp)] _BlendOp ("Blend Operation", Float) = 4 // Max (idempotent for dual-queue 2499+3001)
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent+1"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
        }

        BlendOp [_BlendOp]
        Blend [_SrcBlend] [_DstBlend]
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
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 rawUv : TEXCOORD2;
                UNITY_FOG_COORDS(1)
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            half4 _Color;
            float4 _ScrollSpeed;
            half _Intensity;
            half _Contrast;
            half _PulseSpeed;
            half _PulseWidth;
            half _PulseIntensity;
            half _EdgeFade;
            half _RadialSoftness;
            half _CoreOpacity;

            v2f vert (appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex) + float2(frac(_ScrollSpeed.x * _Time.y), 0.0);
                o.rawUv = v.uv;
                o.color = v.color;
                UNITY_TRANSFER_FOG(o, o.vertex);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                // Dual-layer braided lightning: max/additive blend preserves crisp tendrils instead of dimming them
                half maskA = tex2D(_MainTex, float2(frac(i.uv.x), saturate(i.uv.y))).r;
                float2 uvB = float2(
                    frac(i.uv.x * 1.35 - _ScrollSpeed.x * 0.45 * _Time.y),
                    saturate(1.0 - i.uv.y));
                half maskB = tex2D(_MainTex, uvB).r;
                half mask = saturate(max(maskA, maskB * 0.85) + (maskA * maskB * 0.65));
                mask = pow(mask, _Contrast);

                // Gentle outer-edge fade + hard zero at quad border so bilinear/mipmap edges never show a 1px line
                half distFromCenter = abs(i.rawUv.y - 0.5) * 2.0;
                half borderMask = smoothstep(1.0, 0.92, distFromCenter);
                half radialFade = pow(saturate(1.0 - distFromCenter), max(_RadialSoftness, 0.2)) * borderMask;

                // Travelling energy pulse along the beam (source u=0 -> destination u=1)
                half pulsePhase = frac(i.rawUv.x - _Time.y * _PulseSpeed);
                half pulse = smoothstep(0.0, _PulseWidth, pulsePhase) * (1.0 - smoothstep(_PulseWidth, _PulseWidth * 2.0, pulsePhase));
                half energyBoost = 1.0 + (pulse * _PulseIntensity);

                // Soft fade at the connection endpoints (disabled when _EdgeFade <= 0)
                half endFade = _EdgeFade > 0.0001
                    ? smoothstep(0.0, _EdgeFade, i.rawUv.x) * smoothstep(0.0, _EdgeFade, 1.0 - i.rawUv.x)
                    : 1.0;

                half shape = mask * radialFade * endFade;
                half4 tint = _Color * i.color;

                // Subtle white-hot lightning core on the brightest strands, translucent purple Eitr glow around them
                half hotCore = smoothstep(0.65, 0.98, mask);
                half3 beamRgb = lerp(tint.rgb, half3(1.0, 0.96, 1.0), hotCore * 0.45);

                half4 col;
                col.rgb = beamRgb * shape * _Intensity * energyBoost;
                col.a = saturate(tint.a * _CoreOpacity);

                UNITY_APPLY_FOG_COLOR(i.fogCoord, col, fixed4(0, 0, 0, 0));
                return col;
            }
            ENDCG
        }
    }
}