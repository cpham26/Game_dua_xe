Shader "Aurora/Coastal Sky"
{
    Properties
    {
        _CloudNoise ("Cloud noise", 2D) = "gray" {}
        _SkyTop ("Zenith", Color) = (.2,.45,.7,1)
        _SkyHorizon ("Horizon", Color) = (.65,.75,.85,1)
        _GroundColor ("Ground", Color) = (.20,.23,.26,1)
        _CloudLight ("Lit cloud", Color) = (.82,.87,.94,1)
        _CloudShade ("Cloud shadow", Color) = (.38,.43,.49,1)
        _SunTint ("Sun tint", Color) = (1,.95,.8,1)
        _SunDirection ("Sun direction", Vector) = (0,1,0,0)
        _CloudOffset ("Cloud drift", Vector) = (0,0,0,0)
        _Weather ("Cover, daylight, haze", Vector) = (.22,1,0,0)
        _Flash ("Lightning", Float) = 0
        _FlashDirection ("Lightning direction", Vector) = (0,0,1,0)
    }

    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off
        ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _CloudNoise;
            half4 _SkyTop, _SkyHorizon, _GroundColor, _CloudLight, _CloudShade, _SunTint;
            float4 _SunDirection, _CloudOffset, _Weather, _FlashDirection;
            half _Flash;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 ray : TEXCOORD0;
            };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.ray = mul((float3x3)unity_ObjectToWorld, v.vertex.xyz);
                return o;
            }

            float StarHash(float3 p)
            {
                p = frac(p * float3(443.8975, 397.2973, 491.1871));
                p += dot(p.zxy, p.yxz + 19.19);
                return frac(p.x * p.y * p.z);
            }

            half4 frag(v2f i) : SV_Target
            {
                float3 ray = normalize(i.ray);
                float3 sunDir = normalize(_SunDirection.xyz);
                float h = saturate(ray.y);
                float cover = _Weather.x;
                float daylight = _Weather.y;
                float haze = _Weather.z;

                // Rayleigh vertical gradient + directional Mie horizon scatter toward sun azimuth
                half3 sky = lerp(_SkyHorizon.rgb, _SkyTop.rgb, pow(h, .53));
                float sunAlt = sunDir.y;
                float twilightBand = exp(-pow((sunAlt - 0.08) / 0.24, 2.0)) * (1.0 - haze * 0.65);
                float sunDot = saturate(dot(ray, sunDir));
                float horizonBand = exp(-h * 5.2);
                float azimuthGlow = pow(sunDot, 2.4) * horizonBand * twilightBand;
                sky += _SunTint.rgb * (half)(azimuthGlow * 0.42);
                // Cool anti-solar earth-shadow belt at dusk/dawn
                float antiSolar = saturate(dot(ray, -sunDir)) * horizonBand * twilightBand;
                sky = lerp(sky, sky * half3(0.76h, 0.82h, 0.98h), (half)(antiSolar * 0.38));

                sky = lerp(sky, _GroundColor.rgb, smoothstep(0.0, .21, -ray.y));

                // Sun atmospheric Mie aureole & HDR solar disc
                float sunAbove = smoothstep(-.10, .06, sunAlt);
                float clearAir = lerp(1.0, 0.35, haze);
                sky += _SunTint.rgb * (half)(sunAbove * clearAir * (pow(sunDot, 10.0) * .17 + pow(sunDot, 96.0) * .28));
                sky += _SunTint.rgb * (half)(sunAbove * clearAir * smoothstep(.99989, .99997, sunDot) * 3.4);

                // Night celestial layer: procedural stars + crescent moon with atmospheric halo
                float nightMask = saturate((0.28 - daylight) / 0.28);
                if (nightMask > 0.01 && h > 0.01)
                {
                    float3 moon = -sunDir;
                    float moonDot = saturate(dot(ray, moon));
                    float moonAbove = smoothstep(-0.04, 0.08, moon.y);

                    // Subtle procedural starfield masked by horizon haze and moon glare
                    float3 starCell = floor(ray * 220.0);
                    float starVal = StarHash(starCell);
                    float3 cellCenter = normalize(starCell + 0.5);
                    float starPoint = smoothstep(0.999965, 0.999992, dot(ray, cellCenter));
                    float starBright = smoothstep(0.945, 0.998, starVal) * starPoint;
                    float starFade = smoothstep(0.05, 0.36, h) * (1.0 - haze * 0.85) * (1.0 - pow(moonDot, 10.0) * 0.8);
                    half3 starTint = lerp(half3(0.78h, 0.86h, 1.0h), half3(1.0h, 0.93h, 0.82h), frac(starVal * 37.3));
                    sky += starTint * (half)(starBright * starFade * nightMask * 0.85);

                    // View-orthogonal crescent offset + soft lunar scatter halo
                    float3 moonUp = abs(moon.y) < 0.95 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0);
                    float3 moonRight = normalize(cross(moonUp, moon));
                    float3 moonOrthoUp = cross(moon, moonRight);
                    float3 shadeDir = normalize(moon + moonRight * 0.014 + moonOrthoUp * 0.008);

                    float disk = smoothstep(.99962, .99980, moonDot);
                    float shade = smoothstep(.99962, .99980, dot(ray, shadeDir));
                    float moonHalo = (pow(moonDot, 22.0) * 0.075 + pow(moonDot, 180.0) * 0.18) * (1.0 - haze * 0.45);
                    sky += half3(.34h, .44h, .62h) * (half)(moonHalo * moonAbove * nightMask);
                    sky += half3(.62h, .72h, .88h) * (half)(disk * (1.0 - .80 * shade) * moonAbove * nightMask);
                }

                // Dual-layer drifting coastal clouds with Henyey-Greenstein silver lining
                float2 projection = ray.xz / max(.15, h + .13);
                float2 lowUV = projection * .22 + _CloudOffset.xy;
                float2 highUV = projection * .47 + _CloudOffset.zw;
                float2 noiseA = tex2D(_CloudNoise, lowUV).rg;
                float wisps = tex2D(_CloudNoise, highUV + noiseA.g * .12).g;
                float cloudShape = noiseA.r * .78 + wisps * .22;
                float threshold = lerp(.79, .26, cover);
                float cloud = smoothstep(threshold - .055, threshold + .14, cloudShape);
                float highCloud = smoothstep(.60, .84, wisps) * .22 * (1.0 - cover);
                float horizonFade = smoothstep(-.018, lerp(.10, .22, haze), ray.y);

                float edgeThin = 1.0 - smoothstep(threshold + 0.02, threshold + 0.28, cloudShape);
                float silverLining = pow(sunDot, 14.0) * sunAbove * (0.28 + 0.55 * edgeThin) * (1.0 - haze * 0.4);
                float textureLight = saturate((1.0 - cloudShape) * 1.48 - .26 + wisps * .14 + pow(sunDot, 7.0) * sunAbove * .28);
                half3 cloudColor = lerp(_CloudShade.rgb, _CloudLight.rgb, (half)textureLight);
                cloudColor += _SunTint.rgb * (half)(silverLining * 0.55);
                cloudColor = lerp(_SkyHorizon.rgb, cloudColor, (half)smoothstep(0.0, .33, h));

                if (_Flash > .001)
                {
                    float flashGlow = pow(saturate(dot(ray, _FlashDirection.xyz)), 8.0) * _Flash;
                    cloudColor += half3(.43h, .52h, .73h) * (half)flashGlow;
                    sky += half3(.13h, .17h, .25h) * (half)flashGlow;
                }

                return half4(lerp(sky, cloudColor, (half)(saturate(cloud + highCloud) * horizonFade)), 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
