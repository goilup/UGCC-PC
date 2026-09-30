// UgccStageLine.shader -- a stage object's lines, as UgccStage.shader draws
// its faces (flat _Color, alpha blended, depth test and write, exp2 fog on
// the view depth), but each segment a quad widened on screen to
// _UgccLineWidth pixels, so a line keeps the same share of the view at any
// resolution (GL lines are one pixel whatever the size).  Every vertex
// carries its segment's other end (TEXCOORD1) and its side (TEXCOORD0.x).
Shader "Ugcc/StageLine"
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
			float _UgccLineWidth;       // pixels
			float4 _UgccViewportPx;     // the play viewport (w, h): clip space spans it, not the window

			struct appdata { float4 vertex : POSITION; float2 side : TEXCOORD0; float3 other : TEXCOORD1; };
			struct v2f { float4 pos : SV_POSITION; float depth : TEXCOORD0; };

			v2f vert(appdata v)
			{
				v2f o;
				float4 a = UnityObjectToClipPos(v.vertex);
				float4 b = UnityObjectToClipPos(float4(v.other, 1));
				// the segment's direction on screen (pixels); the far end behind the eye: use this end's own w
				float2 sa = a.xy / max(a.w, 1e-4) * _UgccViewportPx.xy;
				float2 sb = b.xy / max(b.w, 1e-4) * _UgccViewportPx.xy;
				float2 d = sb - sa;
				float len = length(d);
				d = len > 1e-5 ? d / len : float2(1, 0);
				float2 n = float2(-d.y, d.x);
				// half the width each side; clip-space units: 2 across the screen
				a.xy += n * v.side.x * _UgccLineWidth / _UgccViewportPx.xy * a.w;
				o.pos = a;
				o.depth = -UnityObjectToViewPos(v.vertex).z;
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
