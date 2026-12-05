// Test-only probe: writes double-single results to a float render texture so the
// Editor can compare them with C# doubles (YAFE.Verify.GPU.DoubleSingleProbe).
// Pixel i: a = _Base (double-single), b = i * _Step (float).
//   r = ds_add(a, b).hi   g = ds_add(a, b).lo   b = ds_twoSum(a.hi, b).lo   a = ds_mul(a, a).lo
Shader "Hidden/YAFE/DSProbe" {
    SubShader {
        Cull Off ZWrite Off ZTest Always
        Pass {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "../../../Shaders/Include/YAFEDoubleSingle.cginc"
            float4 _Base;
            float _Step;
            float _Width;
            float4 frag (v2f_img i) : SV_Target {
                float idx = floor(i.uv.x * _Width);
                float b = idx * _Step;
                float2 s = ds_add(_Base.xy, ds_from(b));
                float2 t = ds_twoSum(_Base.x, b);
                float2 m = ds_mul(_Base.xy, _Base.xy);
                return float4(s.x, s.y, t.y, m.y);
            }
            ENDCG
        }
    }
}
