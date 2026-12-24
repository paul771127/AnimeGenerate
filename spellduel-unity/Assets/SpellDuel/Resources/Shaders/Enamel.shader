Shader "SpellDuel/Enamel"
{
    Properties
    {
        _Color ("Tint",Color) = (1,1,1,1)
        _Glow ("Reaction", Color) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            struct vertex { float4 p:POSITION; float3 n:NORMAL; half4 paint:COLOR; };
            struct varyingData { float4 p:SV_POSITION; half3 n:TEXCOORD0; half3 view:TEXCOORD1; half3 paint:COLOR; };
            half4 _Color, _Glow;
            varyingData vert(vertex v)
            {
                varyingData o;
                o.p=UnityObjectToClipPos(v.p);
                o.n=UnityObjectToWorldNormal(v.n);
                o.view=normalize(WorldSpaceViewDir(v.p));
                o.paint=v.paint.rgb;
                return o;
            }
            half4 frag(varyingData i):SV_Target
            {
                half3 n=normalize(i.n), view=normalize(i.view);
                half3 light=normalize(half3(-.42,.83,.24)+view*.48);
                half d=dot(n,light);
                half3 fill=lerp(half3(.72,.665,.795),half3(1.02,1,.965),smoothstep(-.33,.32,d));
                // A small warm bounce softens the underside of cheeks and cloth folds.
                fill*=.92+.115*saturate(d);
                fill+=half3(.102,.066,.041)*saturate(-n.y);
                half rim=1-saturate(dot(n,view));
                half shine=pow(saturate(dot(n,normalize(light+view))),28);
                half3 paint=i.paint*fill + half3(1,.9,.72)*(.078*shine+.21*rim*rim*saturate(n.y+.54));
                paint=paint*_Color.rgb+_Glow.rgb*_Glow.a;
                #ifndef UNITY_COLORSPACE_GAMMA
                    paint=GammaToLinearSpace(paint);
                #endif
                return half4(paint,1);
            }
            ENDCG
        }
    }
    Fallback "Diffuse"
}
