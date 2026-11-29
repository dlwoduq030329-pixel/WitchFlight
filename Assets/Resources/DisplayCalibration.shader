Shader "Hidden/WitchFlight/DisplayCalibration"
{
 SubShader { Tags { "RenderPipeline"="UniversalPipeline" }
  Pass { ZWrite Off ZTest Always Cull Off
   HLSLPROGRAM
   #pragma vertex Vert
   #pragma fragment Frag
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
   float4 _DisplayCalibration;
   half4 Frag(Varyings input) : SV_Target {
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    half4 c=SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_LinearClamp,input.texcoord);
    float3 rgb=max(c.rgb,0);
    #ifndef UNITY_COLORSPACE_GAMMA
    rgb=LinearToSRGB(rgb);
    #endif
    float y=dot(rgb,float3(.2126,.7152,.0722));
    rgb=pow(saturate(lerp(y.xxx,rgb,_DisplayCalibration.y)),exp2(-_DisplayCalibration.x));
    #ifndef UNITY_COLORSPACE_GAMMA
    rgb=SRGBToLinear(rgb);
    #endif
    return half4(rgb,c.a);
   }
   ENDHLSL
  }
 }
}
