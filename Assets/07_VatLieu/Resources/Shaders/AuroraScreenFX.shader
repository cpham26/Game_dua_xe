Shader "Aurora/ScreenFX"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _BloomTex ("Bloom Texture", 2D) = "black" {}
        _FxaaEnabled ("FXAA Enabled", Float) = 0
        _FxaaStrength ("FXAA Strength", Range(0, 1)) = 0.88
        _Brightness ("Brightness", Range(0.5, 1.6)) = 1.0
        _Contrast ("Contrast", Range(0.7, 1.4)) = 1.0
        _Saturation ("Saturation", Range(0.5, 1.5)) = 1.0
        _RainVignette ("Rain Vignette", Range(0, 1)) = 0.0
        _WindshieldRain ("Rain on windshield", Range(0, 1)) = 0.0
        _VehicleSpeed ("Vehicle Speed (km/h)", Float) = 0.0
        _BloomStrength ("Highlight Bloom", Range(0, 1.5)) = 0.0
        _BloomThreshold ("Bloom Threshold", Range(0.5, 2.5)) = 0.95
        _SharpenStrength ("CAS Sharpen", Range(0, 1)) = 0.0
        _FilmicEnabled ("ACES Filmic", Range(0, 1)) = 1.0
        _BlurSpread ("Bloom Kawase Spread", Float) = 1.0
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    sampler2D _MainTex;
    sampler2D _BloomTex;
    float4 _MainTex_TexelSize;
    float _FxaaEnabled;
    float _FxaaStrength;
    float _Brightness;
    float _Contrast;
    float _Saturation;
    float _RainVignette;
    float _WindshieldRain;
    float _VehicleSpeed;
    float _BloomStrength;
    float _BloomThreshold;
    float _SharpenStrength;
    float _FilmicEnabled;
    float _BlurSpread;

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

    float3 ACESFilm(float3 x)
    {
        x = max(x, 0.0);
        // Gentle low-luminance toe preservation keeps dark night roads readable
        // while retaining cinema highlight roll-off on headlights, lamps and sun.
        float3 aces = saturate((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14));
        float luma = dot(x, float3(0.2126, 0.7152, 0.0722));
        float shadowLift = (1.0 - smoothstep(0.0, 0.10, luma)) * 0.18;
        return lerp(aces, saturate(x * 1.15), shadowLift);
    }

    float3 ApplyGradeAndTonemap(float3 col)
    {
        if (abs(_Brightness - 1.0) > 0.001)
        {
            float exposure = pow(max(_Brightness, 0.05), 1.35);
            col *= exposure;
        }

        if (abs(_Contrast - 1.0) > 0.001)
        {
            float peak = max(col.r, max(col.g, col.b));
            float hdrScale = max(peak, 1.0);
            float3 ldr = saturate(col / hdrScale);
            float3 perc = pow(max(ldr, 1e-5), 1.0 / 2.2);
            perc = saturate((perc - 0.5) * _Contrast + 0.5);
            col = pow(perc, 2.2) * hdrScale;
        }

        if (abs(_Saturation - 1.0) > 0.001)
        {
            float luma = dot(col, float3(0.2126, 0.7152, 0.0722));
            col = max(lerp(float3(luma, luma, luma), col, _Saturation), 0.0);
        }

        if (_FilmicEnabled > 0.5)
        {
            col = ACESFilm(col);
        }
        return saturate(col);
    }

    // Perceptual luma on post-tonemapped LDR input for crisp FXAA 3.11 edge detection
    float FxaaLuma(float3 c)
    {
        return sqrt(saturate(dot(c, float3(0.299, 0.587, 0.114))));
    }

    // Dual-layer speed-reactive cockpit windshield raindrops (trickle when slow, streak upward/outward at highway speed)
    float3 WindshieldDropLayer(float2 uv, float2 scale, float speedFactor, float timeMul, float seedOffset)
    {
        float2 centeredX = uv.x - 0.5;
        // Airflow deflects droplets radially outward and upward as speed rises
        float2 flowUv = uv;
        flowUv.x -= centeredX * speedFactor * 0.14 * saturate(uv.y - 0.35);
        float2 grid = float2(flowUv.x + flowUv.y * (0.11 - speedFactor * 0.05), flowUv.y) * scale;
        float2 cell = floor(grid);
        float3 noise = frac(sin(dot(cell, float2(42.713, 48.927)) + float3(3.7, 8.9, 19.2) + seedOffset) * 3875.31);

        float driftRate = lerp(0.26, 0.72, noise.z) * timeMul * lerp(1.0, 2.35, speedFactor);
        float life = frac(_Time.y * driftRate + noise.y);
        // Slow: trickle downward (0.84 -> 0.16). Fast (>70 km/h): wind pushes droplets upward (0.18 -> 0.86)
        float dirBlend = smoothstep(0.25, 0.75, speedFactor);
        float yPos = lerp(lerp(0.84, 0.16, life), lerp(0.18, 0.86, life), dirBlend);
        float2 offset = frac(grid) - float2(lerp(0.22, 0.78, noise.x), yPos);

        float stretchY = lerp(1.0, 0.52, speedFactor);
        float2 scaled = offset * float2(8.0, 5.9 * stretchY) * lerp(0.72, 1.50, noise.y);
        float radius = length(scaled);
        float body = 1.0 - smoothstep(0.36, 1.0, radius);

        float trailAxis = lerp(offset.y, -offset.y, dirBlend);
        float trailLen = lerp(0.42, 0.68, speedFactor);
        float trail = (1.0 - smoothstep(0.014, 0.088, abs(offset.x))) * smoothstep(0.0, 0.12, trailAxis)
                    * (1.0 - smoothstep(0.14, trailLen, trailAxis));
        float rim = (1.0 - smoothstep(0.03, 0.22, abs(radius - 0.64))) * saturate(scaled.y + 0.22);
        float visible = smoothstep(0.0, 0.18, life) * (1.0 - smoothstep(0.80, 1.0, life))
                      * smoothstep(0.38, 0.60, uv.y) * step(noise.z, lerp(0.22, 0.72, _WindshieldRain));

        return float3(
            scaled * body * 0.0052 + float2(trail * 0.0018, 0.0),
            body * 0.018 + trail * 0.010 + rim * 0.032) * (visible * _WindshieldRain);
    }

    float3 SampleWindshieldDrops(float2 uv)
    {
        float speedFactor = saturate((_VehicleSpeed - 25.0) / 145.0);
        float3 primary = WindshieldDropLayer(uv, float2(20.0, 12.5), speedFactor, 1.0, 0.0);
        float3 micro = WindshieldDropLayer(uv, float2(34.0, 21.0), speedFactor * 0.85, 1.35, 17.3) * 0.55;
        return primary + micro;
    }
    ENDCG

    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always

        // Pass 0: Karis-weighted 4-tap HDR bright-pass prefilter + 1/4-res downsample (firefly-immune)
        Pass
        {
            Name "BloomPrefilterDown"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragBloomPrefilter
            #pragma target 3.0

            half4 fragBloomPrefilter(v2f i) : SV_Target
            {
                float2 d = _MainTex_TexelSize.xy;
                float3 c0 = SanitizeColor(tex2D(_MainTex, saturate(i.uv + float2(-d.x, -d.y))).rgb);
                float3 c1 = SanitizeColor(tex2D(_MainTex, saturate(i.uv + float2( d.x, -d.y))).rgb);
                float3 c2 = SanitizeColor(tex2D(_MainTex, saturate(i.uv + float2(-d.x,  d.y))).rgb);
                float3 c3 = SanitizeColor(tex2D(_MainTex, saturate(i.uv + float2( d.x,  d.y))).rgb);

                // Karis partial average prevents single-pixel HDR specular fireflies from flickering
                float w0 = 1.0 / (1.0 + max(c0.r, max(c0.g, c0.b)));
                float w1 = 1.0 / (1.0 + max(c1.r, max(c1.g, c1.b)));
                float w2 = 1.0 / (1.0 + max(c2.r, max(c2.g, c2.b)));
                float w3 = 1.0 / (1.0 + max(c3.r, max(c3.g, c3.b)));
                float3 col = (c0 * w0 + c1 * w1 + c2 * w2 + c3 * w3) / max(w0 + w1 + w2 + w3, 1e-4);

                float peak = max(col.r, max(col.g, col.b));
                float knee = 0.45;
                float soft = clamp(peak - _BloomThreshold + knee, 0.0, knee * 2.0);
                soft = (soft * soft) / max(4.0 * knee, 1e-4);
                float contrib = max(soft, peak - _BloomThreshold) / max(peak, 1e-4);
                float3 bloom = min(col * saturate(contrib), 4.0);
                return half4(bloom, 1.0h);
            }
            ENDCG
        }

        // Pass 1: Dual Kawase 5-tap downsample (1/4 -> 1/8)
        Pass
        {
            Name "BloomKawaseDown"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragBloomDown
            #pragma target 3.0

            half4 fragBloomDown(v2f i) : SV_Target
            {
                float2 hp = _MainTex_TexelSize.xy * max(_BlurSpread, 0.5);
                half3 s = tex2D(_MainTex, i.uv).rgb * 4.0h;
                s += tex2D(_MainTex, saturate(i.uv - hp)).rgb;
                s += tex2D(_MainTex, saturate(i.uv + hp)).rgb;
                s += tex2D(_MainTex, saturate(i.uv + float2(hp.x, -hp.y))).rgb;
                s += tex2D(_MainTex, saturate(i.uv - float2(hp.x, -hp.y))).rgb;
                return half4(s * 0.125h, 1.0h);
            }
            ENDCG
        }

        // Pass 2: Dual Kawase 8-tap tent upsample (1/8 -> 1/4)
        Pass
        {
            Name "BloomKawaseUp"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragBloomUp
            #pragma target 3.0

            half4 fragBloomUp(v2f i) : SV_Target
            {
                float2 hp = _MainTex_TexelSize.xy * max(_BlurSpread, 0.5);
                half3 s = tex2D(_MainTex, saturate(i.uv + float2(-hp.x * 2.0, 0.0))).rgb;
                s += tex2D(_MainTex, saturate(i.uv + float2(-hp.x, hp.y))).rgb * 2.0h;
                s += tex2D(_MainTex, saturate(i.uv + float2(0.0, hp.y * 2.0))).rgb;
                s += tex2D(_MainTex, saturate(i.uv + float2(hp.x, hp.y))).rgb * 2.0h;
                s += tex2D(_MainTex, saturate(i.uv + float2(hp.x * 2.0, 0.0))).rgb;
                s += tex2D(_MainTex, saturate(i.uv + float2(hp.x, -hp.y))).rgb * 2.0h;
                s += tex2D(_MainTex, saturate(i.uv + float2(0.0, -hp.y * 2.0))).rgb;
                s += tex2D(_MainTex, saturate(i.uv + float2(-hp.x, -hp.y))).rgb * 2.0h;
                return half4(s * (1.0h / 12.0h), 1.0h);
            }
            ENDCG
        }

        // Pass 3: Bloom composite -> Exposure/Grade -> ACES Filmic -> Vignette (clean LDR, no raindrops)
        Pass
        {
            Name "CompositeTonemap"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragComposite
            #pragma target 3.0

            half4 fragComposite(v2f i) : SV_Target
            {
                float4 src = tex2D(_MainTex, i.uv);
                float3 col = SanitizeColor(src.rgb);

                if (_BloomStrength > 0.005)
                {
                    float3 bloom = SanitizeColor(tex2D(_BloomTex, i.uv).rgb);
                    col += bloom * _BloomStrength;
                }

                col = ApplyGradeAndTonemap(col);

                if (_RainVignette > 0.001)
                {
                    float2 centered = i.uv - 0.5;
                    float distSq = dot(centered, centered);
                    float vig = smoothstep(0.22, 0.76, distSq) * saturate(_RainVignette);
                    float3 wetTint = lerp(float3(1.0, 1.0, 1.0), float3(0.78, 0.85, 0.94), vig * 0.52);
                    col *= wetTint;
                }

                return half4(saturate(col), src.a);
            }
            ENDCG
        }

        // Pass 4: Post-ACES Windshield Rain + Shared-Tap Edge-Aware CAS + FXAA 3.11 (100% tex2Dlod)
        Pass
        {
            Name "PostCasFxaaAndRain"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragPostAA
            #pragma target 3.0

            half4 fragPostAA(v2f i) : SV_Target
            {
                float3 drop = (_WindshieldRain > 0.001) ? SampleWindshieldDrops(i.uv) : float3(0.0, 0.0, 0.0);
                float2 uv = saturate(i.uv + drop.xy);
                float2 rcp = _MainTex_TexelSize.xy;

                float4 mSample = tex2Dlod(_MainTex, float4(uv, 0.0, 0.0));
                float3 rgbM = saturate(mSample.rgb);
                bool doFxaa = (_FxaaEnabled > 0.5) && (_FxaaStrength > 0.01);
                bool doCas = (_SharpenStrength > 0.005);

                if (!doFxaa && !doCas)
                {
                    float3 outSimple = saturate(rgbM + drop.z * float3(0.70, 0.84, 1.0));
                    return half4(outSimple, mSample.a);
                }

                // Single shared 4-cardinal fetch serves BOTH FXAA edge detection and CAS sharpening
                float3 rgbN = saturate(tex2Dlod(_MainTex, float4(saturate(uv + float2(0.0,  rcp.y)), 0.0, 0.0)).rgb);
                float3 rgbS = saturate(tex2Dlod(_MainTex, float4(saturate(uv + float2(0.0, -rcp.y)), 0.0, 0.0)).rgb);
                float3 rgbE = saturate(tex2Dlod(_MainTex, float4(saturate(uv + float2( rcp.x, 0.0)), 0.0, 0.0)).rgb);
                float3 rgbW = saturate(tex2Dlod(_MainTex, float4(saturate(uv + float2(-rcp.x, 0.0)), 0.0, 0.0)).rgb);

                float3 resultCol = rgbM;
                float edgeBlendFactor = 0.0;

                if (doFxaa)
                {
                    float aa = saturate(_FxaaStrength);
                    float lM = FxaaLuma(rgbM);
                    float lN = FxaaLuma(rgbN);
                    float lS = FxaaLuma(rgbS);
                    float lE = FxaaLuma(rgbE);
                    float lW = FxaaLuma(rgbW);

                    float rangeMin = min(lM, min(min(lN, lS), min(lE, lW)));
                    float rangeMax = max(lM, max(max(lN, lS), max(lE, lW)));
                    float range = rangeMax - rangeMin;

                    float contrastThreshold = lerp(0.048, 0.022, aa);
                    if (range >= max(contrastThreshold, rangeMax * lerp(0.135, 0.060, aa)))
                    {
                        float lNW = FxaaLuma(tex2Dlod(_MainTex, float4(saturate(uv + float2(-rcp.x,  rcp.y)), 0.0, 0.0)).rgb);
                        float lNE = FxaaLuma(tex2Dlod(_MainTex, float4(saturate(uv + float2( rcp.x,  rcp.y)), 0.0, 0.0)).rgb);
                        float lSW = FxaaLuma(tex2Dlod(_MainTex, float4(saturate(uv + float2(-rcp.x, -rcp.y)), 0.0, 0.0)).rgb);
                        float lSE = FxaaLuma(tex2Dlod(_MainTex, float4(saturate(uv + float2( rcp.x, -rcp.y)), 0.0, 0.0)).rgb);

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
                        float lEnd1 = FxaaLuma(tex2Dlod(_MainTex, float4(uv1, 0.0, 0.0)).rgb) - lLocalAvg;
                        float lEnd2 = FxaaLuma(tex2Dlod(_MainTex, float4(uv2, 0.0, 0.0)).rgb) - lLocalAvg;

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
                                lEnd1 = FxaaLuma(tex2Dlod(_MainTex, float4(uv1, 0.0, 0.0)).rgb) - lLocalAvg;
                                done1 = abs(lEnd1) >= gradScaled;
                                if (!done1) uv1 -= edgeStep * stride;
                            }
                            if (!done2)
                            {
                                lEnd2 = FxaaLuma(tex2Dlod(_MainTex, float4(uv2, 0.0, 0.0)).rgb) - lLocalAvg;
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

                        resultCol = saturate(tex2Dlod(_MainTex, float4(finalUV, 0.0, 0.0)).rgb);
                        edgeBlendFactor = saturate(finalOff * 1.4);
                    }
                }

                // Edge-aware post-ACES LDR CAS: crisp texture detail with zero edge re-aliasing
                if (doCas)
                {
                    float effectiveSharpen = saturate(_SharpenStrength) * (1.0 - edgeBlendFactor);
                    if (effectiveSharpen > 0.004)
                    {
                        float3 minRGB = min(rgbM, min(min(rgbN, rgbS), min(rgbE, rgbW)));
                        float3 maxRGB = max(rgbM, max(max(rgbN, rgbS), max(rgbE, rgbW)));
                        float3 amp = saturate(min(minRGB, 1.0 - maxRGB) / max(maxRGB, 1e-4));
                        float3 weight = sqrt(amp) * (-0.17 * effectiveSharpen);
                        float3 cas = (resultCol + (rgbN + rgbS + rgbE + rgbW) * weight) / max(1.0 + 4.0 * weight, 1e-4);
                        resultCol = clamp(cas, minRGB, maxRGB);
                    }
                }

                resultCol = saturate(resultCol + drop.z * float3(0.70, 0.84, 1.0));
                return half4(resultCol, mSample.a);
            }
            ENDCG
        }

        // Pass 5: Lightweight tone-matched backdrop capture (NO FXAA, NO CAS, NO Raindrops)
        Pass
        {
            Name "BackdropTonemap"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragBackdropTone
            #pragma target 3.0

            half4 fragBackdropTone(v2f i) : SV_Target
            {
                float3 col = SanitizeColor(tex2D(_MainTex, i.uv).rgb);
                return half4(ApplyGradeAndTonemap(col), 1.0h);
            }
            ENDCG
        }
    }

    FallBack Off
}
