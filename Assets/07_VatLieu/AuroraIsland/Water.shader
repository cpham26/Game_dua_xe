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
            #include "UnityCG.cginc"

            sampler2D _CoastalDepth;
            fixed4 _Deep, _Shoal;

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

            fixed4 frag(Output input) : SV_Target
            {
                float2 xy = input.world.xz;
                float2 uv = xy / float2(10800.0, 16800.0) + 0.5;
                float inside = step(0.0, uv.x) * step(uv.x, 1.0) * step(0.0, uv.y) * step(uv.y, 1.0);
                float depth = tex2D(_CoastalDepth, saturate(uv)).r * inside;
                float phaseA = dot(xy, float2(0.118, 0.32)) + _Time.y * 0.66;
                float phaseB = dot(xy, float2(-0.21, 0.49)) - _Time.y * 0.49;
                float3 view = normalize(_WorldSpaceCameraPos.xyz - input.world);
                float resolved = 1.0 - smoothstep(0.75, 2.5, max(fwidth(phaseA), fwidth(phaseB)));
                float crest = smoothstep(0.6, 1.0, (sin(phaseA) + sin(phaseB)) * 0.5) * resolved;
                float3 baseColor = lerp(_Deep.rgb, _Shoal.rgb, smoothstep(0.31, 0.98, depth));
                baseColor += crest * float3(0.016, 0.032, 0.034);
                baseColor = lerp(baseColor, float3(0.166, 0.297, 0.357), pow(1.0 - saturate(view.y), 4.1) * 0.58);
                fixed4 result = fixed4(baseColor, 1);
                UNITY_APPLY_FOG(input.fogCoord, result);
                return result;
            }
            ENDCG
        }
    }
}
