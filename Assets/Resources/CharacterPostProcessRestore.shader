Shader "Hidden/WitchFlight/CharacterPostProcessRestore"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
        TEXTURE2D_X(_CharacterOriginal);
        TEXTURE2D_X(_CharacterMask);
        TEXTURE2D_X(_CharacterGlow);
        float4 _CharacterGrade, _CharacterFilter, _CharacterBloom, _CharacterBloomTint;
        float _CharacterTonemapping;
        float3 Grade(float3 c)
        {
            c *= _CharacterGrade.x * _CharacterFilter.rgb;
            c = max(0, (c - 0.18) * _CharacterGrade.z + 0.18);
            return max(0, lerp(Luminance(c).xxx, c, _CharacterGrade.y));
        }
        float3 Tone(float3 c)
        {
            if (_CharacterTonemapping > 1.5) return AcesTonemap(unity_to_ACES(c));
            if (_CharacterTonemapping > 0.5) return NeutralTonemap(c);
            return c;
        }
        half4 Composite(Varyings i) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            half4 bg = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, i.texcoord);
            float3 original = Grade(SAMPLE_TEXTURE2D_X(_CharacterOriginal, sampler_LinearClamp, i.texcoord).rgb);
            float mask = saturate(SAMPLE_TEXTURE2D_X(_CharacterMask, sampler_LinearClamp, i.texcoord).r);
            float3 glow = SAMPLE_TEXTURE2D_X(_CharacterGlow, sampler_LinearClamp, i.texcoord).rgb * _CharacterBloom.x * _CharacterBloomTint.rgb;
            // Bloom extends beyond the silhouette; source emission is only visible character pixels.
            float3 body = Tone(original + glow);
            float3 result = lerp(bg.rgb, body, mask) + Tone(glow) * (1 - mask);
            return half4(result, bg.a);
        }
        half4 Extract(Varyings i) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
            float3 c = Grade(SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, i.texcoord).rgb);
            float mask = saturate(SAMPLE_TEXTURE2D_X(_CharacterMask, sampler_LinearClamp, i.texcoord).r);
            float b = Max3(c.r, c.g, c.b);
            float soft = clamp(b - _CharacterBloom.y + _CharacterBloom.z, 0, 2 * _CharacterBloom.z);
            soft = soft * soft / (4 * _CharacterBloom.z + 0.0001);
            return half4(min(c, 64) * (max(b - _CharacterBloom.y, soft) / max(b, 0.0001)) * mask, 1);
        }
        half4 Blur(Varyings i, float2 axis)
        {
            float2 d = axis * _BlitTexture_TexelSize.xy * _CharacterBloom.w * 0.5;
            half4 c = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, i.texcoord) * 0.227027;
            c += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, i.texcoord + d * 1.384615) * 0.316216;
            c += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, i.texcoord - d * 1.384615) * 0.316216;
            c += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, i.texcoord + d * 3.230769) * 0.070270;
            c += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, i.texcoord - d * 3.230769) * 0.070270;
            return c;
        }
        half4 Horizontal(Varyings i) : SV_Target { UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i); return Blur(i, float2(1,0)); }
        half4 Vertical(Varyings i) : SV_Target { UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i); return Blur(i, float2(0,1)); }
        ENDHLSL
        Pass
        {
            Name "Composite"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Composite
            ENDHLSL
        }
        Pass
        {
            Name "Extract"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Extract
            ENDHLSL
        }
        Pass
        {
            Name "Horizontal"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Horizontal
            ENDHLSL
        }
        Pass
        {
            Name "Vertical"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Vertical
            ENDHLSL
        }
    }
}
