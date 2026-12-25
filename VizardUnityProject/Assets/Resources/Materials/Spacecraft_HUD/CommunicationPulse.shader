/*
 ISC License

 Copyright (c) 2026, Autonomous Vehicle Systems Lab, University of Colorado at Boulder

 Permission to use, copy, modify, and/or distribute this software for any
 purpose with or without fee is hereby granted, provided that the above
 copyright notice and this permission notice appear in all copies.

 THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
 WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
 MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
 ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
 WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
 ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
 OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.

 */
Shader "Vizard/CommunicationPulse"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        ZTest LEqual
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            // TransceiverHUD streams: Position, Color, UV + UV2, Center + AgePercent, Velocity.
            struct Input
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                float4 uv : TEXCOORD0;
                float4 centerAge : TEXCOORD1;
                float3 velocity : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Output
            {
                float4 position : SV_POSITION;
                fixed4 color : COLOR;
                float2 offset : TEXCOORD0;
                float3 arc : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Output vert(Input v)
            {
                Output o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                // Project the velocity at the particle center, including off-axis perspective.
                // Reversing the velocity turns the crest toward the antenna for reception.
                float3 center = UnityObjectToViewPos(v.centerAge.xyz);
                float3 velocity = mul((float3x3)UNITY_MATRIX_MV, v.velocity);
                float2 slope = (1.0 - unity_OrthoParams.w) * center.xy / max(-center.z, 1e-5);
                float2 motion = velocity.xy + slope * velocity.z;
                float speed = length(motion);
                float2 forward = speed > 1e-6 ? motion / max(speed, 1e-6) : float2(1, 0);
                float2 across = float2(-forward.y, forward.x);

                // Near boresight the projected direction vanishes. Close the arc into a
                // circle continuously, so crossing the antenna axis never flips a visible arc.
                float side = smoothstep(0.025, 0.42, speed / max(length(velocity), 1e-6));
                float cosine = lerp(-1.0, 0.60, side);
                float2 tip = float2(cosine, sqrt(saturate(1.0 - cosine * cosine)));
                // Fit the entire sweep into the original footprint at every opening angle.
                float radius = 0.85 / (cosine > 0.0 ? tip.y : 1.0);
                float midpoint = 0.5 * radius * (1.0 + cosine);
                o.arc = float3(tip, radius);

                // Use the original particle size, with the quad facing this camera.
                float extent = length(mul((float3x3)UNITY_MATRIX_MV, v.vertex.xyz - v.centerAge.xyz)) * 0.70710678;
                float2 coord = v.uv.xy * 2.0 - 1.0;
                coord.x *= radius - midpoint + 0.15;
                center.xy += extent * (forward * coord.x + across * coord.y);
                o.position = mul(UNITY_MATRIX_P, float4(center, 1.0));
                o.offset = coord + float2(midpoint, 0.0);
                float age = v.centerAge.w;
                o.color = v.color;
                o.color.a *= smoothstep(0.0, 0.25, age) * smoothstep(0.0, 0.25, 1.0 - age);
                return o;
            }

            fixed4 frag(Output i) : SV_Target
            {
                // Distance to the circular arc, including its two rounded ends.
                float2 p = float2(i.offset.x, abs(i.offset.y));
                float r = length(p);
                float distanceToArc = p.x < i.arc.x * r
                    ? length(p - i.arc.xy * i.arc.z)
                    : abs(r - i.arc.z);
                float pixel = max(length(float2(ddx(i.offset.x), ddy(i.offset.x))), 1e-5);
                float width = clamp(1.5 * pixel, 0.035, 0.12);
                fixed4 color = i.color;
                color.a *= saturate(0.5 + (width - distanceToArc) / pixel);
                return color;
            }
            ENDCG
        }
    }
}
