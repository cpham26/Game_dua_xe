Shader "Metropolis/AutomotiveGlass"
{
    Properties
    {
        _Color ("Glass Tint & Alpha", Color) = (0.04, 0.05, 0.07, 0.55)
        _FresnelColor ("Fresnel Highlight Color", Color) = (0.92, 0.96, 1.0, 1.0)
        _Glossiness ("Smoothness", Range(0, 1)) = 0.98
        _Metallic ("Metallic", Range(0, 1)) = 0.25
        _FresnelPower ("Fresnel Exponent", Range(0.5, 6.0)) = 3.0
        _FresnelScale ("Fresnel Intensity", Range(0, 2.0)) = 1.0
        _Reflectivity ("Environmental Reflection", Range(0, 1.0)) = 0.85
        _InteriorClarity ("Interior Clarity (Inside-Out)", Range(0.80, 0.99)) = 0.93
        _ExteriorOpacity ("Exterior coating opacity", Range(0, 1)) = 0
        _CabinBoxCenter ("Cabin Box Center", Vector) = (0.0, 0.74, -0.22, 0.0)
        _CabinBoxHalf ("Cabin Box Half Extents", Vector) = (0.82, 0.42, 1.34, 0.0)
    }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 300
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            Name "COATED_VISOR_DEPTH"
            ColorMask 0
            ZWrite On
            Cull Back
            CGPROGRAM
            #pragma vertex depthVert
            #pragma fragment depthFrag
            #pragma target 3.0
            #include "UnityCG.cginc"
            half _ExteriorOpacity;
            float _RoadsterCockpitView;
            float4 _CabinBoxCenter;
            float4 _CabinBoxHalf;
            struct depthInput { float4 vertex : POSITION; };
            struct depthOutput { float4 position : SV_POSITION; float outside : TEXCOORD0; };
            depthOutput depthVert(depthInput v)
            {
                depthOutput o;
                o.position = UnityObjectToClipPos(v.vertex);
                float3 camera = mul(unity_WorldToObject, float4(_WorldSpaceCameraPos, 1)).xyz;
                float3 distance = abs(camera - _CabinBoxCenter.xyz) - _CabinBoxHalf.xyz;
                o.outside = max(distance.x, max(distance.y, distance.z));
                return o;
            }
            fixed4 depthFrag(depthOutput i) : SV_Target
            {
                clip(_ExteriorOpacity - .5h);
                clip(.5h - _RoadsterCockpitView);
                clip(i.outside - .06);
                return 0;
            }
            ENDCG
        }

        Pass
        {
            Name "FORWARD"
            Tags { "LightMode"="ForwardBase" }

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma target 3.0

            #include "UnityCG.cginc"
            #include "UnityLightingCommon.cginc"

            fixed4 _Color;
            fixed4 _FresnelColor;
            half _Glossiness;
            half _Metallic;
            half _FresnelPower;
            half _FresnelScale;
            half _Reflectivity;
            half _InteriorClarity;
            half _ExteriorOpacity;
            float _RoadsterCockpitView;
            float4 _CabinBoxCenter;
            float4 _CabinBoxHalf;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 worldNormal : TEXCOORD1;
                float3 objPos : TEXCOORD2;
                float cabinFactor : TEXCOORD3;
                UNITY_FOG_COORDS(4)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNormal = UnityObjectToWorldNormal(v.normal);
                o.objPos = v.vertex.xyz;

                // Tu dong nhan dien khi Camera nam trong buong lai (hoat dong ca Game View & Scene View)
                float3 camObj = mul(unity_WorldToObject, float4(_WorldSpaceCameraPos, 1.0)).xyz;
                float3 dBox = abs(camObj - _CabinBoxCenter.xyz) - _CabinBoxHalf.xyz;
                float maxDist = max(dBox.x, max(dBox.y, dBox.z));
                float camInCabin = 1.0 - smoothstep(-0.04, 0.06, maxDist);

                o.cabinFactor = saturate(max(camInCabin, _RoadsterCockpitView));

                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float3 viewVec = _WorldSpaceCameraPos.xyz - i.worldPos;
                float3 V = viewVec / max(length(viewVec), 1e-5);

                float3 nRaw = i.worldNormal;
                float3 N = nRaw / max(length(nRaw), 1e-5);
                float signedNdotV = dot(N, V);

                // 1. QUANG HOC NHIN TU TRONG CABIN RA NGOAI (1-Way Ceramic Tint Optics):
                //    Trong veo sac net, khong bi loa bau troi hay man suong trang chan tam nhin
                half clarity = (_InteriorClarity > 0.01h) ? _InteriorClarity : 0.93h;
                half tintRatio = saturate((_Color.a - 0.30h) / 0.65h);
                half maxInsideTint = saturate(1.0h - clarity);
                half insideBaseAlpha = lerp(0.035h, max(maxInsideTint * 1.65h, 0.12h), tintRatio);

                half roofSunband = smoothstep(1.04h, 1.16h, (half)i.objPos.y) * 0.12h;
                half insideAlpha = saturate(insideBaseAlpha + roofSunband);
                half3 insideRGB = _Color.rgb * 0.65h;

                // 2. QUANG HOC NHIN TU NGOAI VAO XE (Hypercar Exterior PBR Glass):
                half3 outsideRGB;
                half outsideAlpha;

                if (signedNdotV > 0.0)
                {
                    // Be mat kinh ngoai huong ve phia Camera: Phan xa bau troi muot lien mach + Fresnel + Bong nang
                    half ndotv = saturate((half)signedNdotV);
                    half fresnel = saturate(pow(max(1.0h - ndotv, 1e-4h), _FresnelPower) * _FresnelScale);

                    float3 reflDir = reflect(-V, N);
                    half4 skyData = UNITY_SAMPLE_TEXCUBE(unity_SpecCube0, reflDir);
                    half3 decodedSky = DecodeHDR(skyData, unity_SpecCube0_HDR);
                    decodedSky.r = (decodedSky.r >= 0.0h && decodedSky.r <= 8.0h) ? decodedSky.r : 0.0h;
                    decodedSky.g = (decodedSky.g >= 0.0h && decodedSky.g <= 8.0h) ? decodedSky.g : 0.0h;
                    decodedSky.b = (decodedSky.b >= 0.0h && decodedSky.b <= 8.0h) ? decodedSky.b : 0.0h;
                    half3 envRefl = decodedSky * _Reflectivity;

                    float3 Lraw = _WorldSpaceLightPos0.xyz;
                    float lLen = length(Lraw);
                    float3 L = (lLen > 1e-4) ? (Lraw / lLen) : float3(0.0, 1.0, 0.0);
                    float3 Hraw = L + V;
                    float3 H = Hraw / max(length(Hraw), 1e-5);

                    float specPow = exp2(10.0 * _Glossiness + 1.0);
                    float ndoth = saturate(dot(N, H));
                    half sunSpec = (ndoth > 1e-4) ? (half)(pow(ndoth, specPow) * (_Glossiness * 1.85)) : 0.0h;
                    half skyHighlight = (ndoth > 0.01) ? (half)(pow(max(ndoth, 0.01), 28.0) * 0.14h * _Glossiness) : 0.0h;
                    half3 specCol = _LightColor0.rgb * (sunSpec + skyHighlight);

                    half reflWeight = lerp(0.18h, 0.94h, fresnel) * _Reflectivity;
                    half3 reflLight = envRefl * reflWeight + _FresnelColor.rgb * (fresnel * 0.28h) + specCol;

                    half baseTintAlpha = saturate(_Color.a * 0.58h);
                    half reflLum = dot(reflLight, half3(0.299h, 0.587h, 0.114h));
                    half reflAlphaBoost = saturate(max(fresnel * 0.36h, reflLum * 0.35h));

                    outsideAlpha = saturate(baseTintAlpha + reflAlphaBoost);
                    outsideRGB = (_Color.rgb * baseTintAlpha + reflLight) / max(outsideAlpha, 0.05h);
                    // A coated visor can conceal the cabin from outside while
                    // keeping the established clear inside-out driving optics.
                    half coating = saturate(_ExteriorOpacity);
                    outsideAlpha = max(outsideAlpha, coating);
                    outsideRGB = lerp(outsideRGB, _Color.rgb + reflLight * 0.72h, coating);
                }
                else
                {
                    // Mat trong cua kinh phia doi dien nhin xuyen qua cabin tu ben ngoai: Trong diu, khong loa trang
                    outsideAlpha = saturate(_Color.a * 0.22h);
                    outsideRGB = _Color.rgb * 0.80h;
                }

                half cf = (half)i.cabinFactor;
                half finalAlpha = lerp(outsideAlpha, insideAlpha, cf);
                half3 finalRGB = lerp(outsideRGB, insideRGB, cf);

                fixed4 outCol = fixed4(finalRGB, finalAlpha);
                UNITY_APPLY_FOG(i.fogCoord, outCol);
                return outCol;
            }
            ENDCG
        }
    }
    FallBack Off
}
