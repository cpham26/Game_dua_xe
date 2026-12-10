Shader "Aurora/LiquidGlassUI"
{
    Properties
    {
        _MainTex ("White", 2D) = "white" {}
        _CleanBackdropTex ("Clean Backdrop", 2D) = "black" {}
        _BackdropTex ("Blurred Backdrop", 2D) = "black" {}
        _RectParams ("Rect Px (W, H, Radius, Border)", Vector) = (320, 64, 18, 1.2)
        _BackdropUV ("Screen UV (uMin, vMin, uWidth, vHeight)", Vector) = (0, 0, 1, 1)
        _FillColor ("Glass Tint", Color) = (1, 1, 1, 0.10)
        _DarkVeilColor ("Readability Veil", Color) = (0.04, 0.05, 0.07, 0.08)
        _RimColor ("Specular Rim Color", Color) = (1, 1, 1, 0.58)
        _SpecParams ("Params (Blur, Refract, Sheen, AlphaMul)", Vector) = (0.5, 0.35, 0.14, 1.0)
        _TouchLight ("Pointer UV, hover and press", Vector) = (0, 0, 0, 0)
        _HasBackdrop ("Has Live Backdrop", Float) = 0
        _IsCircle ("Circle Shape", Float) = 0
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

        Pass
        {
            CGPROGRAM
            #pragma vertex vertGlass
            #pragma fragment fragGlass
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            sampler2D _CleanBackdropTex;
            sampler2D _BackdropTex;
            sampler2D _GUIClipTexture;
            uniform float4x4 unity_GUIClipTextureMatrix;

            float4 _RectParams;
            float4 _BackdropUV;
            float4 _FillColor;
            float4 _DarkVeilColor;
            float4 _RimColor;
            float4 _SpecParams;
            float4 _TouchLight;
            float _HasBackdrop;
            float _IsCircle;

            struct appdata_glass
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            struct v2f_glass
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 clipUV : TEXCOORD1;
                float4 color : COLOR;
            };

            v2f_glass vertGlass(appdata_glass v)
            {
                v2f_glass o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                float3 eyePos = UnityObjectToViewPos(v.vertex);
                o.clipUV = mul(unity_GUIClipTextureMatrix, float4(eyePos.xy, 0.0, 1.0)).xy;
                o.color = v.color;
                return o;
            }

            half4 fragGlass(v2f_glass i) : SV_Target
            {
                float clipA = tex2D(_GUIClipTexture, i.clipUV).a;
                if (clipA <= 0.001) discard;

                float width = max(_RectParams.x, 1.0);
                float height = max(_RectParams.y, 1.0);
                float radius = min(_RectParams.z, min(width, height) * 0.5);
                float borderPx = max(_RectParams.w, 0.75);

                // In Unity IMGUI quads: uv.x is 0..1 left-to-right, uv.y is 0..1 bottom-to-top
                float2 size = float2(width, height);
                float2 halfSize = size * 0.5;
                float2 p = (i.uv - 0.5) * size;

                float dist;
                float2 normal2D;
                if (_IsCircle > 0.5)
                {
                    float distanceFromCenter = length(p);
                    dist = distanceFromCenter - min(halfSize.x, halfSize.y) + 0.5;
                    normal2D = p / max(distanceFromCenter, 0.001);
                }
                else
                {
                    float r = max(radius - 0.5, 0.5);
                    float2 q = abs(p) - (halfSize - 0.5 - r);
                    float2 corner = max(q, 0.0);
                    float cornerDistance = length(corner);
                    dist = cornerDistance + min(max(q.x, q.y), 0.0) - r;
                    float2 faces = q.x > q.y ? float2(1.0, 0.0) : float2(0.0, 1.0);
                    normal2D = (cornerDistance > 0.001 ? corner / max(cornerDistance, 0.001) : faces) * (step(0.0, p) * 2.0 - 1.0);
                }

                // Crisp 1px analytical anti-aliasing around exact mathematical SDF edge
                float aa = max(fwidth(dist), 0.75);
                float inside = 1.0 - smoothstep(-aa * 0.5, aa * 0.5, dist);
                if (inside <= 0.001) discard;

                // i.uv.y = 1 at top edge, 0 at bottom edge
                float topFrac = saturate(i.uv.y);

                // The sharp and frosted layers bend by different amounts across the edge of the lens.
                float bevelWidth = clamp(min(width, height) * 0.31, 6.0, 24.0);
                float bevel = smoothstep(-bevelWidth, 0.0, dist);
                float2 screenUV = _BackdropUV.xy + i.uv * _BackdropUV.zw;
                float2 refraction = normal2D * (bevel * _SpecParams.y * bevelWidth) * (_BackdropUV.zw / size);
                half3 glassCol;

                if (_HasBackdrop > 0.5)
                {
                    float blurMix = saturate(_SpecParams.x + bevel * .20);
                    half3 bg;
                    if (_SpecParams.x <= 0.005)
                    {
                        bg = tex2D(_CleanBackdropTex, saturate(screenUV - refraction)).rgb;
                    }
                    else if (_SpecParams.x >= 0.995)
                    {
                        bg = tex2D(_BackdropTex, saturate(screenUV - refraction * 0.43)).rgb;
                    }
                    else
                    {
                        half3 cleanBg = tex2D(_CleanBackdropTex, saturate(screenUV - refraction)).rgb;
                        half3 blurBg = tex2D(_BackdropTex, saturate(screenUV - refraction * 0.43)).rgb;
                        bg = lerp(cleanBg, blurBg, blurMix);
                    }

                    // Composite frosted glass in perceptual sRGB space so transparent white tint
                    // does not turn into chalky gray in Linear color space projects.
                    #if !defined(UNITY_COLORSPACE_GAMMA)
                    bg = LinearToGammaSpace(max(bg, half3(0.0h, 0.0h, 0.0h)));
                    #endif

                    half luma = dot(bg, half3(0.2126h, 0.7152h, 0.0722h));
                    bg = lerp(half3(luma, luma, luma), bg, 1.06h);

                    // A little more veil over bright scenery supports the light HUD labels.
                    float brightProtection = smoothstep(.37, .88, luma) * saturate(_DarkVeilColor.a * 3.0) * .31;
                    half3 tinted = lerp(bg, _DarkVeilColor.rgb, saturate(_DarkVeilColor.a + brightProtection));
                    glassCol = lerp(tinted, _FillColor.rgb, saturate(_FillColor.a));

                    // A dim studio still catches a soft ambient reflection on the glass surface.
                    float studioReflection = (1.0 - smoothstep(.06, .38, luma)) * (1.0 - smoothstep(.42, .82, _FillColor.a));
                    float reflectedLight = lerp(.14, .26, smoothstep(32.0, 245.0, min(width, height))) * lerp(.56, 1.0, topFrac);
                    glassCol += half3(.87h, .93h, 1.0h) * (half)(reflectedLight * studioReflection);
                }
                else
                {
                    float tintWeight = _FillColor.a / max(_FillColor.a + _DarkVeilColor.a, 0.01);
                    glassCol = lerp(_DarkVeilColor.rgb, _FillColor.rgb, tintWeight);
                }

                float topSheen = _SpecParams.z * topFrac * topFrac * lerp(1.0, .49, i.uv.x);
                float reflectedEdge = pow(bevel, 2.0) * _SpecParams.z * smoothstep(-.18, .84, normal2D.y) * .58;
                glassCol += half3(.88h, .95h, 1.0h) * (half)(topSheen + reflectedEdge);

                // The highlight follows the pointer and gathers at the neighboring glass edge.
                float2 pointerDelta = (i.uv - _TouchLight.xy) * min(size / min(width, height), 3.2);
                float hotspot = 1.0 - smoothstep(0.0, 1.12, length(pointerDelta));
                float glow = hotspot * hotspot * (_TouchLight.z * .15 + _TouchLight.w * .13);
                glassCol = lerp(glassCol, half3(.94h, .98h, 1.0h), glow);

                float rimMask = (1.0 - smoothstep(0.0, borderPx + aa * .5, abs(dist + borderPx * .4))) * inside;
                float cut = dot(normal2D, float2(-.43, .90));
                float firstReflection = smoothstep(.1, .94, cut) * lerp(.93, .48, i.uv.x);
                float bounce = smoothstep(.22, .99, -cut) * lerp(.16, .55, i.uv.x);
                float rimStrength = saturate(.25 + firstReflection + bounce + glow * 1.2) * _RimColor.a;
                glassCol = lerp(glassCol, _RimColor.rgb, saturate(rimMask * rimStrength));

                #if !defined(UNITY_COLORSPACE_GAMMA)
                glassCol = GammaToLinearSpace(saturate(glassCol));
                #endif

                // Ignore Unity IMGUI Graphics.DrawTexture default 0.5 vertex alpha (i.color.a)
                float outAlpha;
                if (_HasBackdrop > 0.5)
                {
                    outAlpha = inside * _SpecParams.w * clipA;
                }
                else
                {
                    float baseA = saturate(max(_FillColor.a + _DarkVeilColor.a, rimMask * _RimColor.a));
                    outAlpha = inside * baseA * _SpecParams.w * clipA;
                }

                return half4(saturate(glassCol), saturate(outAlpha));
            }
            ENDCG
        }
    }

    Fallback Off
}
