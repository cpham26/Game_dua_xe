Shader "Hidden/MetropolisCrispSharpen"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _BloomTex ("Bloom Texture", 2D) = "black" {}
        _Sharpness ("Sharpness Strength", Range(0, 2)) = 0.22
        _Clarity ("Micro Contrast Clarity", Range(0, 1)) = 0.04
        _BloomIntensity ("Soft Bloom Intensity", Range(0, 1)) = 0.06
        _BloomThreshold ("HDR Bloom Threshold", Range(0.5, 2.5)) = 1.55
        _VignetteStrength ("Cinematic Vignette", Range(0, 1)) = 0.08
        _SpeedFactor ("Speed Optic Factor", Range(0, 1)) = 0.0
        _BoostFactor ("Nitro Boost Factor", Range(0, 1)) = 0.0
        _AAStrength ("DX12 Subpixel AA Strength", Range(0, 1)) = 0.72
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        CGINCLUDE
        #include "UnityCG.cginc"

        sampler2D _MainTex;
        sampler2D _BloomTex;
        float4 _MainTex_TexelSize;
        float _Sharpness;
        float _Clarity;
        float _BloomIntensity;
        float _BloomThreshold;
        float _VignetteStrength;
        float _SpeedFactor;
        float _BoostFactor;
        float _AAStrength;
        float _GlassBlurOffset;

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

        v2f vert (appdata v)
        {
            v2f o;
            o.pos = UnityObjectToClipPos(v.vertex);
            o.uv = v.uv;
            return o;
        }

        // Kiem tra pixel HDR hop le (khong NaN / Inf / am; giu ca diem choi sang kim loai > 64)
        bool IsFiniteHDR(half3 c)
        {
            return (c.r >= 0.0h && c.r < 65000.0h)
                && (c.g >= 0.0h && c.g < 65000.0h)
                && (c.b >= 0.0h && c.b < 65000.0h);
        }

        // Loc an toan tung kenh mau tren DX12, uu tien gia tri fallback hop le thay vi boi den
        half3 SanitizeWithFallback(half3 c, half3 fallbackCol)
        {
            half3 r;
            r.r = (c.r >= 0.0h && c.r <= 24.0h) ? c.r : ((c.r > 24.0h && c.r < 65000.0h) ? 24.0h : fallbackCol.r);
            r.g = (c.g >= 0.0h && c.g <= 24.0h) ? c.g : ((c.g > 24.0h && c.g < 65000.0h) ? 24.0h : fallbackCol.g);
            r.b = (c.b >= 0.0h && c.b <= 24.0h) ? c.b : ((c.b > 24.0h && c.b < 65000.0h) ? 24.0h : fallbackCol.b);
            return r;
        }

        half3 SanitizeHDR(half3 c)
        {
            return SanitizeWithFallback(c, half3(0.0h, 0.0h, 0.0h));
        }

        half Luma(half3 c)
        {
            return dot(c, half3(0.299h, 0.587h, 0.114h));
        }

        // Duong cong ACES Filmic Tonemapping chuan dien anh
        half3 ACESFilmic(half3 x)
        {
            x = max(x, 0.0h);
            float a = 2.51f;
            float b = 0.03f;
            float c = 2.43f;
            float d = 0.59f;
            float e = 0.14f;
            return saturate((x * (a * x + b)) / max(x * (c * x + d) + e, 1e-4h));
        }
        ENDCG

        // Pass 0: Safe Inpaint + Subpixel Edge AA + CAS Sharpen + HDR Soft Bloom + ACES Filmic + Vignette
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragComposite
            #pragma target 3.0

            fixed4 fragComposite (v2f i) : SV_Target
            {
                float2 uv = i.uv;
                float2 dx = float2(_MainTex_TexelSize.x, 0.0);
                float2 dy = float2(0.0, _MainTex_TexelSize.y);

                half3 rawMid = tex2D(_MainTex, uv).rgb;
                half3 rawUp  = tex2D(_MainTex, uv - dy).rgb;
                half3 rawDn  = tex2D(_MainTex, uv + dy).rgb;
                half3 rawLt  = tex2D(_MainTex, uv - dx).rgb;
                half3 rawRt  = tex2D(_MainTex, uv + dx).rgb;

                // Tinh mau du phong tu cac diem lan can hop le de triet tieu 100% o vuong den NaN neu driver DX12 phat sinh
                half3 validSum = half3(0.0h, 0.0h, 0.0h);
                half validCount = 0.0h;
                if (IsFiniteHDR(rawUp)) { validSum += min(rawUp, 24.0h); validCount += 1.0h; }
                if (IsFiniteHDR(rawDn)) { validSum += min(rawDn, 24.0h); validCount += 1.0h; }
                if (IsFiniteHDR(rawLt)) { validSum += min(rawLt, 24.0h); validCount += 1.0h; }
                if (IsFiniteHDR(rawRt)) { validSum += min(rawRt, 24.0h); validCount += 1.0h; }
                half3 neighborAvg = (validCount > 0.5h) ? (validSum / validCount) : half3(0.0h, 0.0h, 0.0h);

                half3 cMid = IsFiniteHDR(rawMid) ? min(rawMid, 24.0h) : neighborAvg;
                half3 cUp  = SanitizeWithFallback(rawUp, cMid);
                half3 cDn  = SanitizeWithFallback(rawDn, cMid);
                half3 cLt  = SanitizeWithFallback(rawLt, cMid);
                half3 cRt  = SanitizeWithFallback(rawRt, cMid);

                // Khu rang cua duoc thuc hien o Pass 5 (fragFXAAQuality) SAU KHI CAS & ACES hoan tat,
                // de CAS giu nguyen do net van mat duong ma khong xoa mat lop khu rang cua o cac mep canh.

                // Contrast-Adaptive Sharpening (CAS an toan HDR + tu dong giam net tren vung nhieu tan so cao sub-pixel)
                half3 minRGB = min(cMid, min(min(cUp, cDn), min(cLt, cRt)));
                half3 maxRGB = max(cMid, max(max(cUp, cDn), max(cLt, cRt)));

                half lMid = Luma(cMid);
                half lUp  = Luma(cUp);
                half lDn  = Luma(cDn);
                half lLt  = Luma(cLt);
                half lRt  = Luma(cRt);
                half lRange = max(lMid, max(max(lUp, lDn), max(lLt, lRt))) - min(lMid, min(min(lUp, lDn), min(lLt, lRt)));
                half lNeighborSpread = max(max(lUp, lDn), max(lLt, lRt)) - min(min(lUp, lDn), min(lLt, lRt));
                half lImpulse = abs(lMid - (lUp + lDn + lLt + lRt) * 0.25h);
                half noiseDamp = (1.0h - saturate((lRange - 0.14h) * 2.2h) * 0.28h) * (1.0h - saturate((lImpulse - lNeighborSpread * 0.45h) * 3.5h) * 0.24h);
                half effectiveSharp = (half)_Sharpness * noiseDamp;

                half3 hdrMargin = max(max(2.0h, maxRGB) - maxRGB, 0.0h);
                half3 ampRGB = saturate(min(minRGB, hdrMargin) / max(maxRGB - minRGB, 0.004h));
                half3 w = -ampRGB * clamp(effectiveSharp * 0.12h, 0.0h, 0.18h);
                half3 denom = max(1.0h + 4.0h * w, 0.35h);
                half3 sharpened = (cMid + (cUp + cDn + cLt + cRt) * w) / denom;

                half3 delta = sharpened - cMid;
                sharpened = cMid + delta * (1.0h + (half)_Clarity * noiseDamp);
                sharpened = clamp(sharpened, minRGB, maxRGB);

                // Luong gio quang hoc toc do cao o ria khung hinh (> 160 km/h)
                float2 vUV = uv - 0.5;
                float radLen = length(vUV);
                float edgeMask = smoothstep(0.32, 0.72, radLen) * saturate((_SpeedFactor - 0.22) / 0.78);
                if (edgeMask > 0.002)
                {
                    float2 radialPull = vUV * (0.013 * edgeMask * (1.0 + _BoostFactor * 0.45));
                    half3 s1 = SanitizeWithFallback(tex2D(_MainTex, saturate(uv - radialPull * 0.35)).rgb, sharpened);
                    half3 s2 = SanitizeWithFallback(tex2D(_MainTex, saturate(uv - radialPull * 0.70)).rgb, sharpened);
                    half3 s3 = SanitizeWithFallback(tex2D(_MainTex, saturate(uv - radialPull)).rgb, sharpened);
                    half3 streakColor = (sharpened + s1 * 0.85h + s2 * 0.65h + s3 * 0.45h) / 2.95h;

                    float chromaShift = 0.0015 * edgeMask * (0.6 + _BoostFactor * 0.4);
                    half rChroma = SanitizeWithFallback(tex2D(_MainTex, saturate(uv + vUV * chromaShift)).rgb, streakColor).r;
                    half bChroma = SanitizeWithFallback(tex2D(_MainTex, saturate(uv - vUV * chromaShift)).rgb, streakColor).b;
                    streakColor.r = lerp(streakColor.r, rChroma, (half)(0.30 * edgeMask));
                    streakColor.b = lerp(streakColor.b, bChroma, (half)(0.30 * edgeMask));

                    sharpened = lerp(sharpened, streakColor, (half)(0.68 * edgeMask));
                }

                // Cong anh sang HDR Bloom mem mai, da loc sach NaN
                half3 bloomCol = SanitizeHDR(tex2D(_BloomTex, uv).rgb) * max((half)_BloomIntensity, 0.0h);
                half3 hdrCombined = sharpened + bloomCol;

                // Tonemapping ACES Filmic can bang sang toi
                half3 graded = ACESFilmic(hdrCombined);

                // Vien toi nhe dien anh 4 goc
                float distSq = dot(vUV, vUV);
                float vignette = 1.0 - smoothstep(0.30, 0.74, distSq) * (_VignetteStrength + edgeMask * 0.05);
                graded *= (half)vignette;

                return fixed4(saturate(graded), 1.0);
            }
            ENDCG
        }

        // Pass 1: HDR Bright-Pass Prefilter + NaN-immune 4-Tap Downsample
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragPrefilter
            #pragma target 3.0

            fixed4 fragPrefilter (v2f i) : SV_Target
            {
                float2 d = _MainTex_TexelSize.xy;
                half3 c0 = tex2D(_MainTex, i.uv + float2(-d.x, -d.y)).rgb;
                half3 c1 = tex2D(_MainTex, i.uv + float2( d.x, -d.y)).rgb;
                half3 c2 = tex2D(_MainTex, i.uv + float2(-d.x,  d.y)).rgb;
                half3 c3 = tex2D(_MainTex, i.uv + float2( d.x,  d.y)).rgb;

                half3 sum = half3(0.0h, 0.0h, 0.0h);
                half cnt = 0.0h;
                if (IsFiniteHDR(c0)) { sum += min(c0, 8.0h); cnt += 1.0h; }
                if (IsFiniteHDR(c1)) { sum += min(c1, 8.0h); cnt += 1.0h; }
                if (IsFiniteHDR(c2)) { sum += min(c2, 8.0h); cnt += 1.0h; }
                if (IsFiniteHDR(c3)) { sum += min(c3, 8.0h); cnt += 1.0h; }
                half3 col = (cnt > 0.5h) ? (sum / cnt) : half3(0.0h, 0.0h, 0.0h);

                half br = max(col.r, max(col.g, col.b));
                half soft = clamp(br - (half)_BloomThreshold + 0.14h, 0.0h, 0.28h);
                soft = (soft * soft) / 0.28h;
                half contrib = max(soft, br - (half)_BloomThreshold) / max(br, 1e-4h);
                half3 clampedCol = min(col, half3(2.2h, 2.2h, 2.2h));
                return half4(SanitizeHDR(clampedCol * saturate(contrib)), 1.0h);
            }
            ENDCG
        }

        // Pass 2: Tight 9-Tap Optical Tent Bloom
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragBlur
            #pragma target 3.0

            fixed4 fragBlur (v2f i) : SV_Target
            {
                float2 d = _MainTex_TexelSize.xy * 0.85;
                half3 s = SanitizeHDR(tex2D(_MainTex, i.uv).rgb) * 4.0h;
                s += SanitizeHDR(tex2D(_MainTex, i.uv + float2(-d.x,  0.0)).rgb) * 2.0h;
                s += SanitizeHDR(tex2D(_MainTex, i.uv + float2( d.x,  0.0)).rgb) * 2.0h;
                s += SanitizeHDR(tex2D(_MainTex, i.uv + float2( 0.0, -d.y)).rgb) * 2.0h;
                s += SanitizeHDR(tex2D(_MainTex, i.uv + float2( 0.0,  d.y)).rgb) * 2.0h;
                s += SanitizeHDR(tex2D(_MainTex, i.uv + float2(-d.x, -d.y)).rgb);
                s += SanitizeHDR(tex2D(_MainTex, i.uv + float2( d.x, -d.y)).rgb);
                s += SanitizeHDR(tex2D(_MainTex, i.uv + float2(-d.x,  d.y)).rgb);
                s += SanitizeHDR(tex2D(_MainTex, i.uv + float2( d.x,  d.y)).rgb);
                return half4(SanitizeHDR(s * (1.0h / 16.0h)), 1.0h);
            }
            ENDCG
        }

        // Pass 3: Fast Downsampled ACES Backdrop for Real-Time Liquid Glass UI Refraction
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragGlassDownsample
            #pragma target 3.0

            fixed4 fragGlassDownsample (v2f i) : SV_Target
            {
                float2 d = _MainTex_TexelSize.xy * 1.75;
                half3 c0 = tex2D(_MainTex, i.uv + float2(-d.x, -d.y)).rgb;
                half3 c1 = tex2D(_MainTex, i.uv + float2( d.x, -d.y)).rgb;
                half3 c2 = tex2D(_MainTex, i.uv + float2(-d.x,  d.y)).rgb;
                half3 c3 = tex2D(_MainTex, i.uv + float2( d.x,  d.y)).rgb;

                half3 sum = half3(0.0h, 0.0h, 0.0h);
                half cnt = 0.0h;
                if (IsFiniteHDR(c0)) { sum += min(c0, 6.0h); cnt += 1.0h; }
                if (IsFiniteHDR(c1)) { sum += min(c1, 6.0h); cnt += 1.0h; }
                if (IsFiniteHDR(c2)) { sum += min(c2, 6.0h); cnt += 1.0h; }
                if (IsFiniteHDR(c3)) { sum += min(c3, 6.0h); cnt += 1.0h; }

                half3 hdrCol = (cnt > 0.5h) ? (sum / cnt) : half3(0.06h, 0.10h, 0.18h);
                half3 mapped = ACESFilmic(hdrCol * 0.95h);
                return half4(mapped, 1.0h);
            }
            ENDCG
        }

        // Pass 4: Smooth Kawase Frosted Glass Blur for Liquid Glass UI
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragGlassKawase
            #pragma target 3.0

            fixed4 fragGlassKawase (v2f i) : SV_Target
            {
                float2 off = _MainTex_TexelSize.xy * max(_GlassBlurOffset, 1.0);
                half3 s = tex2D(_MainTex, i.uv).rgb * 2.0h;
                s += tex2D(_MainTex, i.uv + float2(-off.x, -off.y)).rgb;
                s += tex2D(_MainTex, i.uv + float2( off.x, -off.y)).rgb;
                s += tex2D(_MainTex, i.uv + float2(-off.x,  off.y)).rgb;
                s += tex2D(_MainTex, i.uv + float2( off.x,  off.y)).rgb;
                s += tex2D(_MainTex, i.uv + float2(-off.x * 1.4, 0.0)).rgb;
                s += tex2D(_MainTex, i.uv + float2( off.x * 1.4, 0.0)).rgb;
                s += tex2D(_MainTex, i.uv + float2( 0.0, -off.y * 1.4)).rgb;
                s += tex2D(_MainTex, i.uv + float2( 0.0,  off.y * 1.4)).rgb;
                return half4(saturate(s * (1.0h / 10.0h)), 1.0h);
            }
            ENDCG
        }

        // Pass 5: Post-ACES High-Quality FXAA 3.11 Edge-Contour & Subpixel Anti-Aliasing (2x / 4x / 8x)
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragFXAAQuality
            #pragma target 3.0

            float FxaaLuma(float3 c)
            {
                return sqrt(saturate(dot(c, float3(0.299, 0.587, 0.114))));
            }

            half4 fragFXAAQuality (v2f i) : SV_Target
            {
                float2 uv = i.uv;
                float2 rcp = _MainTex_TexelSize.xy;
                float aa = saturate(_AAStrength);

                float3 rgbM = tex2D(_MainTex, uv).rgb;
                if (aa <= 0.01) return half4(rgbM, 1.0);

                float lM  = FxaaLuma(rgbM);
                float lN  = FxaaLuma(tex2D(_MainTex, uv + float2(0.0,  rcp.y)).rgb);
                float lS  = FxaaLuma(tex2D(_MainTex, uv + float2(0.0, -rcp.y)).rgb);
                float lE  = FxaaLuma(tex2D(_MainTex, uv + float2( rcp.x, 0.0)).rgb);
                float lW  = FxaaLuma(tex2D(_MainTex, uv + float2(-rcp.x, 0.0)).rgb);

                float rangeMin = min(lM, min(min(lN, lS), min(lE, lW)));
                float rangeMax = max(lM, max(max(lN, lS), max(lE, lW)));
                float range = rangeMax - rangeMin;

                float contrastThreshold = lerp(0.045, 0.020, aa);
                if (range < max(contrastThreshold, rangeMax * lerp(0.125, 0.055, aa)))
                {
                    return half4(rgbM, 1.0);
                }

                float lNW = FxaaLuma(tex2D(_MainTex, uv + float2(-rcp.x,  rcp.y)).rgb);
                float lNE = FxaaLuma(tex2D(_MainTex, uv + float2( rcp.x,  rcp.y)).rgb);
                float lSW = FxaaLuma(tex2D(_MainTex, uv + float2(-rcp.x, -rcp.y)).rgb);
                float lSE = FxaaLuma(tex2D(_MainTex, uv + float2( rcp.x, -rcp.y)).rgb);

                float lNS = lN + lS;
                float lWE = lW + lE;
                float lNWSW = lNW + lSW;
                float lNESE = lNE + lSE;
                float lNWNE = lNW + lNE;
                float lSWSE = lSW + lSE;

                // Subpixel aliasing factor cho các nét mảnh (<1px lan can / dây / vạch kẻ xa)
                float subpixNSWE = lNS + lWE;
                float subpixC = (subpixNSWE * 2.0 + (lNWNE + lSWSE)) * (1.0 / 12.0);
                float subpixA = clamp(abs(subpixC - lM) / max(range, 1e-4), 0.0, 1.0);
                float subpixB = (-2.0 * subpixA + 3.0) * subpixA * subpixA;
                // Thin rails, window frames and distant road markings need the
                // full subpixel resolve, not just a walk along silhouette edges.
                float subpixBlend = subpixB * subpixB * lerp(0.55, 0.85, aa);

                // Phân loại hướng cạnh ngang / dọc chuẩn FXAA 3.11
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

                // Số bước dò dọc biên tỉ lệ rõ rệt giữa 2x / 4x / 8x AA
                int maxWalk = (aa > 0.92) ? 7 : ((aa > 0.62) ? 5 : 3);
                [unroll(7)]
                for (int k = 0; k < 7; k++)
                {
                    if (k >= maxWalk || (done1 && done2)) break;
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
                float finalOff = max(edgeBlend, subpixBlend) * lerp(0.68, 1.0, aa);

                float2 finalUV = uv;
                if (isHorz) finalUV.y += finalOff * stepLen;
                else        finalUV.x += finalOff * stepLen;

                return half4(tex2Dlod(_MainTex, float4(finalUV, 0.0, 0.0)).rgb, 1.0);
            }
            ENDCG
        }
    }
    FallBack Off
}
