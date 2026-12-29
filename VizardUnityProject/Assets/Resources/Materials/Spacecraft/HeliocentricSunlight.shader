// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

Shader "Vizard/Heliocentric Sunlight"
{
    Properties
    {
        _MainTex ("Albedo", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _Cutoff ("Cutout", Float) = -1
        _Cull ("Culling", Float) = 2
        _BumpMap ("Normal", 2D) = "bump" {}
        _BumpScale ("Normal scale", Float) = 1
        _Surface ("Surface", 2D) = "white" {}
        _OcclusionMap ("Occlusion", 2D) = "white" {}
        _OcclusionStrength ("Occlusion strength", Range(0,1)) = 1
        _OcclusionUV ("Rotation xy, UV set, glTF", Vector) = (0,0,0,0)
        _Metallic ("Metallic", Float) = 0
        _Gloss ("Smoothness or roughness factor", Float) = 0
        _SpecColor ("Specular", Color) = (0,0,0,1)
        _Workflow ("Metallic, specular or glTF", Float) = 0
        _ShadowBrightness ("Shadow brightness", Float) = 0
        _EmissionMap ("Emission", 2D) = "white" {}
        _EmissionColor ("Emission color", Color) = (0,0,0,1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "DisableBatching"="True" }
        Cull [_Cull]
        CGINCLUDE
        #include "UnityCG.cginc"
        sampler2D _MainTex;
        float4 _MainTex_ST, _VehicleTile;
        float4x4 _VehicleBasis;
        half4 _Color;
        half _Cutoff;

        // Keep all depth comparisons in the same normalized light space on every backend.
        float2 AtlasUV(float2 position)
        {
            return _VehicleTile.xy + position * _VehicleTile.z;
        }

        half3 Albedo(float2 uv)
        {
            half4 color = tex2D(_MainTex, uv) * _Color;
            clip(color.a - _Cutoff);
            return color.rgb;
        }
        ENDCG

        Pass
        {
            Name "SUNLIGHT"
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment Shade
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ VIZ_PACKED_OCCLUSION VIZ_OCCLUSION
            #include "UnityPBSLighting.cginc"
            #include "ShadowBrightness.cginc"
            sampler2D _Surface, _BumpMap, _EmissionMap, _VehicleDepth;
            half _Workflow, _Metallic, _Gloss, _BumpScale;
            half3 _EmissionColor;
            float4 _VehicleSun;
            half _VehicleAmbient;
            sampler2D _OcclusionMap;
            float4 _OcclusionMap_ST, _OcclusionUV;
            half _OcclusionStrength;

            struct Fragment
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half4 tangent : TEXCOORD2;
                float2 uv : TEXCOORD3;
                #if defined(VIZ_OCCLUSION)
                    float2 occlusionUV : TEXCOORD4;
                #endif
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Fragment Vertex(appdata_full input)
            {
                Fragment output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.position = UnityObjectToClipPos(input.vertex);
                output.world = mul(unity_ObjectToWorld, input.vertex).xyz;
                output.normal = UnityObjectToWorldNormal(input.normal);
                output.tangent = half4(UnityObjectToWorldDir(input.tangent.xyz),
                    input.tangent.w * unity_WorldTransformParams.w);
                output.uv = TRANSFORM_TEX(input.texcoord, _MainTex);
                #if defined(VIZ_OCCLUSION)
                    float2 uv = lerp(input.texcoord.xy, input.texcoord1.xy, _OcclusionUV.z);
                    float2 mapped = TRANSFORM_TEX(uv, _OcclusionMap) + uv.yx * _OcclusionUV.yx;
                    output.occlusionUV = lerp(output.uv, mapped, _OcclusionUV.w);
                #endif
                return output;
            }

            half Visibility(float3 world, half facing)
            {
                if (_VehicleTile.z == 0) return 1;
                float3 p = mul(_VehicleBasis, float4(world, 1)).xyz;
                // Compare first, then interpolate. A slope-dependent bias prevents the
                // nearest texel on a grazing surface from shadowing its own triangle.
                float cosine = saturate(abs(facing));
                float slope = sqrt(1 - cosine * cosine) / max(cosine, .08);
                float receiver = p.z - (.5 + 1.25 * slope) * _VehicleTile.w;
                float texel = 2 * _VehicleTile.z * _VehicleTile.w;
                float2 address = AtlasUV(p.xy) / texel - .5;
                float2 weight = frac(address);
                float2 uv = (floor(address) + .5) * texel;
                float4 depths = float4(
                    tex2Dlod(_VehicleDepth, float4(uv, 0, 0)).r,
                    tex2Dlod(_VehicleDepth, float4(uv + float2(texel, 0), 0, 0)).r,
                    tex2Dlod(_VehicleDepth, float4(uv + float2(0, texel), 0, 0)).r,
                    tex2Dlod(_VehicleDepth, float4(uv + texel, 0, 0)).r);
                half4 lit = step(receiver, depths);
                return lerp(lerp(lit.x, lit.y, weight.x), lerp(lit.z, lit.w, weight.x), weight.y);
            }

            half4 Shade(Fragment input, fixed face : VFACE) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half3 baseColor = Albedo(input.uv);
                half4 surface = tex2D(_Surface, input.uv);
                half3 tangent = input.tangent.xyz;
                half3 bitangent = cross(input.normal, tangent) * input.tangent.w;
                half3 bump = UnpackScaleNormal(tex2D(_BumpMap, input.uv), _BumpScale);
                half3 n = normalize(tangent * bump.x + bitangent * bump.y + input.normal * bump.z);
                if (face < 0) n = -n;
                half3 view = normalize(_WorldSpaceCameraPos - input.world);

                half3 specular, diffuse;
                half reflectivity, gloss = surface.a * _Gloss;
                if (_Workflow == 1)
                {
                    specular = surface.rgb * _SpecColor.rgb;
                    diffuse = EnergyConservationBetweenDiffuseAndSpecular(baseColor, specular, reflectivity);
                }
                else
                {
                    half metal = _Metallic * (_Workflow == 2 ? surface.b : surface.r);
                    if (_Workflow == 2) gloss = 1 - surface.g * _Gloss;
                    diffuse = DiffuseAndSpecularFromMetallic(baseColor, metal, specular, reflectivity);
                }
                UnityLight sun;
                sun.dir = _VehicleSun.xyz;
                sun.ndotl = saturate(dot(n, sun.dir));
                half visibility = Visibility(input.world, dot(input.normal, sun.dir));
                sun.color = _VehicleSun.w * visibility;
                UnityIndirect fill;
                // The solar system camera has no local reflection probe. Use the
                // viewer's ambient setting for diffuse and metallic surfaces alike.
                half ambient = _VehicleAmbient;
                #if defined(VIZ_PACKED_OCCLUSION)
                    ambient *= lerp(1.0h, surface.g, _OcclusionStrength);
                #elif defined(VIZ_OCCLUSION)
                    half2 rg = tex2D(_OcclusionMap, input.occlusionUV).rg;
                    ambient *= lerp(1.0h, lerp(rg.g, rg.r, _OcclusionUV.w), _OcclusionStrength);
                #endif
                fill.diffuse = ambient;
                fill.specular = ambient;
                half4 color = UNITY_BRDF_PBS(diffuse, specular, reflectivity, gloss, n, view, sun, fill);
                color.rgb += baseColor * ShadowFill(sun.ndotl, _VehicleSun.w > 0 ? visibility : 0);
                color.rgb += _EmissionColor * tex2D(_EmissionMap, input.uv).rgb;
                return color;
            }
            ENDCG
        }
    }
}
