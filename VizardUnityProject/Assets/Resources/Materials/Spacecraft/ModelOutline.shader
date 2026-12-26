// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC
Shader "Hidden/Vizard/Model Outline"
{
    SubShader
    {
        Cull Off ZWrite Off
        CGINCLUDE
        #include "UnityCG.cginc"
        float2 _OutlineStyle;
        int _OutlineLimit;
        Texture2D<float4> _OutlineMask, _OutlineRows, _OutlinePalette;

        float4 FullScreen(uint index : SV_VertexID) : SV_POSITION
        {
            return float4(float2((index << 1) & 2, index & 2) * 2 - 1, 0, 1);
        }
        ENDCG

        // Only surface samples that wrote scene depth contribute. The entire assembly
        // shares an index, so material seams and panel joints never become strokes.
        Pass
        {
            ZTest Equal
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex Model
            #pragma fragment Mask
            float4 Model(float4 position : POSITION) : SV_POSITION
            {
                return UnityObjectToClipPos(position);
            }
            float4 Mask(float4 position : SV_POSITION) : SV_Target
            {
                // Store near as 1 on both depth conventions for half-precision storage.
                #if UNITY_REVERSED_Z
                    return float4(_OutlineStyle, position.z, 1);
                #else
                    return float4(_OutlineStyle, 1 - position.z, 1);
                #endif
            }
            ENDCG
        }

        // Search along each axis separately. The last component tracks horizontal
        // distance plus one, with a negative sign inside the model.
        Pass
        {
            ZTest Always
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex FullScreen
            #pragma fragment Horizontal
            float4 Horizontal(float4 position : SV_POSITION) : SV_Target
            {
                int2 p = int2(position.xy);
                float4 center = _OutlineMask.Load(int3(p, 0));
                if (center.w > 0) return float4(center.xyz / center.w, -1);
                float4 best = 0;
                float score = -1;
                [loop] for (int i = max(-_OutlineLimit, -p.x); i <= min(_OutlineLimit, (int)_ScreenParams.x - 1 - p.x); ++i)
                {
                    float4 value = _OutlineMask.Load(int3(p + int2(i,0), 0));
                    if (value.w <= 0) continue;
                    float3 source = value.xyz / value.w;
                    float reach = (source.y + 1) * (source.y + 1) - i * i;
                    if (reach > score)
                    {
                        score = reach;
                        best = float4(source, abs(i) + 1);
                    }
                }
                return best;
            }
            ENDCG
        }

        Pass
        {
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex FullScreen
            #pragma fragment Vertical
            float4 Vertical(float4 position : SV_POSITION, out float depth : SV_Depth) : SV_Target
            {
                int2 p = int2(position.xy);
                float4 best = _OutlineRows.Load(int3(p, 0));
                clip(best.w);
                float nearest = 1e6;
                [loop] for (int i = max(-_OutlineLimit, -p.y); i <= min(_OutlineLimit, (int)_ScreenParams.y - 1 - p.y); ++i)
                {
                    float4 value = _OutlineRows.Load(int3(p + int2(0,i), 0));
                    if (value.w == 0) continue;
                    float dx = abs(value.w) - 1;
                    float dist = sqrt(dx * dx + i * i) - value.y;
                    if (dist < nearest)
                    {
                        best = value;
                        nearest = dist;
                    }
                }
                if (nearest >= 1) discard;
                #if UNITY_REVERSED_Z
                    depth = best.z;
                #else
                    depth = 1 - best.z;
                #endif
                float4 color = _OutlinePalette.Load(int3(round(best.x),0,0));
                color.a *= saturate(1 - nearest);
                return color;
            }
            ENDCG
        }
    }
}
