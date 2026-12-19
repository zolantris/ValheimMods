Shader "ValheimVehicles/UnderwaterCameraEffect"
{
    Properties
    {
        _MainTex ("Screen Texture", 2D) = "white" {}
        _ShallowColor ("Shallow Water Tint", Color) = (0.078, 0.322, 0.420, 0.075)
        _DeepColor ("Deep Water Color", Color) = (0.045, 0.220, 0.310, 0.96)
        _FresnelColor ("Fresnel Edge Tint", Color) = (0.22, 0.55, 0.68, 0.35)
        _Density ("Depth Absorption Density", Range(0.005, 0.5)) = 0.065
        _DeepStartDistance ("Deep Color Start Distance", Range(0.0, 150.0)) = 18.0
        _Distortion ("Water Refraction Distortion", Range(0.0, 0.015)) = 0.001
        _BlurStrength ("Distance Blur Strength", Range(0.0, 4.0)) = 1.5
        _WaterLevel ("World Water Level Y", Float) = 30.0
        _RippleStrength ("Ripple Strength", Range(0.0, 0.25)) = 0.045
        _RippleScale ("Ripple Scale", Range(0.1, 4.0)) = 0.85
        _RippleSpeed ("Ripple Speed", Range(0.0, 3.0)) = 0.65
    }

    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            sampler2D _CameraDepthTexture;

            float4x4 _InvViewProj;
            int _DryZoneCount;
            float4x4 _DryZoneInvMatrices[16];

            float4 _ShallowColor;
            float4 _DeepColor;
            float4 _FresnelColor;
            float _Density;
            float _DeepStartDistance;
            float _Distortion;
            float _BlurStrength;
            float _WaterLevel;
            float _RippleStrength;
            float _RippleScale;
            float _RippleSpeed;

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float3 ReconstructWorldPos(float2 uv, float rawDepth)
            {
                // GL.GetGPUProjectionMatrix(proj, renderIntoTexture: false) keeps standard OpenGL-style
                // NDC Y (-1 bottom, +1 top), matching Unity's uv.y (0 bottom, 1 top) without flipping.
                float2 ndcXY = uv * 2.0 - 1.0;
                float4 clipPos = float4(ndcXY, rawDepth, 1.0);
                float4 worldPos = mul(_InvViewProj, clipPos);
                return worldPos.xyz / max(abs(worldPos.w), 1e-5);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float rawDepth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.uv);
                float3 worldPos = ReconstructWorldPos(i.uv, rawDepth);
                float3 camPos = _WorldSpaceCameraPos;
                float3 toWorld = worldPos - camPos;
                float dist = length(toWorld);
                float3 rayDir = toWorld / max(dist, 1e-5);

                // Cap upward rays at the ocean surface so looking up from shallow water stays clear.
                float waterThickness = dist;
                if (rayDir.y > 0.01)
                {
                    float distToSurface = max(0.0, _WaterLevel - camPos.y) / rayDir.y;
                    waterThickness = min(waterThickness, distToSurface);
                }

                float deepThickness = max(0.0, waterThickness - _DeepStartDistance);
                float absorption = 1.0 - exp(-deepThickness * _Density);

                float motionMask = step(0.0001, _RippleSpeed);
                float t = _Time.y * _RippleSpeed;
                // Soft directional sun-shaft shimmer (avoids 3D sin*cos polka-dot/bubble grids on distant water).
                float angle = atan2(rayDir.z, rayDir.x);
                float shaftA = sin(angle * 5.0 + t * 0.45) * 0.5 + 0.5;
                float shaftB = sin(angle * 9.0 - t * 0.30 + rayDir.y * 2.0) * 0.5 + 0.5;
                float sunShaft = pow(shaftA * shaftB, 2.0) * saturate(rayDir.y * 0.8 + 0.45) * motionMask;
                float ripple = sunShaft * _RippleStrength * 0.45;

                // Subtle, depth-faded refraction shimmer (zero distortion on foreground/player).
                float2 flowOffset = float2(sin(i.uv.y * 12.0 + t * 1.1), cos(i.uv.x * 10.0 - t * 0.9)) * motionMask;
                float distFade = saturate((waterThickness - 3.0) * 0.15);
                float2 refractedUV = saturate(i.uv + flowOffset * _Distortion * distFade);
                fixed3 sceneColor = tex2D(_MainTex, refractedUV).rgb;

                // Distance-based 5-tap underwater blur.
                float blurPixels = _BlurStrength * saturate(waterThickness * 0.08);
                float2 blurStep = _MainTex_TexelSize.xy * blurPixels;
                fixed3 b0 = tex2D(_MainTex, saturate(refractedUV + float2( blurStep.x,  blurStep.y))).rgb;
                fixed3 b1 = tex2D(_MainTex, saturate(refractedUV + float2(-blurStep.x,  blurStep.y))).rgb;
                fixed3 b2 = tex2D(_MainTex, saturate(refractedUV + float2( blurStep.x, -blurStep.y))).rgb;
                fixed3 b3 = tex2D(_MainTex, saturate(refractedUV + float2(-blurStep.x, -blurStep.y))).rgb;
                fixed3 blurred = (sceneColor * 2.0 + b0 + b1 + b2 + b3) / 6.0;
                sceneColor = lerp(sceneColor, blurred, step(0.01, _BlurStrength));

                // Beer-Lambert wavelength absorption.
                float3 rgbTransmit = exp(-waterThickness * float3(0.14, 0.05, 0.02));
                sceneColor *= rgbTransmit;

                // View-based underwater horizon scatter.
                float fresnel = pow(1.0 - saturate(abs(rayDir.y)), 2.5) * saturate(waterThickness * 1.5);
                fixed3 baseColor = lerp(_ShallowColor.rgb, _DeepColor.rgb, saturate(absorption));
                baseColor += _FresnelColor.rgb * (fresnel * _FresnelColor.a + ripple);

                float sunFactor = lerp(0.28, 1.0, saturate(dot(float3(0.0, 1.0, 0.0), _WorldSpaceLightPos0.xyz) * 0.85 + 0.35));
                float submersionDepth = max(0.0, _WaterLevel - camPos.y);
                float depthDim = lerp(0.35, 1.0, exp(-submersionDepth * 0.035));
                baseColor *= sunFactor * depthDim;

                float alpha = lerp(_ShallowColor.a, _DeepColor.a, saturate(absorption + fresnel * 0.2));
                alpha = saturate(alpha + ripple * 0.5);

                fixed3 finalColor = lerp(sceneColor, baseColor, alpha);
                return fixed4(finalColor, 1.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
