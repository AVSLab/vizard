// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC

Shader "Vizard/HUD/Unlit Ellipsoid"
{
    Properties
    {
        _Color ("Color", Color) = (1, 0.8788242, 0.19215685, 0.60784316)
        [PerRendererData] _ShowGrid ("Grid", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "DisableBatching"="True" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            half4 _Color;
            float _ShowGrid;

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 grid : TEXCOORD0;
                float side : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(appdata_base input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.position = UnityObjectToClipPos(input.vertex);
                output.grid = input.texcoord.xy * float2(16, 8);

                // The outer mesh is a unit-diameter sphere in object space.
                // Blend once, even when the camera enters the volume.
                float3 eye = mul(unity_WorldToObject, float4(_WorldSpaceCameraPos, 1)).xyz;
                output.side = unity_OrthoParams.w == 0 && dot(eye, eye) < 0.25 ? -1 : 1;
                return output;
            }

            half4 frag(Varyings input, float facing : VFACE) : SV_Target
            {
                clip(facing * input.side);
                half4 color = _Color;
                if (_ShowGrid > 0.5)
                {
                    // Use screen-space derivatives for anti-aliasing and fade
                    // subpixel cells near the poles and on distant ellipsoids.
                    float2 footprint = max(fwidth(input.grid), 0.00001);
                    float2 distance = abs(frac(input.grid + 0.5) - 0.5) / footprint;
                    float2 lines = (1 - smoothstep(0.25, 1.25, distance)) *
                                   (1 - smoothstep(0.20, 0.50, footprint));
                    half grid = max(lines.x, lines.y);
                    half contrast = dot(color.rgb, half3(0.2126, 0.7152, 0.0722)) > 0.7 ? 0 : 1;
                    color.rgb = lerp(color.rgb, contrast.xxx, grid * 0.30);
                    color.a = lerp(color.a, saturate(color.a * 2.2), grid);
                }
                return color;
            }
            ENDCG
        }
    }
}
