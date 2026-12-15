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
        _EdgeFade ("Endpoint Soft Fade", Range(0.0, 0.25)) = 0.06
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Blend Source", Float) = 5 // SrcAlpha
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Blend Destination", Float) = 1 // One (Additive)
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
        }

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

            v2f vert (appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex) + (_ScrollSpeed.xy * _Time.y);
                o.rawUv = v.uv;
                o.color = v.color;
                UNITY_TRANSFER_FOG(o, o.vertex);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                half mask = tex2D(_MainTex, i.uv).r;
                mask = pow(saturate(mask), _Contrast);

                // Travelling energy pulse along the beam (source u=0 -> destination u=1)
                half pulsePhase = frac(i.rawUv.x - _Time.y * _PulseSpeed);
                half pulse = smoothstep(0.0, _PulseWidth, pulsePhase) * (1.0 - smoothstep(_PulseWidth, _PulseWidth * 2.0, pulsePhase));
                half energyBoost = 1.0 + (pulse * _PulseIntensity);

                // Soft fade at the connection endpoints
                half endFade = smoothstep(0.0, max(_EdgeFade, 0.001), i.rawUv.x) *
                               smoothstep(0.0, max(_EdgeFade, 0.001), 1.0 - i.rawUv.x);

                half4 tint = _Color * i.color;
                half4 col;
                col.rgb = tint.rgb * mask * _Intensity * energyBoost * endFade;
                col.a = saturate(mask * tint.a * endFade);

                UNITY_APPLY_FOG_COLOR(i.fogCoord, col, fixed4(0, 0, 0, 0));
                return col;
            }
            ENDCG
        }
    }
}