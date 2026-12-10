Shader "Aurora/Rain Impact"
{
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off
        ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            float4 _AuroraRainLight;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                fixed4 tint : COLOR;
                UNITY_FOG_COORDS(1)
            };

            v2f vert(appdata_full v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy;
                o.tint = v.color;
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 centered = i.uv * 2.0 - 1.0;
                float r = length(centered);
                float antialias = max(fwidth(r), .035);
                float ripple = 1.0 - smoothstep(.035, .05 + antialias, abs(r - .69));
                float drop = saturate(1.0 - length(centered * float2(1.2, .80)) * 2.25);

                // Keep splash vs ripple discrimination on raw vertex red channel, then convert
                // sRGB byte color to Linear space and apply dynamic daylight/ambient rain tint.
                half mask = (half)(i.tint.r > .84 ? drop : ripple);
                half3 rgb = i.tint.rgb;
                #if !defined(UNITY_COLORSPACE_GAMMA)
                rgb = GammaToLinearSpace(rgb);
                #endif
                half3 envTint = _AuroraRainLight.a > 0.01 ? (half3)_AuroraRainLight.rgb : half3(1.0h, 1.0h, 1.0h);
                fixed4 color = fixed4(rgb * envTint, i.tint.a * mask);
                UNITY_APPLY_FOG(i.fogCoord, color);
                return color;
            }
            ENDCG
        }
    }
    Fallback Off
}
