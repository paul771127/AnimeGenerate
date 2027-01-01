Shader "SpellDuel/Enamel"
{
    Properties
    {
        _Color ("Tint",Color) = (1,1,1,1)
        _Glow ("Reaction",Color) = (0,0,0,0)
        _Line ("Ink width",Range(0,2)) = 1
        _See ("See-through (0 solid, 0.5 half, 0.75 mostly clear)",Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        // 全部用 float：half（min precision）在 Cel 這一段會讓 FXC 編譯器當掉（Invalid Bytecode: Incompatible min precision type），
        // 手機上（metal、gles3）整個 shader 編譯失敗、退回灰色的 Diffuse（使用者回報主角全變灰色）
        CGINCLUDE
        #include "UnityCG.cginc"
        struct InputVertex { float4 p:POSITION; float3 n:NORMAL; float4 paint:COLOR; };
        struct Stroke { float4 p:SV_POSITION; float3 n:TEXCOORD0; float4 paint:TEXCOORD1; };
        float4 _Color, _Glow;
        float _Line, _See;
        // 半透明（第三人稱的主角，避免擋住視線）：不用混色，照螢幕像素交錯丟掉一部分點（4 階），不透明的排序、描邊都照舊
        void SeeThrough(float4 pixel)
        {
            float2 q=floor(pixel.xy);
            float t=frac(q.x*.5+q.y*.75);   // 0、.25、.5、.75 交錯
            clip(t-_See+.001);
        }
        float4 Finish(float3 c)
        {
            c=c*_Color.rgb+_Glow.rgb*_Glow.a;
            #ifndef UNITY_COLORSPACE_GAMMA
                c=GammaToLinearSpace(c);
            #endif
            return float4(c,1);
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
            float4 Cel(Stroke i):SV_Target
            {
                SeeThrough(i.p);
                float3 n=normalize(i.n);
                float3 key=normalize(float3(-.42,.83,-.72));
                float d=dot(n,key);
                float3 baseInk=i.paint.rgb;
                // Small derivative band keeps the painted shadow edge stable during motion.
                float w=clamp(fwidth(d)*.55,.003,.04);
                float3 dark=float3(.51,.43,.62), mid=float3(.745,.675,.845);
                float3 result;
                if(i.paint.a<.375)
                    result=baseInk*lerp(float3(.92,.717,.723),float3(1.015,1.015,1.02),smoothstep(-.16-w,-.16+w,d));
                else if(i.paint.a<.625)
                    result=baseInk*lerp(lerp(dark,mid,step(-.17,d)),float3(1.12,1.075,1.055),step(.32,d));
                else if(i.paint.a<.875)
                    result=baseInk; // Hand-painted iris, eyelid, lip and glints.
                else
                {
                    float3 shade=lerp(dark,mid,smoothstep(-.34-w,-.34+w,d));
                    shade=lerp(shade,float3(1.055,1.018,1.015),smoothstep(.17-w,.17+w,d));
                    result=baseInk*shade;
                    float highlight=step(.79,baseInk.r)*step(.57,baseInk.g)*step(.994,dot(n,normalize(key+float3(0,0,-1))));
                    result=lerp(result,float3(1,.976,.88),highlight*.23);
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
            float4 Ink(Stroke i):SV_Target
            {
                SeeThrough(i.p);
                clip(abs(i.paint.a-.75)-.09);
                return Finish(float3(.082,.049,.133)+i.paint.rgb*.112);
            }
            ENDCG
        }
    }
    Fallback "Diffuse"
}
