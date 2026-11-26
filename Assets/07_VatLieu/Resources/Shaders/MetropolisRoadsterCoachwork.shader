Shader "Metropolis/RoadsterCoachwork"
{
    Properties
    {
        _Color ("Paint", Color) = (0.8, 0.82, 0.84, 1)
        _MainTex ("Base", 2D) = "white" {}
        _Metallic ("Metallic", Range(0, 1)) = 0.24
        _Glossiness ("Clearcoat smoothness", Range(0, 1)) = 0.88
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 300
        Cull Back
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow
        #pragma target 3.0
        sampler2D _MainTex;
        fixed4 _Color;
        half _Metallic;
        half _Glossiness;
        struct Input { float2 uv_MainTex; };
        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            o.Albedo = tex2D(_MainTex, IN.uv_MainTex).rgb * _Color.rgb;
            o.Metallic = _Metallic;
            o.Smoothness = _Glossiness;
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Standard"
}
