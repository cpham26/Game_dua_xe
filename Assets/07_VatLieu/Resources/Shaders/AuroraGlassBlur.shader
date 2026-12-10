Shader "Aurora/GlassBlur"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
        _BlurOffset ("Blur Offset (px, py, spread, 0)", Vector) = (0.002, 0.002, 1.0, 0.0)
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

    half3 SampleClamped(float2 uv)
    {
        return tex2D(_MainTex, clamp(uv, float2(0.001, 0.001), float2(0.999, 0.999))).rgb;
    }

    // Pass 0: Dual Kawase 5-tap downsample (smooth anti-aliased pyramid reduction)
    half4 fragKawaseDown(v2f_blur i) : SV_Target
    {
        float2 halfPixel = _MainTex_TexelSize.xy * max(_BlurOffset.z, 0.5);
        half3 sum = SampleClamped(i.uv) * 4.0h;
        sum += SampleClamped(i.uv - halfPixel);
        sum += SampleClamped(i.uv + halfPixel);
        sum += SampleClamped(i.uv + float2(halfPixel.x, -halfPixel.y));
        sum += SampleClamped(i.uv - float2(halfPixel.x, -halfPixel.y));
        return half4(sum * 0.125h, 1.0h);
    }

    // Pass 1: Dual Kawase 8-tap tent upsample (creamy wide frosting with zero banding)
    half4 fragKawaseUp(v2f_blur i) : SV_Target
    {
        float2 halfPixel = _MainTex_TexelSize.xy * max(_BlurOffset.z, 0.5);
        half3 sum = SampleClamped(i.uv + float2(-halfPixel.x * 2.0, 0.0));
        sum += SampleClamped(i.uv + float2(-halfPixel.x, halfPixel.y)) * 2.0h;
        sum += SampleClamped(i.uv + float2(0.0, halfPixel.y * 2.0));
        sum += SampleClamped(i.uv + float2(halfPixel.x, halfPixel.y)) * 2.0h;
        sum += SampleClamped(i.uv + float2(halfPixel.x * 2.0, 0.0));
        sum += SampleClamped(i.uv + float2(halfPixel.x, -halfPixel.y)) * 2.0h;
        sum += SampleClamped(i.uv + float2(0.0, -halfPixel.y * 2.0));
        sum += SampleClamped(i.uv + float2(-halfPixel.x, -halfPixel.y)) * 2.0h;
        return half4(sum * (1.0h / 12.0h), 1.0h);
    }
    ENDCG

    SubShader
    {
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            Name "KawaseDown"
            CGPROGRAM
            #pragma vertex vertBlur
            #pragma fragment fragKawaseDown
            #pragma target 3.0
            ENDCG
        }

        Pass
        {
            Name "KawaseUp"
            CGPROGRAM
            #pragma vertex vertBlur
            #pragma fragment fragKawaseUp
            #pragma target 3.0
            ENDCG
        }
    }

    Fallback Off
}
