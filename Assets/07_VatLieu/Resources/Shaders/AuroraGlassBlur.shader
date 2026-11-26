Shader "Aurora/GlassBlur"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _BlurOffset ("Blur Offset", Vector) = (0.002, 0, 0, 0)
    }

    CGINCLUDE
    #include "UnityCG.cginc"

    sampler2D _MainTex;
    float4 _MainTex_TexelSize;
    float4 _BlurOffset;

    struct appdata_blur
    {
        float4 vertex : POSITION;
        float2 uv : TEXCOORD0;
    };

    struct v2f_blur
    {
        float4 pos : SV_POSITION;
        float2 uv : TEXCOORD0;
    };

    v2f_blur vertBlur(appdata_blur v)
    {
        v2f_blur o;
        o.pos = UnityObjectToClipPos(v.vertex);
        o.uv = v.uv;
        return o;
    }

    half4 SampleClamped(float2 uv)
    {
        return tex2D(_MainTex, clamp(uv, float2(0.001, 0.001), float2(0.999, 0.999)));
    }

    // Energy-conserving 9-tap separable Gaussian filter along _BlurOffset.xy (sum = 1.000)
    half4 fragBlur(v2f_blur i) : SV_Target
    {
        float2 stepUv = _BlurOffset.xy;
        half4 sum = SampleClamped(i.uv) * 0.2270270h;

        sum += SampleClamped(i.uv + stepUv * 1.3846154) * 0.3162162h;
        sum += SampleClamped(i.uv - stepUv * 1.3846154) * 0.3162162h;

        sum += SampleClamped(i.uv + stepUv * 3.2307692) * 0.0702703h;
        sum += SampleClamped(i.uv - stepUv * 3.2307692) * 0.0702703h;

        // Energy-neutral intermediate softening tap for creamy wide frosting
        half4 midAvg = (SampleClamped(i.uv + stepUv * 2.2) + SampleClamped(i.uv - stepUv * 2.2)) * 0.5h;
        sum = lerp(sum, midAvg, 0.16h);

        sum.a = 1.0h;
        return sum;
    }
    ENDCG

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            Name "GlassBlurPass"
            CGPROGRAM
            #pragma vertex vertBlur
            #pragma fragment fragBlur
            #pragma target 3.0
            ENDCG
        }
    }

    Fallback Off
}
