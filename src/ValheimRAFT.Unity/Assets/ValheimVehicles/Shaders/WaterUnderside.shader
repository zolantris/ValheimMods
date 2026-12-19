Shader "ValheimVehicles/WaterUnderside"
{
    Properties
    {
        _ShallowColor ("Snell Window Tint", Color) = (0.14, 0.45, 0.56, 0.16)
        _DeepColor ("Grazing Reflection Color", Color) = (0.04, 0.19, 0.28, 0.86)
        _HighlightColor ("Wave Crest Highlight", Color) = (0.45, 0.78, 0.88, 0.45)
        _SnellPower ("Snell Window Falloff", Range(1.0, 6.0)) = 2.6
        _WaveSpeed ("Surface Shimmer Speed", Range(0.0, 3.0)) = 0.75
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent-100"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Cull Front
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
            };

            float4 _ShallowColor;
            float4 _DeepColor;
            float4 _HighlightColor;
            float _SnellPower;
            float _WaveSpeed;

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // Only render when camera is below this water surface fragment.
                clip(i.worldPos.y - _WorldSpaceCameraPos.y);

                float t = _Time.y * _WaveSpeed;
                float3 wp = i.worldPos * 0.45;
                float waveA = sin(wp.x * 1.1 + wp.z * 0.8 + t * 1.2);
                float waveB = cos(wp.z * 1.5 - wp.x * 0.9 - t * 0.95);
                float ripple = (waveA * 0.5 + waveB * 0.5);

                // Downward-facing normal perturbed by gentle surface ripples.
                float3 n = normalize(-i.worldNormal + float3(waveA, 0.0, waveB) * 0.12);
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.worldPos);
                float ndotv = saturate(dot(n, viewDir));

                // Snell's window: clear skybox passthrough overhead, darkening smoothly toward grazing angles.
                float grazing = pow(1.0 - ndotv, _SnellPower);

                float sunFactor = lerp(0.32, 1.0, saturate(dot(float3(0.0, 1.0, 0.0), _WorldSpaceLightPos0.xyz) * 0.85 + 0.35));
                float crest = pow(saturate(ripple * 0.5 + 0.5), 3.0) * _HighlightColor.a;

                fixed3 color = lerp(_ShallowColor.rgb, _DeepColor.rgb, grazing);
                color += _HighlightColor.rgb * crest * (0.4 + 0.6 * ndotv);
                color *= sunFactor;

                float alpha = lerp(_ShallowColor.a, _DeepColor.a, grazing);
                alpha = saturate(alpha + crest * 0.15);

                return fixed4(color, alpha);
            }
            ENDCG
        }
    }

    Fallback Off
}
