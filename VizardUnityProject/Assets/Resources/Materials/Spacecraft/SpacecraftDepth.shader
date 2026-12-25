// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

Shader "Hidden/Vizard/Spacecraft Depth"
{
    Properties
    {
        _MainTex ("Albedo", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _Cutoff ("Cutout", Float) = -1
        _Cull ("Culling", Float) = 2
    }
    SubShader
    {
        Cull Off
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
            Name "SELF_SHADOW"
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex Vertex
            #pragma fragment Depth
            struct Fragment
            {
                float4 position : SV_POSITION;
                float depth : TEXCOORD0;
                float2 uv : TEXCOORD1;
            };
            Fragment Vertex(appdata_base input)
            {
                Fragment output;
                float3 p = mul(_VehicleBasis, mul(unity_ObjectToWorld, input.vertex)).xyz;
                float2 clipPosition = AtlasUV(p.xy) * 2 - 1;
                #if UNITY_UV_STARTS_AT_TOP
                    clipPosition.y *= -1;
                #endif
                #if UNITY_REVERSED_Z
                    float z = 1 - p.z;
                #else
                    float z = lerp(UNITY_NEAR_CLIP_VALUE, 1, p.z);
                #endif
                output.position = float4(clipPosition, z, 1);
                output.depth = p.z;
                output.uv = TRANSFORM_TEX(input.texcoord, _MainTex);
                return output;
            }

            float Depth(Fragment input) : SV_Target
            {
                Albedo(input.uv);
                return input.depth;
            }
            ENDCG
        }
    }
}
