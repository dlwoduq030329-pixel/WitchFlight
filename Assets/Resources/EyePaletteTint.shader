Shader "Hidden/WitchFlight/EyePaletteTint"
{
    Properties
    {
        _MainTex ("Eye texture", 2D) = "white" {}
        _PaletteColor ("Iris color", Color) = (1,1,1,1)
        _PupilOnly ("Four-white eyes", Float) = 0
        _ShapeMask ("Full eye shape (sparkling preset)", 2D) = "black" {}
        _FaceBase ("Face base texture (_MainTex of the body material)", 2D) = "black" {}
        _FillWhite ("Fill four-white eye area", Float) = 0
        _FillColor ("Four-white fill color", Color) = (1,1,1,1)
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            sampler2D _ShapeMask;
            sampler2D _FaceBase;
            float4 _PaletteColor;
            float4 _FillColor;
            float _PupilOnly;
            float _FillWhite;
            float Saturation(float3 c)
            {
                float high = max(c.r, max(c.g, c.b));
                return (high - min(c.r, min(c.g, c.b))) / max(high, 0.0001);
            }
            float4 frag(v2f_img input) : SV_Target
            {
                float4 source = tex2D(_MainTex, input.uv);
                float high = max(source.r, max(source.g, source.b));
                float saturation = Saturation(source.rgb);
                // Keep sclera, highlights, dark outlines and other expression atlas regions.
                float iris = step(0.12, high) * step(0.2, saturation);
                float pupil = 1 - step(0.12, high);
                float mask = lerp(iris, pupil, _PupilOnly);
                float shade = lerp(lerp(0.55, 1, high), 1, _PupilOnly);
                // Alpha 0 = no palette tint (preset four-white eyes only need the fill below).
                source.rgb = lerp(source.rgb, _PaletteColor.rgb * shade, mask * _PaletteColor.a);

                // Four-white eyes only draw the pupil; elsewhere the face base shows through.
                // Where the base has a painted (coloured) iris inside the full eye shape, put the
                // fill colour under the pupil layer. Bases without a painted eye are unchanged.
                float4 shape = tex2D(_ShapeMask, input.uv);
                float shapeHigh = max(shape.r, max(shape.g, shape.b));
                float lavender = step(0.8, shapeHigh) * (1 - step(0.15, Saturation(shape.rgb)));
                float4 face = tex2D(_FaceBase, input.uv);
                float faceHigh = max(face.r, max(face.g, face.b));
                // Painted iris is bright and coloured; dark grey expression outlines are kept.
                float fill = _FillWhite * step(0.5, shape.a) * (1 - lavender)
                    * step(0.5, face.a) * step(0.15, faceHigh) * step(0.25, Saturation(face.rgb));
                source.rgb = lerp(source.rgb, source.rgb * source.a + _FillColor.rgb * (1 - source.a), fill);
                source.a = lerp(source.a, 1, fill);
                return source;
            }
            ENDCG
        }
    }
}
