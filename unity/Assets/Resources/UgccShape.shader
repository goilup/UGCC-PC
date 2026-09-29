// UgccShape.shader -- the play field's one material: vertex colour, alpha
// blended, no depth, no culling (the view matrix is the engine's right-handed
// one, so Unity's winding would be mirrored).  TEXCOORD0.xy in [-1, 1] across
// a quad; TEXCOORD0.z picks the shape: 0 solid, 1 disc, 2 ring, 3 soft glow, 4 thin ring.
Shader "Ugcc/Shape"
{
	SubShader
	{
		Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
		Blend SrcAlpha OneMinusSrcAlpha
		ZWrite Off
		ZTest Always
		Cull Off

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#include "UnityCG.cginc"

			struct appdata { float4 vertex : POSITION; float4 color : COLOR; float4 uv : TEXCOORD0; };
			struct v2f { float4 pos : SV_POSITION; float4 color : COLOR; float4 uv : TEXCOORD0; };

			v2f vert(appdata v)
			{
				v2f o;
				o.pos = UnityObjectToClipPos(v.vertex);
				o.color = v.color;
				o.uv = v.uv;
				return o;
			}

			fixed4 frag(v2f i) : SV_Target
			{
				float r = length(i.uv.xy);
				float aa = max(fwidth(r), 1e-4);
				float a = 1;
				if (i.uv.z > 3.5)      a = saturate((1 - r) / aa) * saturate((r - 0.9) / aa);
				else if (i.uv.z > 2.5) a = saturate(1 - r) * saturate(1 - r);
				else if (i.uv.z > 1.5) a = saturate((1 - r) / aa) * saturate((r - 0.72) / aa);
				else if (i.uv.z > 0.5) a = saturate((1 - r) / aa);
				return fixed4(i.color.rgb, i.color.a * a);
			}
			ENDCG
		}
	}
}
