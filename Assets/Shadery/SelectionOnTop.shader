// Aditivní shader pro kroužek výběru (Unit_Selection).
// Vykreslí se úplně nakonec (po terénu, budovách i mlze) a nic ho nezakryje (ZTest Always).
// UI se kreslí až po něm, takže kroužek je pod tlačítky a panely.
Shader "Axiom/SelectionOnTop"
{
    Properties
    {
        _TintColor ("Barva", Color) = (0.5, 0.5, 0.5, 0.5)
        _MainTex ("Textura", 2D) = "white" {}
    }

    SubShader
    {
        // Overlay = vykreslí se po všech průhledných objektech
        Tags { "Queue" = "Overlay" "IgnoreProjector" = "True" "RenderType" = "Transparent" "PreviewType" = "Plane" }
        Blend SrcAlpha One
        ColorMask RGB
        Cull Off
        Lighting Off
        ZWrite Off
        // Nic ho nezakryje – je vidět i přes terén a budovy
        ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _TintColor;

            struct appdata
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // Stejný výpočet jako Legacy Particles/Additive
                fixed4 col = 2.0f * i.color * _TintColor * tex2D(_MainTex, i.uv);
                col.a = saturate(col.a);
                return col;
            }
            ENDCG
        }
    }
}
