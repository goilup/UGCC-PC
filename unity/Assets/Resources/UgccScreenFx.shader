// UgccScreenFx.shader -- the chart's screen effects (section 6) and other
// flat 2D layers over the stage: vertices given in clip space (x, y in
// -1..1, y up) with a colour each; _SrcBlend / _DstBlend pick alpha blending
// (SrcAlpha, OneMinusSrcAlpha) or additive (SrcAlpha, One).  No depth.
Shader "Ugcc/ScreenFx"
{
	Properties
	{
		[Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src", Float) = 5
		[Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst", Float) = 10
	}
	SubShader
	{
		Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
		Blend [_SrcBlend] [_DstBlend]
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

			fixed4 frag(v2f i) : SV_Target { return i.color; }
			ENDCG
		}
	}
}
