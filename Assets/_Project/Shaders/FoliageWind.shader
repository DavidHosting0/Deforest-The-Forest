Shader "Deforest/FoliageWind"
{
    Properties
    {
        _Color ("Tint", Color) = (0.78, 0.9, 0.62, 1)
        _MainTex ("Leaf", 2D) = "white" {}
        _Cutoff ("Cutoff", Range(0, 1)) = 0.35
        _WindStrength ("Wind", Range(0, 0.2)) = 0.035
        _Translucency ("Translucency", Range(0, 1)) = 0.42
    }

    SubShader
    {
        Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" "IgnoreProjector"="True" }
        Cull Off

        CGPROGRAM
        #pragma surface surf Leaf vertex:vert alphatest:_Cutoff addshadow
        #pragma target 3.0

        sampler2D _MainTex;
        fixed4 _Color;
        float _WindStrength;
        float _Translucency;

        struct Input
        {
            float2 uv_MainTex;
        };

        void vert(inout appdata_full v)
        {
            float crown = saturate(v.vertex.y);
            float sway = sin(_Time.y * 1.35 + v.vertex.x * 1.7 + v.vertex.z * 1.3);
            float sway2 = cos(_Time.y * 0.9 + v.vertex.z * 1.1);
            v.vertex.x += sway * _WindStrength * crown;
            v.vertex.z += sway2 * _WindStrength * 0.7 * crown;
        }

        half4 LightingLeaf(SurfaceOutput s, half3 lightDir, half atten)
        {
            half wrap = saturate(dot(s.Normal, lightDir) * 0.45 + 0.55);
            half back = saturate(dot(-s.Normal, lightDir)) * _Translucency;
            half3 col = s.Albedo * _LightColor0.rgb * (wrap + back) * atten;
            return half4(col, s.Alpha);
        }

        void surf(Input IN, inout SurfaceOutput o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            o.Albedo = c.rgb;
            o.Alpha = c.a;
        }
        ENDCG
    }

    FallBack "Transparent/Cutout/VertexLit"
}
