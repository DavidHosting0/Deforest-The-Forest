Shader "Deforest/MapReliefVertexColor"
{
    // Built-in Render Pipeline flat-shaded vertex-colored surface shader for the 3D diorama world map.
    // Supports full directional soft shadow casting and receiving without extra texture dependencies.
    Properties
    {
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _AmbientLift ("Ambient Lift", Range(0, 0.5)) = 0.08
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Lambert fullforwardshadows addshadow
        #pragma target 3.0

        fixed4 _Color;
        half _AmbientLift;

        struct Input
        {
            float4 color : COLOR;
            float3 worldPos;
        };

        void surf(Input IN, inout SurfaceOutput o)
        {
            fixed3 c = IN.color.rgb * _Color.rgb;
            o.Albedo = c;
            o.Emission = c * _AmbientLift;
            o.Alpha = 1.0;
        }
        ENDCG
    }

    FallBack "Diffuse"
}
