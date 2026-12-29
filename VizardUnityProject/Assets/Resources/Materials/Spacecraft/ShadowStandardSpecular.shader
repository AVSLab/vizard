// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

Shader "Vizard/Shadow/StandardSpecular"
{
    Properties
    {
        _Color ("_Color", Color) = (1,1,1,1)
        _MainTex ("_MainTex", 2D) = "white" {}
        _Cutoff ("_Cutoff", Float) = 0.5
        _SpecColor ("_SpecColor", Color) = (0.2,0.2,0.2,1)
        _Glossiness ("_Glossiness", Float) = 0.5
        _GlossMapScale ("_GlossMapScale", Float) = 1
        _SpecGlossMap ("_SpecGlossMap", 2D) = "white" {}
        [Normal] _BumpMap ("_BumpMap", 2D) = "bump" {}
        _BumpScale ("_BumpScale", Float) = 1
        _OcclusionMap ("_OcclusionMap", 2D) = "white" {}
        _OcclusionStrength ("_OcclusionStrength", Float) = 1
        _SrcBlend ("_SrcBlend", Float) = 1
        _DstBlend ("_DstBlend", Float) = 0
        _ZWrite ("_ZWrite", Float) = 1
        _Mode ("_Mode", Float) = 0
        _ShadowBrightness ("_ShadowBrightness", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "VizardSource"="Standard (Specular setup)" }
        Pass
        {
            Name "FORWARD"
            Tags { "LightMode"="ForwardBase" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            CGPROGRAM
            #define UNITY_SETUP_BRDF_INPUT SpecularSetup
            #pragma multi_compile_local _ _ALPHATEST_ON _ALPHABLEND_ON _ALPHAPREMULTIPLY_ON
            #pragma multi_compile_local _ _NORMALMAP
            #pragma multi_compile_local _ _SPECGLOSSMAP
            #include_with_pragmas "ShadowForward.cginc"
            ENDCG
        }
        UsePass "Standard (Specular setup)/FORWARD_DELTA"
        UsePass "Standard (Specular setup)/SHADOWCASTER"
        UsePass "Standard (Specular setup)/META"
    }
    Fallback Off
}
