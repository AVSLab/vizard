// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

Shader "Vizard/BSKSat Thermal"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _MetallicGlossMap ("Metallic and smoothness", 2D) = "white" {}
        _GlossMapScale ("Smoothness scale", Float) = 1
        [Normal] _BumpMap ("Normal", 2D) = "bump" {}
        _BumpScale ("Normal scale", Float) = 1
        _OcclusionMap ("Occlusion", 2D) = "white" {}
        _OcclusionStrength ("Occlusion strength", Range(0,1)) = 1
        _EmissionColor ("Emission", Color) = (0,0,0,1)
        _ShadowBrightness ("Shadow brightness", Float) = 0
        _EmissionMap ("Emission", 2D) = "white" {}
        [HideInInspector] _SrcBlend ("Source blend", Float) = 1
        [HideInInspector] _DstBlend ("Destination blend", Float) = 0
        [HideInInspector] _ZWrite ("Depth write", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        UsePass "Vizard/Shadow/StandardMetallic/FORWARD"
        Pass
        {
            Name "FORWARD_DELTA"
            Tags { "LightMode"="ForwardAdd" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Fog { Color (0,0,0,0) }
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vertForwardAdd
            #pragma fragment ShadeAdditional
            #pragma multi_compile_fwdadd_fullshadows
            #pragma multi_compile_fog
            #define _NORMALMAP 1
            #define _METALLICGLOSSMAP 1
            #define UNITY_SETUP_BRDF_INPUT MetallicSetup
            #include "UnityStandardCore.cginc"

            float4 _VizardPlanetshine;

            half4 ShadeAdditional(VertexOutputForwardAdd input) : SV_Target
            {
                half4 color = fragForwardAddInternal(input);
                // Unity treats bounced sunlight as an extra directional light.
                // Occlude that contribution, leaving the Sun and local lamps alone.
                #if defined(DIRECTIONAL)
                    float3 delta = _WorldSpaceLightPos0.xyz - _VizardPlanetshine.xyz;
                    if (dot(delta, delta) < 1e-6 && _VizardPlanetshine.w > 0)
                        color.rgb *= Occlusion(input.tex.xy);
                #endif
                return color;
            }
            ENDCG
        }
        UsePass "Standard/SHADOWCASTER"
        UsePass "Standard/DEFERRED"
        UsePass "Standard/META"
    }
    // Using Standard as both a pass source and a fallback triggers an
    // unsupported shader warning on the first import in Unity 6.
    Fallback Off
}
