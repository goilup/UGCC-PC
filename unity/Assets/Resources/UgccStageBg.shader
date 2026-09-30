// UgccStageBg.shader -- the stage's background (chart section 8): a quad
// given directly in clip space with a colour per corner, opaque, under
// everything (no depth).
Shader "Ugcc/StageBg"
{
	SubShader
	{
		Tags { "Queue" = "Background" "RenderType" = "Opaque" "IgnoreProjector" = "True" }
		ZWrite Off
		ZTest Always
		Cull Off

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#include "UnityCG.cginc"

			struct appdata { float4 vertex : POSITION; float4 color : COLOR; };
			struct v2f { float4 pos : SV_POSITION; float4 color : COLOR; };

			v2f vert(appdata v)
			{
				v2f o;
				// clip space as given; flipped when the platform renders upside down into a target
				o.pos = float4(v.vertex.x, v.vertex.y * _ProjectionParams.x, UNITY_NEAR_CLIP_VALUE, 1);
				o.color = v.color;
				return o;
			}

			fixed4 frag(v2f i) : SV_Target { return fixed4(i.color.rgb, 1); }
			ENDCG
		}
	}
}
