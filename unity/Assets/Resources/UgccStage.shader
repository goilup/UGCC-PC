// UgccStage.shader -- a stage object as the game draws it (wwp3ds stage.md
// 2.3): untextured, flat _Color, alpha blended with depth test and write, no
// culling (the engine's right-handed view matrix mirrors Unity's winding),
// and exp2 fog on the view depth:  f = 1 - exp(-(density x depth)^2),
// rgb = lerp(colour, fog colour, f).  A fragment below 0.00125 alpha is
// dropped.  Fog is set per frame through globals (_UgccFogDensity 0 = off).
Shader "Ugcc/Stage"
{
	Properties
	{
		_Color ("Colour", Color) = (1, 1, 1, 1)
	}
	SubShader
	{
		Tags { "Queue" = "Geometry" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
		Blend SrcAlpha OneMinusSrcAlpha
		ZWrite On
		ZTest LEqual
		Cull Off

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#include "UnityCG.cginc"

			fixed4 _Color;
			float4 _UgccFogColor;
			float _UgccFogDensity;

			struct v2f { float4 pos : SV_POSITION; float depth : TEXCOORD0; };

			v2f vert(float4 vertex : POSITION)
			{
				v2f o;
				o.pos = UnityObjectToClipPos(vertex);
				o.depth = -UnityObjectToViewPos(vertex).z;
				return o;
			}

			fixed4 frag(v2f i) : SV_Target
			{
				float4 c = _Color;
				clip(c.a - 0.00125);
				float d = _UgccFogDensity * max(i.depth, 0);
				float f = saturate(1 - exp(-d * d));
				c.rgb = lerp(c.rgb, _UgccFogColor.rgb, f);
				return c;
			}
			ENDCG
		}
	}
}
