// Copyright (c) 2026 Autonomous Vehicle Systems Lab, University of Colorado at Boulder
// SPDX-License-Identifier: ISC
Shader "Vizard/SpacecraftSprite"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite", 2D) = "white" {}
        _Styles ("Style lookup", 2D) = "black" {}
        _MarkerClock ("Presentation time", Float) = -1
        _PixelScale ("Pixels per display point", Float) = 1
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Cull Off Lighting Off ZWrite Off
        Blend One OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnitySprites.cginc"
            sampler2D _Styles;
            float4 _Styles_TexelSize;
            float _MarkerClock;
            float _PixelScale;
            struct Output
            {
                float4 position : SV_POSITION;
                float2 corner : TEXCOORD0;
                float2 shapeWidth : TEXCOORD1;
                float4 fill : TEXCOORD2;
                float4 edge : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float blink(float hz)
            {
                if (hz <= 0 || _MarkerClock < 0) return 1;
                return 0.58 + 0.42 * cos(6.2831853 * frac(_MarkerClock * hz));
            }

            Output vert(appdata_t v)
            {
                Output o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float2 address = round(v.color.rg * _RendererColor.rg * 255);
                float2 uv = (address * float2(1, 3) + 0.5) * _Styles_TexelSize.xy;
                float2 row = float2(0, _Styles_TexelSize.y);
                o.fill = tex2Dlod(_Styles, float4(uv,0,0));
                o.edge = tex2Dlod(_Styles, float4(uv + row,0,0));
                float4 settings = tex2Dlod(_Styles, float4(uv + 2 * row,0,0));
                settings.y *= _PixelScale;
                o.shapeWidth = settings.xy;
                o.fill.a *= blink(settings.z);
                o.edge.a *= blink(settings.w);
                o.corner = v.texcoord * 2 - 1;
                o.position = UnityObjectToClipPos(v.vertex);
                float2 padding = o.corner * (settings.y + 1);
                padding.y *= _ProjectionParams.x;
                o.position.xy += padding * (2 * o.position.w / _ScreenParams.xy);
                return o;
            }

            // Signed distance in screen pixels. Fold symmetric polygons onto one edge.
            float distanceToShape(float2 p, float r, float shape)
            {
                if (shape < 0.5) return length(p) - r;
                if (shape < 1.5)
                {
                    float2 d = abs(p) - r;
                    return length(max(d, 0)) + min(max(d.x,d.y),0);
                }
                bool star = shape > 2.5;
                // The legacy artwork has a six-pointed star and a triangle
                // centered on its bounding box. Keep their silhouettes.
                if (!star)
                {
                    r *= 1.15470054;
                    p.y += 0.25 * r;
                }
                float sector = star ? 1.04719755 : 2.09439510;
                float angle = abs(frac(atan2(p.x, p.y + 0.000001) / sector + 0.5) - 0.5) * sector;
                float2 q = length(p) * float2(sin(angle), cos(angle)) - float2(0, r);
                float2 edge = star ? float2(0.28867513,-0.5) : float2(0.8660254,-1.5);
                float t = clamp(dot(q,edge) / dot(edge,edge), 0, r);
                return length(q - edge * t) * sign(edge.x * q.y - edge.y * q.x);
            }

            float4 frag(Output i) : SV_Target
            {
                float extent = rsqrt(max(dot(ddx(i.corner), ddx(i.corner)), 1e-12));
                float radius = max(0, extent - i.shapeWidth.y - 1);
                float d = distanceToShape(i.corner * extent, radius, i.shapeWidth.x);
                float inner = saturate(0.5 - d);
                float outer = saturate(0.5 + i.shapeWidth.y - d) - inner;
                float2 alpha = float2(inner * i.fill.a, outer * i.edge.a);
                return float4(i.fill.rgb * alpha.x + i.edge.rgb * alpha.y, alpha.x + alpha.y);
            }
            ENDCG
        }
    }
}
