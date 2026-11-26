Shader "Aurora/ScreenFX"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _FxaaEnabled ("FXAA Enabled", Float) = 0
        _FxaaStrength ("FXAA Strength", Range(0, 1)) = 0.88
        _Brightness ("Brightness", Range(0.5, 1.6)) = 1.0
        _Contrast ("Contrast", Range(0.7, 1.4)) = 1.0
        _Saturation ("Saturation", Range(0.5, 1.5)) = 1.0
        _RainVignette ("Rain Vignette", Range(0, 1)) = 0.0
    }

    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float _FxaaEnabled;
            float _FxaaStrength;
            float _Brightness;
            float _Contrast;
            float _Saturation;
            float _RainVignette;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float3 SanitizeColor(float3 c)
            {
                float3 r;
                r.r = (c.r >= 0.0 && c.r < 65000.0) ? min(c.r, 24.0) : 0.0;
                r.g = (c.g >= 0.0 && c.g < 65000.0) ? min(c.g, 24.0) : 0.0;
                r.b = (c.b >= 0.0 && c.b < 65000.0) ? min(c.b, 24.0) : 0.0;
                return r;
            }

            // Perceptual luma that stays well-behaved for both LDR and HDR inputs.
            float FxaaLuma(float3 c)
            {
                float3 tone = c / (1.0 + max(c.r, max(c.g, c.b)) * 0.25);
                return sqrt(saturate(dot(tone, float3(0.299, 0.587, 0.114))));
            }

            float3 SampleFXAA(float2 uv, float strength)
            {
                float2 rcp = _MainTex_TexelSize.xy;
                float aa = saturate(strength);
                float3 rgbM = SanitizeColor(tex2D(_MainTex, uv).rgb);
                if (aa <= 0.01) return rgbM;

                float lM = FxaaLuma(rgbM);
                float lN = FxaaLuma(SanitizeColor(tex2D(_MainTex, uv + float2(0.0,  rcp.y)).rgb));
                float lS = FxaaLuma(SanitizeColor(tex2D(_MainTex, uv + float2(0.0, -rcp.y)).rgb));
                float lE = FxaaLuma(SanitizeColor(tex2D(_MainTex, uv + float2( rcp.x, 0.0)).rgb));
                float lW = FxaaLuma(SanitizeColor(tex2D(_MainTex, uv + float2(-rcp.x, 0.0)).rgb));

                float rangeMin = min(lM, min(min(lN, lS), min(lE, lW)));
                float rangeMax = max(lM, max(max(lN, lS), max(lE, lW)));
                float range = rangeMax - rangeMin;

                float contrastThreshold = lerp(0.048, 0.022, aa);
                if (range < max(contrastThreshold, rangeMax * lerp(0.135, 0.060, aa)))
                {
                    return rgbM;
                }

                float lNW = FxaaLuma(SanitizeColor(tex2D(_MainTex, uv + float2(-rcp.x,  rcp.y)).rgb));
                float lNE = FxaaLuma(SanitizeColor(tex2D(_MainTex, uv + float2( rcp.x,  rcp.y)).rgb));
                float lSW = FxaaLuma(SanitizeColor(tex2D(_MainTex, uv + float2(-rcp.x, -rcp.y)).rgb));
                float lSE = FxaaLuma(SanitizeColor(tex2D(_MainTex, uv + float2( rcp.x, -rcp.y)).rgb));

                float lNS = lN + lS;
                float lWE = lW + lE;
                float lNWSW = lNW + lSW;
                float lNESE = lNE + lSE;
                float lNWNE = lNW + lNE;
                float lSWSE = lSW + lSE;

                float subpixC = ((lNS + lWE) * 2.0 + (lNWNE + lSWSE)) * (1.0 / 12.0);
                float subpixA = saturate(abs(subpixC - lM) / max(range, 1e-4));
                float subpixB = (-2.0 * subpixA + 3.0) * subpixA * subpixA;
                float subpixBlend = subpixB * subpixB * lerp(0.50, 0.78, aa);

                float edgeHorz = abs(-2.0 * lW + lNWSW) + abs(-2.0 * lM + lNS) * 2.0 + abs(-2.0 * lE + lNESE);
                float edgeVert = abs(-2.0 * lN + lNWNE) + abs(-2.0 * lM + lWE) * 2.0 + abs(-2.0 * lS + lSWSE);
                bool isHorz = (edgeHorz >= edgeVert);

                float l1 = isHorz ? lS : lW;
                float l2 = isHorz ? lN : lE;
                float grad1 = abs(l1 - lM);
                float grad2 = abs(l2 - lM);
                bool is1Steeper = (grad1 >= grad2);

                float stepLen = isHorz ? -rcp.y : -rcp.x;
                float gradScaled = 0.25 * max(grad1, grad2);
                float lLocalAvg = 0.5 * (l1 + lM);
                if (!is1Steeper)
                {
                    stepLen = -stepLen;
                    lLocalAvg = 0.5 * (l2 + lM);
                }

                float2 curUV = uv;
                if (isHorz) curUV.y += stepLen * 0.5;
                else        curUV.x += stepLen * 0.5;

                float2 edgeStep = isHorz ? float2(rcp.x, 0.0) : float2(0.0, rcp.y);
                float2 uv1 = curUV - edgeStep;
                float2 uv2 = curUV + edgeStep;
                float lEnd1 = FxaaLuma(SanitizeColor(tex2Dlod(_MainTex, float4(uv1, 0.0, 0.0)).rgb)) - lLocalAvg;
                float lEnd2 = FxaaLuma(SanitizeColor(tex2Dlod(_MainTex, float4(uv2, 0.0, 0.0)).rgb)) - lLocalAvg;

                bool done1 = abs(lEnd1) >= gradScaled;
                bool done2 = abs(lEnd2) >= gradScaled;
                if (!done1) uv1 -= edgeStep;
                if (!done2) uv2 += edgeStep;

                [unroll(5)]
                for (int k = 0; k < 5; k++)
                {
                    if (done1 && done2) break;
                    float stride = (k < 2) ? 1.5 : ((k < 4) ? 2.0 : 3.0);
                    if (!done1)
                    {
                        lEnd1 = FxaaLuma(SanitizeColor(tex2Dlod(_MainTex, float4(uv1, 0.0, 0.0)).rgb)) - lLocalAvg;
                        done1 = abs(lEnd1) >= gradScaled;
                        if (!done1) uv1 -= edgeStep * stride;
                    }
                    if (!done2)
                    {
                        lEnd2 = FxaaLuma(SanitizeColor(tex2Dlod(_MainTex, float4(uv2, 0.0, 0.0)).rgb)) - lLocalAvg;
                        done2 = abs(lEnd2) >= gradScaled;
                        if (!done2) uv2 += edgeStep * stride;
                    }
                }

                float dist1 = isHorz ? (uv.x - uv1.x) : (uv.y - uv1.y);
                float dist2 = isHorz ? (uv2.x - uv.x) : (uv2.y - uv.y);
                float distMin = min(dist1, dist2);
                float spanLen = max(dist1 + dist2, 1e-5);
                bool isDir1 = (dist1 < dist2);
                bool lMLtZero = (lM - lLocalAvg) < 0.0;
                bool goodSpan = ((isDir1 ? lEnd1 : lEnd2) < 0.0) != lMLtZero;

                float pixelOff = -distMin / spanLen + 0.5;
                float edgeBlend = goodSpan ? max(0.0, pixelOff) : 0.0;
                float finalOff = max(edgeBlend, subpixBlend) * lerp(0.70, 1.0, aa);

                float2 finalUV = uv;
                if (isHorz) finalUV.y += finalOff * stepLen;
                else        finalUV.x += finalOff * stepLen;

                return SanitizeColor(tex2Dlod(_MainTex, float4(finalUV, 0.0, 0.0)).rgb);
            }

            half4 frag(v2f i) : SV_Target
            {
                float4 srcSample = tex2D(_MainTex, i.uv);
                float3 col = (_FxaaEnabled > 0.5)
                    ? SampleFXAA(i.uv, _FxaaStrength)
                    : SanitizeColor(srcSample.rgb);

                // Exposure / Brightness (perceptually smooth in Linear color space)
                if (abs(_Brightness - 1.0) > 0.001)
                {
                    float exposure = pow(max(_Brightness, 0.05), 1.35);
                    col *= exposure;
                }

                // Contrast (applied around perceptual mid-gray while preserving HDR headroom)
                if (abs(_Contrast - 1.0) > 0.001)
                {
                    float peak = max(col.r, max(col.g, col.b));
                    float hdrScale = max(peak, 1.0);
                    float3 ldr = saturate(col / hdrScale);
                    float3 perc = pow(max(ldr, 1e-5), 1.0 / 2.2);
                    perc = saturate((perc - 0.5) * _Contrast + 0.5);
                    col = pow(perc, 2.2) * hdrScale;
                }

                // Saturation (Rec.709 linear luma)
                if (abs(_Saturation - 1.0) > 0.001)
                {
                    float luma = dot(col, float3(0.2126, 0.7152, 0.0722));
                    col = max(lerp(float3(luma, luma, luma), col, _Saturation), 0.0);
                }

                // Subtle cool wet-weather edge vignette during rain & storm
                if (_RainVignette > 0.001)
                {
                    float2 centered = i.uv - 0.5;
                    float distSq = dot(centered, centered);
                    float vig = smoothstep(0.22, 0.76, distSq) * saturate(_RainVignette);
                    float3 wetTint = lerp(float3(1.0, 1.0, 1.0), float3(0.78, 0.85, 0.94), vig * 0.52);
                    col *= wetTint;
                }

                return half4(SanitizeColor(col), srcSample.a);
            }
            ENDCG
        }
    }

    FallBack Off
}
