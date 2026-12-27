// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

Shader "Vizard/GroundTrackSurface"
{
    SubShader
    {
        Pass
        {
            // The origin is inside the body. Keep the outermost intersection on each ray,
            // including across multiple meshes and both sides of concave terrain.
            Cull Off
            ZTest Always
            ZWrite Off
            Blend One One
            BlendOp Max

            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            float4x4 _FaceFromMesh;
            float _InteriorFraction;

            struct Output
            {
                float4 position : SV_POSITION;
                float3 facePoint : TEXCOORD0;
            };

            Output vert(float4 vertex : POSITION)
            {
                Output o;
                float3 p = mul(_FaceFromMesh, vertex).xyz;
                o.facePoint = p;
                // Perspective divide by the forward coordinate. Leave a texel of
                // overlap with adjacent faces for bilinear sampling at the seams.
                o.position = float4(p.xy * _InteriorFraction, 0.5 * p.z, p.z);
                #if UNITY_UV_STARTS_AT_TOP
                    o.position.y *= -1;
                #endif
                return o;
            }

            float frag(Output input) : SV_Target
            {
                return length(input.facePoint);
            }
            ENDCG
        }
    }
}
