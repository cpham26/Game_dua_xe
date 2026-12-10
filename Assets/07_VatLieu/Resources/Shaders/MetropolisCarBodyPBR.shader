Shader "Metropolis/CarBodyPBR"
{
    Properties
    {
        _Color ("Paint Color", Color) = (0.85, 0.05, 0.08, 1.0)
        _MainTex ("Base Texture (RGB)", 2D) = "white" {}
        _Metallic ("Metallic PBR", Range(0, 1)) = 0.24
        _Glossiness ("Smoothness / Clearcoat", Range(0, 1)) = 0.94
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 300

        // Hiển thị 2 mặt liền mạch, không bao giờ hở xuyên thấu
        Cull Off

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows vertex:vert
        #pragma target 4.0

        sampler2D _MainTex;
        fixed4 _Color;
        half _Metallic;
        half _Glossiness;

        struct Input
        {
            float2 uv_MainTex;
            float3 viewDir;
            float3 worldNormal;
            float3 localPos;
            fixed facing : VFACE;
        };

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.localPos = v.vertex.xyz;
        }

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            // Mặt trong vỏ xe (cột A, khung cửa, viền trần nhìn từ buồng lái):
            // dùng Alcantara đen xám mờ thay vì phản xạ sơn ngoại thất phát sáng đỏ.
            if (IN.facing < 0.0h)
            {
                o.Albedo = half3(0.035h, 0.040h, 0.048h);
                o.Emission = half3(0.0h, 0.0h, 0.0h);
                o.Metallic = 0.05h;
                o.Smoothness = 0.18h;
                o.Alpha = 1.0h;
                return;
            }

            fixed4 tex = tex2D(_MainTex, IN.uv_MainTex);
            half3 basePaint = tex.rgb * _Color.rgb;

            // Hiệu ứng sơn siêu xe 2 lớp (Dual-Stage Metallic Flake + Clearcoat Sheen):
            // Hạt nhũ kim loại tính trong object-space (không bị trôi khi xe di chuyển) và giảm dần theo khoảng cách.
            half3 N = IN.worldNormal / max(length(IN.worldNormal), 1e-4);
            half3 V = IN.viewDir / max(length(IN.viewDir), 1e-4);
            half ndotv = clamp(abs(dot(N, V)), 0.001h, 1.0h);
            half clearcoatActive = smoothstep(0.40, 0.85, _Glossiness);

            // Object-space metallic flake micro-sparkle with screen-space derivative fade
            float3 flakeCoord = IN.localPos * 96.0;
            float flakeFootprint = max(length(fwidth(flakeCoord)), 1e-4);
            half flakeFade = (half)(1.0 - smoothstep(0.65, 2.2, flakeFootprint));
            half flakeHash = frac(sin(dot(floor(flakeCoord), float3(12.9898, 78.233, 37.719))) * 43758.5453);
            half flakeSparkle = smoothstep(0.74, 0.99, flakeHash) * smoothstep(0.10, 0.65, _Metallic) * clearcoatActive * flakeFade;

            // Độ chuyển sắc kim loại 2 chiều theo góc nhìn (Automotive Two-Tone Flop)
            half flop = lerp(0.84, 1.08, pow(max(ndotv, 0.001h), 0.62h));
            half3 richPaint = lerp(basePaint, saturate(basePaint * flop), clearcoatActive * 0.72h);
            richPaint += richPaint * (flakeSparkle * 0.10h);

            // Clearcoat grazing smoothness boost (no unlit self-emission in darkness)
            half fresnel = pow(max(1.0h - ndotv, 0.001h), 4.0h) * clearcoatActive;

            o.Albedo = saturate(richPaint);
            o.Emission = half3(0.0h, 0.0h, 0.0h);
            o.Metallic = saturate(_Metallic + flakeSparkle * 0.16h);
            o.Smoothness = saturate(_Glossiness + fresnel * 0.05h + flakeSparkle * 0.03h);
            o.Alpha = 1.0;
        }
        ENDCG
    }
    FallBack "Standard"
}
