// Surgeon-console viewer for STEVE in VR (built-in render pipeline): the left eye sees the left endoscope
// camera's image, the right eye the right one's, like the da Vinci stereo viewer. Works in multi-pass,
// single-pass instanced and multiview stereo; in mono it shows the right camera.
Shader "SteveVR/StereoViewer"
{
    Properties
    {
        _LeftTex ("Left eye", 2D) = "black" {}
        _RightTex ("Right eye", 2D) = "black" {}
        _Brightness ("Brightness", Float) = 1
        _Vignette ("Vignette (endoscope lens falloff)", Range(0, 1)) = 0.35
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            sampler2D _LeftTex;
            sampler2D _RightTex;
            float _Brightness;
            float _Vignette;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert (appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            #if defined(USING_STEREO_MATRICES)
                fixed4 c = unity_StereoEyeIndex == 0 ? tex2D(_LeftTex, i.uv) : tex2D(_RightTex, i.uv);
            #else
                fixed4 c = tex2D(_RightTex, i.uv);
            #endif
                // Endoscope optics: the light and the lens fall off toward the corners.
                float2 d = i.uv - 0.5;
                float v = 1.0 - _Vignette * smoothstep(0.12, 0.5, dot(d, d));
                return fixed4(c.rgb * _Brightness * v, 1);
            }
            ENDCG
        }
    }
}
