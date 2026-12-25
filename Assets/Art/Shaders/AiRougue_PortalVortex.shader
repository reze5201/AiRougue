Shader "AiRougue/PortalVortex"
{
    Properties
    {
        _Color ("Outer Color", Color) = (0.15,0.82,1,1)
        _InnerColor ("Inner Color", Color) = (0.75,0.95,1,1)
        _Speed ("Spin Speed", Float) = 2.2
    }

    SubShader
    {
        Tags { "Queue"="Transparent+3" "RenderType"="Transparent" "IgnoreProjector"="True" }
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
            fixed4 _InnerColor;
            float _Speed;

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 p = i.uv * 2.0 - 1.0;
                float r = length(p);
                float a = atan2(p.y, p.x);

                float t = _Time.y * _Speed;
                float spiral = sin(a * 5.0 + r * 12.0 - t * 3.0) * 0.5 + 0.5;
                float ring = 1.0 - smoothstep(0.0, 0.14, abs(r - 0.78));
                float core = 1.0 - smoothstep(0.0, 0.92, r);
                float pulse = 0.85 + 0.15 * sin(t * 2.5);

                float alpha = saturate((core * (0.45 + 0.55 * spiral) + ring * 0.85) * pulse) * step(r, 1.0);
                fixed3 col = lerp(_Color.rgb, _InnerColor.rgb, saturate(core * 0.8 + ring * 0.4));
                return fixed4(col, alpha);
            }
            ENDCG
        }
    }
}
