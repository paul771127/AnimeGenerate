Shader "SpellDuel/Enamel"
{
    Properties
    {
        _Color ("Tint",Color) = (1,1,1,1)
        _Glow ("Reaction",Color) = (0,0,0,0)
        _Line ("Ink width",Range(0,2)) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        CGINCLUDE
        #include "UnityCG.cginc"
        struct InputVertex { float4 p:POSITION; float3 n:NORMAL; half4 paint:COLOR; };
        struct Stroke { float4 p:SV_POSITION; half3 n:TEXCOORD0; half4 paint:TEXCOORD1; };
        half4 _Color, _Glow;
        float _Line;
        half4 Finish(half3 c)
        {
            c=c*_Color.rgb+_Glow.rgb*_Glow.a;
            #ifndef UNITY_COLORSPACE_GAMMA
                c=GammaToLinearSpace(c);
            #endif
            return half4(c,1);
        }
        Stroke BaseVertex(InputVertex v)
        {
            Stroke o;
            o.p=UnityObjectToClipPos(v.p);
            o.n=mul((float3x3)UNITY_MATRIX_V,UnityObjectToWorldNormal(v.n));
            o.paint=v.paint;
            return o;
        }
        ENDCG
        Pass
        {
            Name "CEL"
            Cull Back
            CGPROGRAM
            #pragma vertex BaseVertex
            #pragma fragment Cel
            #pragma target 3.0
            half4 Cel(Stroke i):SV_Target
            {
                half3 n=normalize(i.n);
                half3 key=normalize(half3(-.42,.83,-.72));
                half d=dot(n,key);
                half3 baseInk=i.paint.rgb;
                // Small derivative band keeps the painted shadow edge stable during motion.
                half w=clamp(fwidth(d)*.55,.003,.04);
                half3 dark=half3(.51,.43,.62), mid=half3(.745,.675,.845);
                half3 result;
                if(i.paint.a<.375)
                    result=baseInk*lerp(half3(.92,.717,.723),half3(1.015,1.015,1.02),smoothstep(-.16-w,-.16+w,d));
                else if(i.paint.a<.625)
                    result=baseInk*lerp(lerp(dark,mid,step(-.17,d)),half3(1.12,1.075,1.055),step(.32,d));
                else if(i.paint.a<.875)
                    result=baseInk; // Hand-painted iris, eyelid, lip and glints.
                else
                {
                    half3 shade=lerp(dark,mid,smoothstep(-.34-w,-.34+w,d));
                    shade=lerp(shade,half3(1.055,1.018,1.015),smoothstep(.17-w,.17+w,d));
                    result=baseInk*shade;
                    half highlight=step(.79,baseInk.r)*step(.57,baseInk.g)*step(.994,dot(n,normalize(key+half3(0,0,-1))));
                    result=lerp(result,half3(1,.976,.88),highlight*.23);
                }
                return Finish(result);
            }
            ENDCG
        }
        Pass
        {
            Name "INK"
            Cull Front
            ZWrite Off
            Offset 1, 1
            CGPROGRAM
            #pragma vertex Outline
            #pragma fragment Ink
            Stroke Outline(InputVertex v)
            {
                Stroke o=BaseVertex(v);
                // Bound the width both in screen pixels and in model space.
                float span=length(mul((float3x3)unity_ObjectToWorld,float3(0,1,0)));
                float halfHeight=max(1.0,_ScreenParams.y*.5);
                float clipWidth=min(2.6*o.p.w/halfHeight,.0078*span*abs(UNITY_MATRIX_P._m11));
                float2 aspect=float2(_ScreenParams.y/_ScreenParams.x,_ProjectionParams.x);
                if(abs(v.paint.a-.75)>.09)
                    o.p.xy+=o.n.xy*aspect*clipWidth*_Line;
                return o;
            }
            half4 Ink(Stroke i):SV_Target
            {
                clip(abs(i.paint.a-.75)-.09);
                return Finish(half3(.082,.049,.133)+i.paint.rgb*.112);
            }
            ENDCG
        }
    }
    Fallback "Diffuse"
}
