Shader "AiRougue/SlashArc"
{
    Properties
    {
        _Color ("Slash Color", Color) = (0.75,0.92,1,1)
        _Progress ("Progress", Range(0,1)) = 0.35
    }

    SubShader
    {
        Tags { "Queue"="Transparent+6" "RenderType"="Transparent" "IgnoreProjector"="True" }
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

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // uv.y = 0.5..1 为前方扇形半圆，中心在 (0.5, 0.5)
                float2 p = i.uv * 2.0 - 1.0;
                float r = length(p);
                float angle = atan2(p.x, p.y); // 前方(+Y)为 0，左负右正

                // 110 度扇形半角约 0.96 rad
                float arcMask = 1.0 - smoothstep(0.75, 1.08, abs(angle));
                float outerEdge = 1.0 - smoothstep(0.78, 0.98, r);
                float innerEdge = smoothstep(0.42 + _Progress * 0.25, 0.72, r);
                float crescent = arcMask * outerEdge * innerEdge;

                float fade = 1.0 - smoothstep(0.25, 1.0, _Progress);
                float alpha = saturate(crescent * fade * 1.45);
                fixed3 col = lerp(_Color.rgb, fixed3(1, 1, 1), crescent * 0.65);
                return fixed4(col, alpha * _Color.a);
            }
            ENDCG
        }
    }
}
