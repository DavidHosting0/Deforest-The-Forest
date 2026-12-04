Shader "Deforest/StylizedLowPolyWater"
{
    // Built-in Render Pipeline water for river ribbons and swamp pools.
    // Vertex colours (baked by WorldWaterMeshBuilder): R = bank foam (1 at the shoreline, 0 mid-channel),
    // G = flow speed / cascade foam (0..1), B = depth fade (0 shallow, 1 deep). UV0 = flow direction in world XZ.
    Properties
    {
        _ShallowColor ("Shallow Color", Color) = (0.30, 0.62, 0.58, 1)
        _DeepColor ("Deep Color", Color) = (0.07, 0.27, 0.36, 1)
        _FoamColor ("Foam Color", Color) = (0.92, 0.97, 0.95, 1)
        _MinAlpha ("Shallow Alpha", Range(0, 1)) = 0.52
        _MaxAlpha ("Deep Alpha", Range(0, 1)) = 0.9
        _WaveAmplitude ("Wave Amplitude", Range(0, 0.4)) = 0.07
        _WaveFrequency ("Wave Frequency", Range(0.05, 1.5)) = 0.42
        _WaveSpeed ("Wave Speed", Range(0, 4)) = 1.1
        _FlowScroll ("Flow Scroll", Range(0, 4)) = 1.4
        _FoamCutoff ("Bank Foam Start", Range(0.2, 0.98)) = 0.62
        _GlintPower ("Glint Power", Range(8, 256)) = 140
        _GlintStrength ("Glint Strength", Range(0, 2)) = 0.15
        _SwampTint ("Swamp Tint", Color) = (0.30, 0.38, 0.20, 1)
        [Toggle] _SwampMode ("Swamp Mode", Float) = 0
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        LOD 200

        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fog
            #include "UnityCG.cginc"
            #include "UnityLightingCommon.cginc"

            fixed4 _ShallowColor;
            fixed4 _DeepColor;
            fixed4 _FoamColor;
            fixed4 _SwampTint;
            half _MinAlpha;
            half _MaxAlpha;
            half _WaveAmplitude;
            half _WaveFrequency;
            half _WaveSpeed;
            half _FlowScroll;
            half _FoamCutoff;
            half _GlintPower;
            half _GlintStrength;
            half _SwampMode;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float2 flow : TEXCOORD1;
                fixed4 color : COLOR;
                UNITY_FOG_COORDS(2)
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
                float a = hash21(i);
                float b = hash21(i + float2(1, 0));
                float c = hash21(i + float2(0, 1));
                float d = hash21(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float waveHeight(float2 xz, float2 flow, float speed01)
            {
                // Quantised time keeps the motion choppy and low-poly instead of smooth.
                float t = floor(_Time.y * 6.0) / 6.0;
                float along = dot(xz, flow);
                float s = sin(along * _WaveFrequency - t * _WaveSpeed * (0.6 + speed01 * 1.4));
                float c = cos(dot(xz, float2(-flow.y, flow.x)) * _WaveFrequency * 1.7 + t * _WaveSpeed * 0.7);
                return (s * 0.6 + c * 0.4) * _WaveAmplitude;
            }

            v2f vert(appdata v)
            {
                v2f o;
                float3 wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                float2 flow = v.uv;
                if (dot(flow, flow) < 0.0001) flow = float2(1, 0);
                flow = normalize(flow);
                float calm = 1.0 - v.color.r;
                wp.y += waveHeight(wp.xz, flow, v.color.g) * calm * (_SwampMode > 0.5 ? 0.35 : 1.0);
                o.worldPos = wp;
                o.flow = flow;
                o.color = v.color;
                o.pos = UnityWorldToClipPos(float4(wp, 1.0));
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // Flat facets from screen-space derivatives give the low-poly look without extra normals.
                float3 n = normalize(cross(ddy(i.worldPos), ddx(i.worldPos)));
                if (n.y < 0) n = -n;
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.worldPos);

                float depth01 = saturate(i.color.b);
                fixed3 col = lerp(_ShallowColor.rgb, _DeepColor.rgb, depth01);
                if (_SwampMode > 0.5)
                {
                    col = lerp(col, _SwampTint.rgb, 0.65);
                }

                // Flowing ripple streaks along the current.
                float scroll = _Time.y * _FlowScroll * (0.4 + i.color.g);
                float2 uv = i.worldPos.xz * 0.35 - i.flow * scroll;
                float streak = noise2(uv * float2(1.0, 2.2));
                col *= 0.9 + streak * 0.2;

                float3 lightDir = normalize(_WorldSpaceLightPos0.xyz);
                float diffuse = saturate(dot(n, lightDir)) * 0.35 + 0.65;
                col *= diffuse;

                float3 refl = reflect(-lightDir, n);
                float glint = pow(saturate(dot(refl, viewDir)), _GlintPower) * _GlintStrength;
                col += glint * _LightColor0.rgb;

                // Bank foam plus cascade/rapids foam (green channel near 1 marks the waterfall).
                float shore = smoothstep(_FoamCutoff, 1.0, i.color.r);
                float ripple = noise2(i.worldPos.xz * 1.1 + _Time.y * 0.4);
                float foam = shore * (0.45 + 0.35 * ripple) * 0.65;
                float rapids = smoothstep(0.82, 1.0, i.color.g);
                foam = saturate(foam + rapids * (0.45 + 0.45 * noise2(i.worldPos.xz * float2(2.4, 2.4) - i.flow * _Time.y * 2.5)));
                col = lerp(col, _FoamColor.rgb, foam);

                float alpha = lerp(_MinAlpha, _MaxAlpha, depth01);
                alpha = saturate(alpha + foam * 0.35);

                fixed4 c = fixed4(col, alpha);
                UNITY_APPLY_FOG(i.fogCoord, c);
                return c;
            }
            ENDCG
        }
    }

    FallBack "Transparent/Diffuse"
}
