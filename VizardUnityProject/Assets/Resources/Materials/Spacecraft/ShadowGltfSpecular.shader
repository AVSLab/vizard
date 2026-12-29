// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

Shader "Vizard/Shadow/GltfSpecular"
{
    Properties
    {
        [MainColor] baseColorFactor ("baseColorFactor", Color) = (1,1,1,1)
        [MainTexture] baseColorTexture ("baseColorTexture", 2D) = "white" {}
        baseColorTexture_Rotation ("baseColorTexture_Rotation", Vector) = (0,0,0,0)
        baseColorTexture_texCoord ("baseColorTexture_texCoord", Float) = 0
        alphaCutoff ("alphaCutoff", Float) = 0.5
        specularFactor ("specularFactor", Color) = (1,1,1,1)
        glossinessFactor ("glossinessFactor", Float) = 1
        specularGlossinessTexture ("specularGlossinessTexture", 2D) = "white" {}
        specularGlossinessTexture_Rotation ("specularGlossinessTexture_Rotation", Vector) = (0,0,0,0)
        specularGlossinessTexture_texCoord ("specularGlossinessTexture_texCoord", Float) = 0
        [Normal] normalTexture ("normalTexture", 2D) = "bump" {}
        normalTexture_Rotation ("normalTexture_Rotation", Vector) = (0,0,0,0)
        normalTexture_texCoord ("normalTexture_texCoord", Float) = 0
        normalTexture_scale ("normalTexture_scale", Float) = 1
        occlusionTexture ("occlusionTexture", 2D) = "white" {}
        occlusionTexture_Rotation ("occlusionTexture_Rotation", Vector) = (0,0,0,0)
        occlusionTexture_texCoord ("occlusionTexture_texCoord", Float) = 0
        occlusionTexture_strength ("occlusionTexture_strength", Float) = 1
        _CullMode ("_CullMode", Float) = 2
        _SrcBlend ("_SrcBlend", Float) = 1
        _DstBlend ("_DstBlend", Float) = 0
        _ZWrite ("_ZWrite", Float) = 1
        _Mode ("_Mode", Float) = 0
        _ShadowBrightness ("_ShadowBrightness", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "VizardSource"="glTF/PbrSpecularGlossiness" }
        Pass
        {
            Name "FORWARD"
            Tags { "LightMode"="ForwardBase" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            Cull [_CullMode]
            CGPROGRAM
            #define UNITY_SETUP_BRDF_INPUT SpecularSetup
            #pragma multi_compile_local _ _ALPHATEST_ON _ALPHABLEND_ON _ALPHAPREMULTIPLY_ON
            #pragma multi_compile_local _ _NORMALMAP
            #pragma multi_compile_local _ _SPECGLOSSMAP
            #define VIZ_GLTF 1
            #pragma multi_compile_local _ _OCCLUSION
            #pragma multi_compile_local _ _TEXTURE_TRANSFORM
            #include_with_pragmas "ShadowForward.cginc"
            ENDCG
        }
        UsePass "glTF/PbrSpecularGlossiness/FORWARD_DELTA"
        UsePass "glTF/PbrSpecularGlossiness/SHADOWCASTER"
        UsePass "glTF/PbrSpecularGlossiness/META"
    }
    Fallback Off
}
