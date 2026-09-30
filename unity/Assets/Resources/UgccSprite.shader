// UgccSprite.shader -- the play field's marks, ribbons and effects: NoteArt's
// premultiplied atlas tinted by the vertex colour (its alpha fading the whole
// sprite).  _SrcBlend / _DstBlend pick the material: One, OneMinusSrcAlpha
// for the marks; One, One (additive) for glows and bursts.  No depth, no
// culling (the engine's right-handed view matrix mirrors Unity's winding).
Shader "Ugcc/Sprite"
{
	Properties
	{
		_MainTex ("Atlas", 2D) = "white" {}
		[Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src", Float) = 1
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

			fixed4 frag(v2f i) : SV_Target
			{
				fixed4 t = tex2D(_MainTex, i.uv);
				return fixed4(t.rgb * i.color.rgb * i.color.a, t.a * i.color.a);
			}
			ENDCG
		}
	}
}
