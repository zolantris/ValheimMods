Shader "ValheimVehicles/UnderwaterShell"
{
    Properties
    {
        _ShallowColor ("Shallow Water Tint", Color) = (0.078, 0.322, 0.420, 0.075)
        _DeepColor ("Deep Water Color", Color) = (0.045, 0.220, 0.310, 0.96)
        _FresnelColor ("Fresnel Edge Tint", Color) = (0.22, 0.55, 0.68, 0.35)
        _Density ("Depth Absorption Density", Range(0.005, 0.5)) = 0.065
        _DeepStartDistance ("Deep Color Start Distance", Range(0.0, 150.0)) = 18.0
        _Distortion ("Water Refraction Distortion", Range(0.0, 0.015)) = 0.001
        _BlurStrength ("Distance Blur Strength", Range(0.0, 4.0)) = 1.5
        _MinAlpha ("Minimum Shell Alpha", Range(0.0, 0.5)) = 0.12
        _MaxAlpha ("Maximum Shell Alpha", Range(0.5, 1.0)) = 0.98
        _WaterLevel ("World Water Level Y", Float) = 30.0
        _RippleStrength ("Ripple Strength", Range(0.0, 0.25)) = 0.045
        _RippleScale ("Ripple Scale", Range(0.1, 4.0)) = 0.85
        _RippleSpeed ("Ripple Speed", Range(0.0, 3.0)) = 0.65
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent-101"
            "IgnoreProjector" = "True"
        }

        // Named GrabPass shares one screen capture per frame across all underwater shells.
        GrabPass { "_UnderwaterShellGrabTex" }

        Pass
        {
            Cull Front
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            // Ensure overlapping or nested underwater shells only render once per pixel
            // (prevents double-darkening and Z-fighting flicker between adjacent masks).
            Stencil
            {
                Ref 4
                Comp NotEqual
                Pass Replace
            }

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                float4 screenPos : TEXCOORD2;
                float viewDepth : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            sampler2D _CameraDepthTexture;
            sampler2D _UnderwaterShellGrabTex;
            float4 _UnderwaterShellGrabTex_TexelSize;

            int _DryZoneCount;
            float4x4 _DryZoneInvMatrices[16];

            float _MinAlpha;
            float _MaxAlpha;
            float _RippleScale;

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(float4, _ShallowColor)
                UNITY_DEFINE_INSTANCED_PROP(float4, _DeepColor)
                UNITY_DEFINE_INSTANCED_PROP(float4, _FresnelColor)
                UNITY_DEFINE_INSTANCED_PROP(float, _Density)
                UNITY_DEFINE_INSTANCED_PROP(float, _DeepStartDistance)
                UNITY_DEFINE_INSTANCED_PROP(float, _Distortion)
                UNITY_DEFINE_INSTANCED_PROP(float, _BlurStrength)
                UNITY_DEFINE_INSTANCED_PROP(float, _RippleStrength)
                UNITY_DEFINE_INSTANCED_PROP(float, _RippleSpeed)
                UNITY_DEFINE_INSTANCED_PROP(float, _WaterLevel)
                UNITY_DEFINE_INSTANCED_PROP(float, _SelfDryZoneIndex)
            UNITY_INSTANCING_BUFFER_END(Props)

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.screenPos = ComputeScreenPos(o.pos);
                o.viewDepth = -UnityObjectToViewPos(v.vertex).z;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float waterLevel = UNITY_ACCESS_INSTANCED_PROP(Props, _WaterLevel);
                float density = UNITY_ACCESS_INSTANCED_PROP(Props, _Density);
                float deepStartDistance = UNITY_ACCESS_INSTANCED_PROP(Props, _DeepStartDistance);
                float distortion = UNITY_ACCESS_INSTANCED_PROP(Props, _Distortion);
                float blurStrength = UNITY_ACCESS_INSTANCED_PROP(Props, _BlurStrength);
                float rippleStrength = UNITY_ACCESS_INSTANCED_PROP(Props, _RippleStrength);
                float rippleSpeed = UNITY_ACCESS_INSTANCED_PROP(Props, _RippleSpeed);
                float selfZoneIndex = UNITY_ACCESS_INSTANCED_PROP(Props, _SelfDryZoneIndex);

                // Discard fragments above the world water surface so half-submerged
                // or surfaced hulls cleanly clip at the exact waterline.
                clip(waterLevel - i.worldPos.y);

                // Discard any shell fragment that lies inside ANOTHER overlapping, adjacent,
                // or nested dry WaterZone (skip self so sloped convex-hull faces never self-discard).
                for (int z = 0; z < _DryZoneCount; z++)
                {
                    if (abs((float)z - selfZoneIndex) < 0.5) continue;
                    float3 dryLocal = mul(_DryZoneInvMatrices[z], float4(i.worldPos, 1.0)).xyz;
                    if (abs(dryLocal.x) < 0.505 && abs(dryLocal.y) < 0.505 && abs(dryLocal.z) < 0.505)
                    {
                        discard;
                    }
                }

                // Compute distance from this shell surface to the scene geometry behind it.
                float2 screenUV = i.screenPos.xy / max(i.screenPos.w, 1e-5);
                float rawSceneDepth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, screenUV);
                float linearSceneDepth = LinearEyeDepth(rawSceneDepth);
                float waterThickness = max(0.0, linearSceneDepth - i.viewDepth);

                // For upward-looking rays, cap waterThickness to the actual distance from this shell
                // fragment to the ocean surface (waterLevel) so looking up through shallow water
                // doesn't treat the far-plane sky as 1000m of opaque deep ocean.
                float3 rayDir = normalize(i.worldPos - _WorldSpaceCameraPos);
                if (rayDir.y > 0.01)
                {
                    float distToSurface = max(0.0, waterLevel - i.worldPos.y) / rayDir.y;
                    waterThickness = min(waterThickness, distToSurface);
                }

                // Exponential depth absorption starting after _DeepStartDistance:
                // shallow Valheim waters stay clear up to _DeepStartDistance, then fade smoothly into deep ocean.
                float deepThickness = max(0.0, waterThickness - deepStartDistance);
                float absorption = 1.0 - exp(-deepThickness * density);

                float motionMask = step(0.0001, rippleSpeed);
                float t = _Time.y * rippleSpeed;
                float3 wp = i.worldPos * _RippleScale;

                // Domain-warped swirling ocean currents (avoids regular sin*cos polka-dot/circle grids).
                float3 warp;
                warp.x = sin(wp.z * 0.53 + wp.y * 0.37 + t * 0.55) * 0.85 +
                         cos(wp.y * 0.71 - wp.x * 0.29 - t * 0.41) * 0.45;
                warp.y = sin(wp.x * 0.49 - wp.z * 0.31 + t * 0.47) * 0.75 +
                         cos(wp.z * 0.67 + wp.y * 0.23 - t * 0.36) * 0.40;
                warp.z = sin(wp.y * 0.59 + wp.x * 0.43 - t * 0.52) * 0.85 +
                         cos(wp.x * 0.63 - wp.z * 0.39 + t * 0.44) * 0.45;

                float3 q = wp + warp * motionMask;

                // Non-orthogonal layered current bands (sums, not sin*cos lattice products).
                float bandA = sin(dot(q, float3(0.68, 0.29, 0.67)) + t * 0.75) * motionMask;
                float bandB = sin(dot(q, float3(-0.61, 0.53, 0.59)) * 1.43 - t * 1.05) * motionMask;
                float bandC = sin(dot(q, float3(0.31, -0.77, 0.56)) * 2.11 + t * 1.45) * motionMask;

                // Subtle continuous water-movement shimmer (no isolated bright circular dots).
                float currentFlow = bandA * 0.45 + bandB * 0.35 + bandC * 0.20;
                float surfaceBias = saturate(rayDir.y * 0.65 + 0.35);
                float ripple = currentFlow * rippleStrength * 0.22 * surfaceBias;

                // Depth-safe screen-space refraction (unconditional sample avoids D3D11 gradient-in-branch errors).
                float2 flowOffset = float2(
                    bandA * 0.65 + bandB * 0.45 + bandC * 0.25,
                    bandB * 0.65 - bandA * 0.40 + bandC * 0.30
                );
                float2 distortOffset = flowOffset * distortion * saturate(waterThickness * 0.5);
                float2 candidateUV = saturate(screenUV + distortOffset);
                float distortedSceneDepth = LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, candidateUV));
                float useDistorted = step(i.viewDepth, distortedSceneDepth);
                float2 refractedUV = lerp(screenUV, candidateUV, useDistorted);
                fixed3 refractedScene = tex2D(_UnderwaterShellGrabTex, refractedUV).rgb;

                // Depth-aware 5-tap underwater light-scattering blur:
                // rejects blur taps that land on foreground geometry (e.g. player head / window frame)
                // so foreground silhouettes never bleed a halo into the water behind them.
                float blurPixels = blurStrength * saturate(waterThickness * 0.08);
                float2 blurStep = _UnderwaterShellGrabTex_TexelSize.xy * blurPixels;
                float2 uv0 = saturate(refractedUV + float2( blurStep.x,  blurStep.y));
                float2 uv1 = saturate(refractedUV + float2(-blurStep.x,  blurStep.y));
                float2 uv2 = saturate(refractedUV + float2( blurStep.x, -blurStep.y));
                float2 uv3 = saturate(refractedUV + float2(-blurStep.x, -blurStep.y));

                fixed3 b0 = lerp(refractedScene, tex2D(_UnderwaterShellGrabTex, uv0).rgb, step(i.viewDepth, LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv0))));
                fixed3 b1 = lerp(refractedScene, tex2D(_UnderwaterShellGrabTex, uv1).rgb, step(i.viewDepth, LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv1))));
                fixed3 b2 = lerp(refractedScene, tex2D(_UnderwaterShellGrabTex, uv2).rgb, step(i.viewDepth, LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv2))));
                fixed3 b3 = lerp(refractedScene, tex2D(_UnderwaterShellGrabTex, uv3).rgb, step(i.viewDepth, LinearEyeDepth(SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, uv3))));
                fixed3 blurredScene = (refractedScene * 2.0 + b0 + b1 + b2 + b3) / 6.0;
                refractedScene = lerp(refractedScene, blurredScene, step(0.01, blurStrength));

                // Beer-Lambert wavelength absorption: water absorbs red light first, then green,
                // so nearby bright beige sand looks authentically submerged instead of sunlit beach sand.
                float3 rgbTransmit = exp(-waterThickness * float3(0.14, 0.05, 0.02));
                refractedScene *= rgbTransmit;

                // View-based underwater horizon scatter (independent of flat cube face normals so
                // 90-degree box edges and connected-cube seams never show a Fresnel crease).
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.worldPos);
                float fresnel = pow(1.0 - saturate(abs(viewDir.y)), 2.5) * saturate(waterThickness * 1.5);

                float4 shallowColor = UNITY_ACCESS_INSTANCED_PROP(Props, _ShallowColor);
                float4 deepColor = UNITY_ACCESS_INSTANCED_PROP(Props, _DeepColor);
                float4 fresnelColor = UNITY_ACCESS_INSTANCED_PROP(Props, _FresnelColor);

                fixed3 baseColor = lerp(shallowColor.rgb, deepColor.rgb, saturate(absorption));
                baseColor += fresnelColor.rgb * max(0.0, fresnel * fresnelColor.a + ripple);

                // Day/night lighting response + abyssal depth darkening below the water surface.
                float sunFactor = lerp(0.28, 1.0, saturate(dot(float3(0.0, 1.0, 0.0), _WorldSpaceLightPos0.xyz) * 0.85 + 0.35));
                float submersionDepth = max(0.0, waterLevel - i.worldPos.y);
                float depthDim = lerp(0.35, 1.0, exp(-submersionDepth * 0.035));
                baseColor *= sunFactor * depthDim;

                float alpha = lerp(shallowColor.a, deepColor.a, saturate(absorption + fresnel * 0.2));
                alpha = saturate(alpha + ripple * 0.25);

                fixed3 finalColor = lerp(refractedScene, baseColor, alpha);
                return fixed4(finalColor, 1.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
