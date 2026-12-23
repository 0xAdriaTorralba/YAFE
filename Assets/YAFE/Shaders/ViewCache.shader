// Shows the picture of a 2D GPU view that YAFE.GPU.ViewCache keeps in a texture (docs/deep-zoom/DESIGN.md,
// section 14). The fractal shaders draw into that texture only when the view changes; this shader draws the
// texture on the page for each frame.
//   _CacheST    : texture coordinate of the picture = uv * xy + zw. The uv of the image on the page is the
//                 coordinate in the square view (RawImage.uvRect), so this maps the visible part to the picture.
//   _CacheClamp : xy = smallest, zw = largest texture coordinate (the centres of the outer texels of the
//                 picture). A preview fills only a part of its texture; the clamp keeps the other texels out.
Shader "YAFE/ViewCache" {
    Properties {
        _MainTex ("Texture (unused, RawImage needs it)", 2D) = "white" {}
        _CacheTex ("Picture of the view", 2D) = "black" {}
    }
    SubShader {
        // The same tags and state as the fractal shaders (YAFE/Escape2D): this material takes their place on
        // the RawImage of the view.
        Tags { "RenderType"="Opaque" "Queue"="Transparent" "IgnoreProjector"="True" "PreviewType"="Plane" }
        LOD 100
        Cull Off ZWrite Off

        Pass {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #include "UnityCG.cginc"

            sampler2D _CacheTex;
            float4 _CacheST;
            float4 _CacheClamp;

            struct appdata {
                float4 vertex : POSITION;
                float2 texcoord : TEXCOORD0;
            };

            struct v2f {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata v) {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord * _CacheST.xy + _CacheST.zw;
                return o;
            }

            float4 frag(v2f i) : SV_Target {
                return tex2D(_CacheTex, clamp(i.uv, _CacheClamp.xy, _CacheClamp.zw));
            }
            ENDCG
        }
    }
}
