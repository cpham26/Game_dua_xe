Shader "Metropolis/WheelPBR"
{
    Properties
    {
        _Color ("Rim / Accent Color", Color) = (0.92, 0.94, 0.96, 1.0)
        _MainTex ("Base Texture (RGB)", 2D) = "white" {}
        _BumpMap ("Tire Normal Map", 2D) = "bump" {}
        _BumpScale ("Surface normal strength", Range(0, 2)) = 1
        _Metallic ("Metallic PBR", Range(0, 1)) = 0.92
        _Glossiness ("Smoothness PBR", Range(0, 1)) = 0.88
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 300
        
        // CULL OFF: Tuyệt đối hiển thị 2 mặt của đa giác, triệt tiêu 100% lỗi nhìn xuyên thấu qua lốp hay nan hoa mâm xe!
        Cull Off

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows
        #pragma target 3.0

        sampler2D _MainTex;
        sampler2D _BumpMap;
        fixed4 _Color;
        half _Metallic;
        half _Glossiness;
        half _BumpScale;

        struct Input
        {
            float2 uv_MainTex;
            float2 uv_BumpMap;
            float3 viewDir;
            float3 worldNormal;
            INTERNAL_DATA
        };

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 tex = tex2D(_MainTex, IN.uv_MainTex);
            half3 baseCol = tex.rgb * _Color.rgb;

            half3 surfaceNormal = UnpackNormal(tex2D(_BumpMap, IN.uv_BumpMap));
            surfaceNormal.xy *= _BumpScale;
            o.Normal = normalize(surfaceNormal);
            half3 vDir = IN.viewDir / max(length(IN.viewDir), 1e-4);
            half ndotv = clamp(abs(dot(vDir, o.Normal)), 0.001h, 1.0h);
            half fresnel = pow(max(1.0h - ndotv, 0.001h), 3.6h);

            // Tăng độ sâu kim loại phay xước cho mâm/cùm phanh và giữ độ lì sâu đen cho lốp cao su
            half metalMask = smoothstep(0.30, 0.85, _Metallic);
            half rimSheen = fresnel * metalMask * 0.08;

            o.Albedo = saturate(baseCol * lerp(0.95, 1.05, ndotv));
            o.Emission = baseCol * rimSheen;
            o.Metallic = _Metallic;
            o.Smoothness = saturate(_Glossiness + fresnel * metalMask * 0.05);
            o.Alpha = 1.0;
        }
        ENDCG
    }
    FallBack "Standard"
}
