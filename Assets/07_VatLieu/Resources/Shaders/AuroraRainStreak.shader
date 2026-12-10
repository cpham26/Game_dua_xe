Shader "Aurora/RainStreak"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
        }

        Cull Off
        Lighting Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;

            float4x4 _AuroraRainClipMatrix;
            float3 _AuroraRainClipCenter;
            float3 _AuroraRainClipExtents;
            float _AuroraRainClipActive;
            // Global daylight/ambient rain tint set by AuroraEnvironmentController (a > 0 when initialized)
            float4 _AuroraRainLight;

            struct appdata
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                float2 texcoord : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
                float3 worldPos : TEXCOORD1;
                UNITY_FOG_COORDS(2)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.texcoord, _MainTex);
                half3 envTint = _AuroraRainLight.a > 0.01 ? (half3)_AuroraRainLight.rgb : half3(1.0h, 1.0h, 1.0h);
                o.color = fixed4(v.color.rgb * _Color.rgb * envTint, v.color.a * _Color.a);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                if (_AuroraRainClipActive > 0.5)
                {
                    float3 localPos = mul(_AuroraRainClipMatrix, float4(i.worldPos, 1.0)).xyz - _AuroraRainClipCenter;
                    if (all(abs(localPos) < _AuroraRainClipExtents))
                    {
                        discard;
                    }
                }

                fixed4 col = tex2D(_MainTex, i.uv) * i.color;
                UNITY_APPLY_FOG(i.fogCoord, col);
                return col;
            }
            ENDCG
        }
    }

    Fallback "Sprites/Default"
}
