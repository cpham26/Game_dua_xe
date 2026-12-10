Shader "Aurora/Environment/Foliage"
{
    Properties
    {
        _Color ("Leaf colour", Color) = (0.25,0.4,0.18,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _Glossiness ("Smoothness", Range(0,1)) = 0.35
        _Metallic ("Metallic", Range(0,1)) = 0
        _Cutoff ("Alpha cutoff", Range(0,1)) = 0.3
    }
    SubShader
    {
        Tags { "RenderType"="TransparentCutout" "Queue"="AlphaTest" }
        LOD 200
        Cull Off
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow alphatest:_Cutoff vertex:vert
        #pragma target 3.0
        #pragma multi_compile_instancing
        sampler2D _MainTex;
        fixed4 _Color;
        half _Glossiness;
        half _Metallic;
        float4 _AuroraWindVector;
        struct Input
        {
            float2 uv_MainTex;
            float facing : VFACE;
            half crownLight;
        };
        void vert(inout appdata_full v, out Input data)
        {
            UNITY_INITIALIZE_OUTPUT(Input, data);
            float3 worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
            float3 origin = unity_ObjectToWorld._m03_m13_m23;
            float height = max(0, worldPos.y - origin.y);
            float h = saturate(height * .28);
            // Slightly warmer upper foliage and cooler shaded branches across repeated trees.
            float patch = sin(dot(worldPos.xz,float2(.39,.23)) + height*.53);
            data.crownLight = saturate(.12 + height*.095 + patch*.16);
            float amp = _AuroraWindVector.y;
            if (amp <= 0.0001) return;
            float h2 = h * h;
            float phase = _AuroraWindVector.w + dot(worldPos.xz,float2(.19,.17)) + height*.22;
            float primary = sin(phase) * amp * 0.14 * h2;
            float flutter = sin(phase * 2.7 + height * 1.4) * amp * 0.045 * h;
            float2 sway = _AuroraWindVector.xz * primary + float2(-_AuroraWindVector.z,_AuroraWindVector.x) * flutter;
            v.vertex.xyz += mul((float3x3)unity_WorldToObject,float3(sway.x,0,sway.y));
        }
        void surf(Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            o.Albedo = c.rgb * lerp(half3(.88,.94,.96),half3(1.05,1.025,.96),IN.crownLight);
            o.Normal = float3(0, 0, IN.facing >= 0 ? 1 : -1);
            o.Metallic = _Metallic;
            o.Smoothness = _Glossiness;
            o.Alpha = c.a;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
