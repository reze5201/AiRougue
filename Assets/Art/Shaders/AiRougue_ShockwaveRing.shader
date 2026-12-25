Shader "AiRougue/ShockwaveRing"
{
    Properties
    {
        _Color ("Wave Color", Color) = (1,0.55,0.15,1)
        _Progress ("Progress", Range(0,1)) = 0.3
        _RingWidth ("Ring Width", Range(0.05,0.5)) = 0.22
    }

    SubShader
    {
        Tags { "Queue"="Transparent+5" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        Lighting Off
        ZWrite Off
        Blend SrcAlpha One

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            fixed4 _Color;
            float _Progress;
            float _RingWidth;

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 centered = i.uv * 2.0 - 1.0;
                float dist = length(centered);
                float angle = atan2(centered.y, centered.x);
                float ripple = sin(angle * 10.0 + _Progress * 12.0) * 0.035;

                float radius = lerp(0.18, 0.96, _Progress) + ripple;
                float ring = 1.0 - smoothstep(0.0, _RingWidth, abs(dist - radius));
                float coreFill = (1.0 - smoothstep(0.0, radius, dist)) * 0.35;
                float fade = 1.0 - _Progress;
                float alpha = saturate((ring + coreFill) * fade * fade) * step(dist, 1.0);

                fixed3 col = lerp(_Color.rgb, fixed3(1, 1, 1), ring * 0.55);
                return fixed4(col, alpha * _Color.a);
            }
            ENDCG
        }
    }
}
