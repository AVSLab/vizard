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
Shader "Vizard/OrbitLine"
{
    Properties
    {
        [PerRendererData] _OrbitWidth ("World width", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Overlay" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        ZTest LEqual
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            struct Input
            {
                float4 vertex : POSITION;
                float4 tangent : TANGENT;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Output
            {
                float4 position : SV_POSITION;
                fixed4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float _OrbitWidth;

            Output vert(Input v)
            {
                Output o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.position = UnityObjectToClipPos(v.vertex);
                o.color = v.color;

                // The two edges have V coordinates 0 and 1. Expand thin parts of the
                // camera-facing strip to one pixel, keeping the same depth and center.
                float2 projection = float2(UNITY_MATRIX_P._m00, UNITY_MATRIX_P._m11);
                float pixelWidth = 2.0 * abs(o.position.w) / (_ScreenParams.y * abs(projection.y));
                float extra = max(0.0, pixelWidth - _OrbitWidth);
                float2 tangent = mul((float3x3)UNITY_MATRIX_MV, v.tangent.xyz).xy;
                float2 side = float2(tangent.y, -tangent.x);
                side *= rsqrt(max(dot(side, side), 1e-12));
                o.position.xy += side * projection * (v.uv.y - 0.5) * extra;
                return o;
            }

            fixed4 frag(Output i) : SV_Target
            {
                return i.color;
            }
            ENDCG
        }
    }
}
