Shader "Aurora Island/Coastal Water"
{
    Properties
    {
        _CoastalDepth ("Coastal depth", 2D) = "black" {}
        _Deep ("Deep water", Color) = (0.028, 0.19, 0.235, 1)
        _Shoal ("Shallow water", Color) = (0.14, 0.48, 0.43, 1)
    }
    SubShader
    {
        Tags { "Queue"="Geometry+6" "RenderType"="Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fog
            #pragma multi_compile_fragment __ AURORA_WATER_LOW AURORA_WATER_ULTRA
            #include "UnityCG.cginc"

            sampler2D _CoastalDepth;
            fixed4 _Deep, _Shoal;

            // Driven globally by AuroraEnvironmentController (falls back gracefully in Edit Mode)
            float4 _AuroraSunDir;     // xyz = toward primary celestial light (sun or moon), w = daylight (0..1)
            float4 _AuroraSunColor;   // rgb = scaled light color, w = storm/rain intensity (0..1)
            float4 _AuroraSkyTop;     // rgb = sky zenith
            float4 _AuroraSkyHorizon; // rgb = sky horizon

            struct Output
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
                UNITY_FOG_COORDS(1)
            };

            Output vert(appdata_base input)
            {
                Output result;
                result.position = UnityObjectToClipPos(input.vertex);
                result.world = mul(unity_ObjectToWorld, input.vertex).xyz;
                UNITY_TRANSFER_FOG(result, result.position);
                return result;
            }

            half4 frag(Output input) : SV_Target
            {
                float2 xy = input.world.xz;
                float2 uv = xy / float2(10800.0, 16800.0) + 0.5;
                float inside = step(0.0, uv.x) * step(uv.x, 1.0) * step(0.0, uv.y) * step(uv.y, 1.0);
                float depth = tex2D(_CoastalDepth, saturate(uv)).r * inside;

                // Resolve dynamic environment globals with Edit-Mode daylight fallback
                bool hasEnv = dot(_AuroraSunDir.xyz, _AuroraSunDir.xyz) > 0.01;
                float3 lightDir = hasEnv ? normalize(_AuroraSunDir.xyz) : normalize(float3(0.46, 0.80, -0.38));
                float daylight = hasEnv ? saturate(_AuroraSunDir.w) : 1.0;
                float storm = hasEnv ? saturate(_AuroraSunColor.w) : 0.0;
                half3 lightCol = hasEnv ? (half3)_AuroraSunColor.rgb : half3(1.0h, 0.95h, 0.86h);
                half3 skyTop = hasEnv ? (half3)_AuroraSkyTop.rgb : half3(0.25h, 0.49h, 0.74h);
                half3 skyHoriz = hasEnv ? (half3)_AuroraSkyHorizon.rgb : half3(0.68h, 0.77h, 0.84h);

                // Dual-layer scrolling coastal wave harmonics with derivative anti-aliasing
                float waveSpeed = lerp(1.0, 1.85, storm);
                float t = _Time.y * waveSpeed;
                float2 kA = float2(0.118, 0.320);
                float2 kB = float2(-0.210, 0.490);
                float phaseA = dot(xy, kA) + t * 0.66;
                float phaseB = dot(xy, kB) - t * 0.49;

                float resolvedLarge = 1.0 - smoothstep(0.65, 2.4, max(fwidth(phaseA), fwidth(phaseB)));
                float chop = lerp(0.075, 0.165, storm);
                float2 grad = (cos(phaseA) * kA + cos(phaseB) * kB * 0.82) * (chop * resolvedLarge);

                #if !defined(AURORA_WATER_LOW)
                    float2 kC = float2(0.570, -0.390);
                    float phaseC = dot(xy, kC) + t * 1.15;
                    float resolvedFine = 1.0 - smoothstep(0.55, 2.0, fwidth(phaseC));
                    grad += cos(phaseC) * kC * (chop * 0.42 * resolvedFine);
                #endif

                #if defined(AURORA_WATER_ULTRA)
                    // Fade short capillary ripples before their screen-space frequency causes shimmer.
                    float2 kD = float2(1.72, 0.95);
                    float2 kE = float2(-2.40, 1.15);
                    float phaseD = dot(xy, kD) - t * 1.42 + sin(phaseA) * 0.65;
                    float phaseE = dot(xy, kE) + t * 1.80;
                    float resolvedD = 1.0 - smoothstep(0.40, 1.55, fwidth(phaseD));
                    float resolvedE = 1.0 - smoothstep(0.40, 1.55, fwidth(phaseE));
                    grad += chop * (cos(phaseD) * kD * (0.12 * resolvedD)
                                  + cos(phaseE) * kE * (0.085 * resolvedE));
                #endif
                float3 N = normalize(float3(-grad.x, 1.0, -grad.y));

                float3 V = normalize(_WorldSpaceCameraPos.xyz - input.world);
                half ndotv = saturate((half)dot(N, V));

                // Physically grounded water absorption lit by daylight + sky ambient (dark at night!)
                half3 waterAlbedo = lerp(_Deep.rgb, _Shoal.rgb, smoothstep(0.31, 0.98, depth));
                half3 diffuseLight = lightCol * saturate(dot(N, lightDir) * 0.75 + 0.25)
                                   + lerp(skyTop, skyHoriz, 0.55h) * lerp(0.22h, 0.38h, (half)daylight);
                half3 waterBody = waterAlbedo * diffuseLight;

                // Animated shoreline foam band where coastal depth approaches beach
                float shoreMask = smoothstep(0.84, 0.985, depth) * inside;
                #if defined(AURORA_WATER_LOW)
                    float foamNoise = lerp(0.5, cos(phaseB) * 0.5 + 0.5, resolvedLarge);
                #else
                    float crest = smoothstep(0.58, 1.0, (sin(phaseA) + sin(phaseB)) * 0.5) * resolvedLarge;
                    waterBody += crest * diffuseLight * half3(0.032h, 0.052h, 0.058h);
                    float foamNoise = lerp(0.5, sin(phaseB * 2.1 + sin(phaseA * 1.3)) * 0.5 + 0.5, resolvedLarge);
                #endif
                float foam = shoreMask * smoothstep(0.28, 0.78, foamNoise + shoreMask * 0.55);
                #if defined(AURORA_WATER_ULTRA)
                    float foamLace = sin(phaseC + 0.75 * sin(phaseD)) * cos(phaseE);
                    float resolvedFoam = resolvedFine * min(resolvedD, resolvedE);
                    float wash = smoothstep(0.76, 0.94, depth)
                               * smoothstep(0.43, 0.84, foamNoise + foamLace * 0.22 * resolvedFoam);
                    foam = saturate(foam * (1.0 + foamLace * 0.25 * resolvedFoam) + wash * 0.28);
                #endif
                half3 foamColor = (lightCol * 0.65h + skyHoriz * 0.42h) * lerp(0.25h, 1.0h, (half)daylight);
                waterBody = lerp(waterBody, foamColor, saturate(foam * 0.72));

                // Schlick Fresnel sky reflection (F0 = 0.02 for water)
                half fresnel = 0.02h + 0.98h * pow(1.0h - ndotv, 5.0h);
                float3 reflDir = reflect(-V, N);
                half reflElev = saturate((half)reflDir.y);
                half3 skyRefl = lerp(skyHoriz, skyTop, pow(reflElev, 0.52h));
                half reflStrength = lerp(0.88h, 0.55h, (half)storm);
                half3 col = lerp(waterBody, skyRefl, saturate(fresnel * reflStrength));

                // Sun / Moon specular glitter path across wave facets
                float3 H = normalize(lightDir + V);
                float ndoth = saturate(dot(N, H));
                float lightAbove = smoothstep(-0.04, 0.10, lightDir.y);
                #if defined(AURORA_WATER_LOW)
                    float glitter = pow(ndoth, lerp(90.0, 32.0, storm)) * lerp(1.25, 0.48, storm);
                #else
                    float tightGlint = pow(ndoth, lerp(260.0, 90.0, storm)) * lerp(2.2, 0.75, storm);
                    float broadGlint = pow(ndoth, lerp(34.0, 18.0, storm)) * lerp(0.18, 0.07, storm);
                    float glitter = tightGlint + broadGlint;
                #endif
                half3 spec = lightCol * (half)(glitter * lightAbove * (0.28 + 0.72 * fresnel));
                col += spec * (1.0h - (half)foam * 0.85h);

                half4 result = half4(col, 1.0h);
                UNITY_APPLY_FOG(input.fogCoord, result);
                return result;
            }
            ENDCG
        }
    }
}
