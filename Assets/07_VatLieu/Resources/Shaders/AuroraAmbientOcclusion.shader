Shader "Aurora/AmbientOcclusion"
{
    Properties { _MainTex ("Source", 2D) = "white" {} }
    CGINCLUDE
    #include "UnityCG.cginc"
    sampler2D _MainTex, _OcclusionTex;
    UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);
    float4 _MainTex_TexelSize;
    float4 _BlurDirection;
    float4 _DepthPixelSize, _OcclusionPixelSize;
    float4x4 _ViewProjection, _InverseProjection;
    float _HighQuality;

    float2 DepthUV(float2 uv)
    {
        #if UNITY_UV_STARTS_AT_TOP
        if (_MainTex_TexelSize.y < 0) uv.y = 1.0 - uv.y;
        #endif
        return uv;
    }

    float EyeDepth(float2 uv)
    {
        return LinearEyeDepth(SAMPLE_DEPTH_TEXTURE_LOD(_CameraDepthTexture, float4(saturate(uv), 0.0, 0.0)));
    }

    float3 ViewPosition(float2 uv, float depth)
    {
        float4 ray = mul(_InverseProjection, float4(uv * 2.0 - 1.0, 1.0, 1.0));
        return ray.xyz * (depth / max(-ray.z, 1e-5));
    }

    float3 ViewNormal(float2 uv, float3 p)
    {
        float2 pixel = _DepthPixelSize.xy;
        float2 uvL = uv - float2(pixel.x, 0.0);
        float2 uvR = uv + float2(pixel.x, 0.0);
        float2 uvD = uv - float2(0.0, pixel.y);
        float2 uvU = uv + float2(0.0, pixel.y);

        float dL = EyeDepth(uvL);
        float dR = EyeDepth(uvR);
        float dD = EyeDepth(uvD);
        float dU = EyeDepth(uvU);

        float3 left  = ViewPosition(uvL, dL);
        float3 right = ViewPosition(uvR, dR);
        float3 down  = ViewPosition(uvD, dD);
        float3 up    = ViewPosition(uvU, dU);

        float3 dx = abs(left.z - p.z) < abs(right.z - p.z) ? (p - left) : (right - p);
        float3 dy = abs(down.z - p.z) < abs(up.z - p.z) ? (p - down) : (up - p);
        float3 normal = normalize(cross(dx, dy) + float3(0.0, 0.0, 1e-8));
        return dot(normal, -p) < 0.0 ? -normal : normal;
    }

    // Jorge Jimenez (2014) Interleaved Gradient Noise for high-frequency, stripe-free spatial decorrelation.
    float InterleavedGradientNoise(float2 pixel)
    {
        return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
    }
    ENDCG
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            Name "ContactOcclusion"
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment Occlusion
            #pragma target 3.0
            float4 Occlusion(v2f_img i) : SV_Target
            {
                // Pass 0 renders in canonical _CameraDepthTexture UV space (independent of MSAA source flips).
                float2 uv = saturate((floor(i.uv / max(_DepthPixelSize.xy, 1e-6)) + 0.5) * _DepthPixelSize.xy);
                float depth = EyeDepth(uv);
                float clampedDepth = min(depth, 100.0);
                if (depth > 95.0 || depth >= _ProjectionParams.z * 0.995)
                    return float4(1.0, clampedDepth, 0.0, 1.0);

                float3 p = ViewPosition(uv, depth);
                float3 n = ViewNormal(uv, p);

                bool high = _HighQuality > 0.5;
                int count = high ? 16 : 8;
                float worldRadius = high ? 1.05 : 0.74;

                // Project world-space radius to isotropic screen-space UV disk and bound close-up spread.
                float2 projScale = abs(float2(_ViewProjection._m00, _ViewProjection._m11));
                float2 uvRadius = projScale * (0.5 * worldRadius / max(depth, 0.1));
                float clampScale = uvRadius.y > 0.12 ? (0.12 / uvRadius.y) : 1.0;
                uvRadius *= clampScale;
                float effectiveRadius = max(worldRadius * clampScale, 0.05);

                float radiusInPixels = uvRadius.y / max(_DepthPixelSize.y, 1e-6);
                float radiusFade = smoothstep(1.5, 4.0, radiusInPixels);
                if (radiusFade <= 0.001)
                    return float4(1.0, clampedDepth, 0.0, 1.0);

                float2 px = floor(i.pos.xy);
                float rotation = InterleavedGradientNoise(px) * 6.2831853;
                float radialJitter = InterleavedGradientNoise(px + float2(17.0, 31.0));
                float depthBias = max(0.015, depth * 0.0022);
                float invCount = 1.0 / (float)count;

                float blocked = 0.0;
                [loop] for (int tap = 0; tap < 16; tap++)
                {
                    if (tap >= count) break;
                    float u = (tap + radialJitter) * invCount;
                    float rFrac = lerp(0.12, 1.0, u * u);
                    float angle = rotation + tap * 2.39996323;
                    float2 dir = float2(cos(angle), sin(angle));
                    float2 offsetUv = dir * (uvRadius * rFrac);

                    float2 offsetPx = offsetUv / max(_DepthPixelSize.xy, 1e-6);
                    if (dot(offsetPx, offsetPx) < 1.8225)
                    {
                        offsetUv = dir * (_DepthPixelSize.xy * 1.35);
                    }

                    float2 sampleUv = uv + offsetUv;
                    float inBounds = step(0.001, sampleUv.x) * step(sampleUv.x, 0.999)
                                   * step(0.001, sampleUv.y) * step(sampleUv.y, 0.999);

                    float sampleDepth = EyeDepth(sampleUv);
                    float valid = inBounds * step(sampleDepth, _ProjectionParams.z * 0.995);

                    float3 occPos = ViewPosition(sampleUv, sampleDepth);
                    float3 v = occPos - p;
                    float dist = sqrt(max(dot(v, v), 1e-6));
                    float vn = dot(v, n);
                    float sinElevation = vn / dist;

                    // Horizon-angle deadzone (~10 deg) + depth-scaled height bias eliminates
                    // grazing-road mesh-seam lines and smooth curved-panel self-occlusion.
                    float angleWeight = saturate((sinElevation - 0.18) / 0.82);
                    float heightWeight = smoothstep(depthBias, depthBias * 2.5 + 0.04, vn);
                    float normDist = dist / effectiveRadius;
                    float rangeFalloff = saturate(1.0 - normDist * normDist);
                    rangeFalloff *= rangeFalloff;

                    blocked += angleWeight * heightWeight * rangeFalloff * valid;
                }

                float distFade = (1.0 - smoothstep(55.0, 95.0, depth)) * radiusFade;
                float occlusion = saturate(blocked * invCount * 1.85);
                float ao = 1.0 - min(0.46, occlusion * 0.56) * distFade;
                return float4(ao, clampedDepth, 0.0, 1.0);
            }
            ENDCG
        }
        Pass
        {
            Name "DepthAwareBlur"
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment Blur
            #pragma target 3.0
            float4 Blur(v2f_img i) : SV_Target
            {
                float2 center = tex2Dlod(_MainTex, float4(i.uv, 0.0, 0.0)).rg;
                float dPrev = tex2Dlod(_MainTex, float4(saturate(i.uv - _BlurDirection.xy), 0.0, 0.0)).g;
                float dNext = tex2Dlod(_MainTex, float4(saturate(i.uv + _BlurDirection.xy), 0.0, 0.0)).g;
                float diffPrev = center.g - dPrev;
                float diffNext = dNext - center.g;
                float slope = abs(diffPrev) < abs(diffNext) ? diffPrev : diffNext;
                float maxSlope = max(0.25, center.g * 0.08);
                slope = clamp(slope, -maxSlope, maxSlope);

                float depthTol = max(0.08, center.g * 0.025);
                float sum = center.r;
                float weights = 1.0;

                [unroll] for (int tap = 1; tap <= 4; tap++)
                {
                    float fTap = (float)tap;
                    float spatial = exp2(-fTap * fTap * 0.148);
                    float2 stepUv = _BlurDirection.xy * fTap;

                    float2 sPos = tex2Dlod(_MainTex, float4(saturate(i.uv + stepUv), 0.0, 0.0)).rg;
                    float relPos = abs(sPos.g - (center.g + slope * fTap)) / depthTol;
                    float wPos = spatial * exp2(-relPos * relPos * 2.5);
                    sum += sPos.r * wPos;
                    weights += wPos;

                    float2 sNeg = tex2Dlod(_MainTex, float4(saturate(i.uv - stepUv), 0.0, 0.0)).rg;
                    float relNeg = abs(sNeg.g - (center.g - slope * fTap)) / depthTol;
                    float wNeg = spatial * exp2(-relNeg * relNeg * 2.5);
                    sum += sNeg.r * wNeg;
                    weights += wNeg;
                }

                return float4(sum / max(weights, 1e-4), center.g, 0.0, 1.0);
            }
            ENDCG
        }
        Pass
        {
            Name "OpaqueComposite"
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment Composite
            #pragma target 3.0
            half4 Composite(v2f_img i) : SV_Target
            {
                half4 color = tex2D(_MainTex, i.uv);
                float2 depthUv = DepthUV(i.uv);
                float depth = min(EyeDepth(depthUv), 100.0);

                float2 pixel = depthUv * _OcclusionPixelSize.zw - 0.5;
                float2 baseUV = (floor(pixel) + 0.5) * _OcclusionPixelSize.xy;
                float2 blend = frac(pixel);
                float depthTol = max(0.12, depth * 0.05);

                float sum = 0.0, weights = 0.0;
                float nearestDiff = 1e9;
                float nearestAo = 1.0;

                [unroll] for (int y = 0; y < 2; y++)
                [unroll] for (int x = 0; x < 2; x++)
                {
                    float2 sampleUv = saturate(baseUV + float2(x, y) * _OcclusionPixelSize.xy);
                    float2 aoDepth = tex2Dlod(_OcclusionTex, float4(sampleUv, 0.0, 0.0)).rg;
                    float diff = abs(aoDepth.g - depth);
                    if (diff < nearestDiff)
                    {
                        nearestDiff = diff;
                        nearestAo = aoDepth.r;
                    }
                    float rel = diff / depthTol;
                    float bil = (x == 0 ? 1.0 - blend.x : blend.x) * (y == 0 ? 1.0 - blend.y : blend.y);
                    float weight = bil * exp2(-rel * rel * 2.0);
                    sum += aoDepth.r * weight;
                    weights += weight;
                }

                float ao = weights > 1e-4 ? (sum / weights) : nearestAo;
                // Preserve emissive lamp cores and avoid turning night shadows into black patches.
                float highlight = smoothstep(0.8, 2.5, max(color.r, max(color.g, color.b)));
                color.rgb *= lerp(ao, 1.0, highlight * 0.85);
                return color;
            }
            ENDCG
        }
    }
    Fallback Off
}
