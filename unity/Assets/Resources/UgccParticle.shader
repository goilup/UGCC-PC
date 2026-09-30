// UgccParticle.shader -- the stage's spawned particles (chart section 5): the
// skin sheet's sprite (straight alpha) times the vertex colour, added
// (SRC_ALPHA, ONE: the effect manager's blend mode 1), no depth -- camera-
// facing quads in world space, drawn after the stage's models.
Shader "Ugcc/Particle"
{
	Properties
	{
		_MainTex ("Sheet", 2D) = "white" {}
	}
	SubShader
	{
		Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
		Blend SrcAlpha One
		ZWrite Off
		ZTest Always
		Cull Off

		Pass
		{
			CGPROGRAM
			#pragma vertex vert
			#pragma fragment frag
			#include "UnityCG.cginc"

			sampler2D _MainTex;

			struct appdata { float4 vertex : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
			struct v2f { float4 pos : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };

			v2f vert(appdata v)
			{
				v2f o;
				o.pos = UnityObjectToClipPos(v.vertex);
				o.color = v.color;
				o.uv = v.uv;
				return o;
			}

			fixed4 frag(v2f i) : SV_Target { return tex2D(_MainTex, i.uv) * i.color; }
			ENDCG
		}
	}
}
