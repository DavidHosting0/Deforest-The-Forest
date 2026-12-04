Shader "Deforest/FogOfWarOverlay"
{
    // Built-in Render Pipeline veil drawn over unexplored terrain.
    // Reads the globals published by WorldFogOfWarSystem:
    //   _DeforestFogTex          R8 128x128 (0 unexplored, ~0.5 explored, 1 active)
    //   _DeforestTerrainBounds   (originX, originZ, sizeX, sizeZ) in world metres
    Properties
    {
        _FogColor ("Fog Color", Color) = (0.64, 0.70, 0.66, 1)
        _MaxAlpha ("Unexplored Alpha", Range(0, 1)) = 0.93
        _ExploredAlpha ("Explored Alpha", Range(0, 1)) = 0.0
        _EdgeSoftness ("Edge Softness", Range(0.05, 0.6)) = 0.22
        _NoiseScale ("Wisp Scale", Range(0.002, 0.05)) = 0.012
        _NoiseSpeed ("Wisp Speed", Range(0, 0.5)) = 0.05
        _NearFadeStart ("Near Fade Start", Float) = 18
        _NearFadeEnd ("Near Fade End", Float) = 55
    }

    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 100

        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            sampler2D _DeforestFogTex;
            float4 _DeforestTerrainBounds;

            fixed4 _FogColor;
            half _MaxAlpha;
            half _ExploredAlpha;
            half _EdgeSoftness;
            half _NoiseScale;
            half _NoiseSpeed;
            half _NearFadeStart;
            half _NearFadeEnd;

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                UNITY_FOG_COORDS(1)
            };

            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float noise2(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(hash21(i), hash21(i + float2(1, 0)), f.x),
                            lerp(hash21(i + float2(0, 1)), hash21(i + float2(1, 1)), f.x), f.y);
            }

            v2f vert(appdata v)
            {
                v2f o;
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.pos = UnityObjectToClipPos(v.vertex);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float2 uv = (i.worldPos.xz - _DeforestTerrainBounds.xy) / max(_DeforestTerrainBounds.zw, float2(1, 1));
                float state = tex2D(_DeforestFogTex, uv).r;

                // 0 = unexplored (full veil), 0.5 = explored (thin/no veil), 1 = active (clear).
                float explored = smoothstep(0.15, 0.15 + _EdgeSoftness, state);
                float active = smoothstep(0.65, 0.65 + _EdgeSoftness, state);
                float veil = lerp(_MaxAlpha, _ExploredAlpha, explored);
                veil = lerp(veil, 0.0, active);

                float2 np = i.worldPos.xz * _NoiseScale + float2(_Time.y * _NoiseSpeed, -_Time.y * _NoiseSpeed * 0.6);
                float wisps = noise2(np) * 0.6 + noise2(np * 2.3 + 17.0) * 0.4;
                veil *= 0.82 + wisps * 0.3;

                // Never fog the ground right at the camera so the player always sees their surroundings.
                float camDist = distance(_WorldSpaceCameraPos, i.worldPos);
                veil *= smoothstep(_NearFadeStart, _NearFadeEnd, camDist);

                fixed4 c = fixed4(_FogColor.rgb, saturate(veil));
                UNITY_APPLY_FOG(i.fogCoord, c);
                return c;
            }
            ENDCG
        }
    }

    FallBack Off
}
