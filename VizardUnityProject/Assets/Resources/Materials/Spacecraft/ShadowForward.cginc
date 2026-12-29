// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

// Only the base pass adds fill. Reuse the original material's direct lighting,
// normal maps, ambient occlusion, reflection probes, alpha and shadow samples.
#pragma target 3.0
#pragma vertex vertForwardBase
#pragma fragment ShadeSpacecraft
#pragma multi_compile_fwdbase nolightmap nodirlightmap nodynlightmap
#pragma multi_compile_fog
#pragma multi_compile_instancing

#if defined(VIZ_GLTF)
    #include "Packages/com.unity.cloud.gltfast/Runtime/Shader/Built-In/glTFIncludes/glTFUnityStandardCore.cginc"
#else
    #include "UnityStandardCore.cginc"
#endif
#include "ShadowBrightness.cginc"

half4 ShadeSpacecraft(VertexOutputForwardBase i, half face : VFACE) : SV_Target
{
    UNITY_SETUP_INSTANCE_ID(i);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
    #if defined(VIZ_GLTF)
        // Match glTFast's double-sided tangent frame.
        #ifdef _TANGENT_TO_WORLD
            i.tangentToWorldAndPackedData[0].xyz *= face;
            i.tangentToWorldAndPackedData[1].xyz *= face;
        #endif
        i.tangentToWorldAndPackedData[2].xyz *= face;
    #endif
    FRAGMENT_SETUP(surface)
    UNITY_LIGHT_ATTENUATION(visibility, i, surface.posWorld);
    UnityLight sun = MainLight();
    #if defined(VIZ_GLTF)
        half3 tint = Albedo(i.tex.xy) * i.color.rgb;
        #if defined(_OCCLUSION)
            half ao = Occlusion(i.texORM.xy);
        #else
            half ao = 1;
        #endif
    #else
        half3 tint = Albedo(i.tex);
        half ao = Occlusion(i.tex.xy);
    #endif
    #if defined(_ALPHAPREMULTIPLY_ON)
        // This blend mode adds RGB directly. Use the original opacity, before
        // the BRDF adjusts surface.alpha to preserve specular reflections.
        tint *= Alpha(i.tex.xy);
        #if defined(VIZ_GLTF)
            tint *= i.color.a;
        #endif
    #endif
    UnityGI gi = FragmentGI(surface, ao, i.ambientOrLightmapUV, visibility, sun);
    half4 color = UNITY_BRDF_PBS(surface.diffColor, surface.specColor, surface.oneMinusReflectivity,
        surface.smoothness, surface.normalWorld, -surface.eyeVec, gi.light, gi.indirect);
    // Unity excludes eclipsed spacecraft from the directional light's culling mask.
    half direct = any(sun.color > 0) ? visibility : 0;
    color.rgb += tint * ShadowFill(dot(surface.normalWorld, sun.dir), direct);
    UNITY_EXTRACT_FOG_FROM_EYE_VEC(i);
    UNITY_APPLY_FOG(_unity_fogCoord, color.rgb);
    return OutputForward(color, surface.alpha);
}
