Shader "Aurora/MinimapUI"
{
    Properties
    {
        _MainTex ("Atlas", 2D) = "black" {}
        _RectParams ("Rect (W, H, Radius, Scale)", Vector) = (246, 125, 7, 0.5)
        _MapCenter ("Center (WorldX, WorldZ, CosYaw, SinYaw)", Vector) = (0, 0, 1, 0)
        _AtlasBounds ("Atlas Bounds (xMin, yMin, width, height)", Vector) = (-5800, -8800, 11600, 17600)
        _SeaColor ("Sea Color", Color) = (0.0627, 0.149, 0.2078, 1)
        _LineSeg ("Line Segment (ax, ay, bx, by)", Vector) = (0, 0, 10, 0)
        _LineBox ("Line Box (boxW, boxH, halfWidth, unused)", Vector) = (16, 16, 2, 0)
        _LineColor ("Line Color", Color) = (1, 0.784, 0.431, 1)
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Overlay"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha

        // Pass 0: Rounded, optionally rotated minimap/overview atlas with zero GUI.matrix rotation
        Pass
        {
            CGPROGRAM
            #pragma vertex vertMap
            #pragma fragment fragMap
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _GUIClipTexture;
            uniform float4x4 unity_GUIClipTextureMatrix;

            float4 _RectParams;
            float4 _MapCenter;
            float4 _AtlasBounds;
            half4 _SeaColor;

            struct appdata_map
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f_map
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 clipUV : TEXCOORD1;
            };

            v2f_map vertMap(appdata_map v)
            {
                v2f_map o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                float3 eyePos = UnityObjectToViewPos(v.vertex);
                o.clipUV = mul(unity_GUIClipTextureMatrix, float4(eyePos.xy, 0.0, 1.0)).xy;
                return o;
            }

            half4 fragMap(v2f_map i) : SV_Target
            {
                float2 size = max(_RectParams.xy, float2(1.0, 1.0));
                float2 halfSize = size * 0.5;
                float radius = min(max(_RectParams.z, 0.0), min(halfSize.x, halfSize.y));
                float scale = max(_RectParams.w, 1e-5);

                // In Unity IMGUI quads: uv.x = 0..1 left-to-right, uv.y = 0..1 bottom-to-top
                float2 p = (i.uv - 0.5) * size;
                float2 q = abs(p) - (halfSize - radius);
                float dist = length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
                float aa = max(fwidth(dist), 0.001);
                float mask = 1.0 - smoothstep(-aa * 0.5, aa * 0.5, dist);

                // Map local GUI offset (right = +x, up = +y) to rotated world coordinates:
                // right = (cosYaw, -sinYaw), fwd = (sinYaw, cosYaw)
                float cosYaw = _MapCenter.z;
                float sinYaw = _MapCenter.w;
                float2 worldOffset = float2(p.x * cosYaw + p.y * sinYaw, -p.x * sinYaw + p.y * cosYaw) / scale;
                float2 worldPos = _MapCenter.xy + worldOffset;
                float2 atlasUv = (worldPos - _AtlasBounds.xy) / max(_AtlasBounds.zw, float2(1.0, 1.0));

                half3 sampleCol = tex2D(_MainTex, saturate(atlasUv)).rgb;
                float clipA = tex2D(_GUIClipTexture, i.clipUV).a;
                float outAlpha = saturate(mask * clipA);
                if (outAlpha <= 0.001) discard;

                float inAtlas = step(0.0, atlasUv.x) * step(atlasUv.x, 1.0) *
                                step(0.0, atlasUv.y) * step(atlasUv.y, 1.0);
                half3 col = lerp(_SeaColor.rgb, sampleCol, inAtlas);
                return half4(col, outAlpha);
            }
            ENDCG
        }

        // Pass 1: Anti-aliased SDF capsule line segment drawn in an axis-aligned bbox (zero GUI.matrix rotation)
        Pass
        {
            CGPROGRAM
            #pragma vertex vertLine
            #pragma fragment fragLine
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _GUIClipTexture;
            uniform float4x4 unity_GUIClipTextureMatrix;

            float4 _LineSeg;
            float4 _LineBox;
            half4 _LineColor;

            struct appdata_line
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f_line
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 clipUV : TEXCOORD1;
            };

            v2f_line vertLine(appdata_line v)
            {
                v2f_line o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                float3 eyePos = UnityObjectToViewPos(v.vertex);
                o.clipUV = mul(unity_GUIClipTextureMatrix, float4(eyePos.xy, 0.0, 1.0)).xy;
                return o;
            }

            half4 fragLine(v2f_line i) : SV_Target
            {
                // Local GUI coords inside bbox: x left-to-right, y top-to-bottom (uv.y = 1 at top)
                float2 fragPos = float2(i.uv.x * _LineBox.x, (1.0 - i.uv.y) * _LineBox.y);
                float2 a = _LineSeg.xy;
                float2 ab = _LineSeg.zw - a;
                float abLenSq = dot(ab, ab);
                float t = abLenSq > 1e-6 ? saturate(dot(fragPos - a, ab) / abLenSq) : 0.0;
                float dist = length(fragPos - (a + ab * t)) - _LineBox.z;
                float aa = max(fwidth(dist), 0.001);
                float clipA = tex2D(_GUIClipTexture, i.clipUV).a;
                float alpha = saturate((1.0 - smoothstep(-aa * 0.5, aa * 0.5, dist)) * _LineColor.a * clipA);
                if (alpha <= 0.001) discard;
                return half4(_LineColor.rgb, alpha);
            }
            ENDCG
        }
    }

    Fallback Off
}
