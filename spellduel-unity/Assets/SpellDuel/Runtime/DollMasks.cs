using UnityEngine;
using static SpellDuel.DollMesh;

namespace SpellDuel
{
    // Fit a rounded mask to an existing animated head. The core, arms, tentacles and
    // damage colliders remain on the encounter's original rig.
    internal static class DollMasks
    {
        internal static GameObject Fit(Transform bone,int style,Vector3 center,float scale)
        {
            var go=Part(bone,"Guardian mask "+style,b=>Build(b,style));
            go.transform.localPosition=center;
            go.transform.localScale=Vector3.one*scale;
            return go;
        }

        static void Build(DollMesh b,int style)
        {
            Color shell=style==0?C(0x833c40):style==1?C(0x754732):style==2?C(0x504999):
                style==3?C(0xbb6842):style==4?C(0xb97845):C(0x486178);
            Color accent=style==0?C(0xff6633):style==1?C(0x91da4b):style==2?C(0x78edfa):
                style==3?C(0xd63a42):style==4?C(0x7eddd6):C(0x2df7f6);
            b.Oval(Vector3.zero,V(.55f,.48f,.448f),shell,20);
            b.Oval(V(0,-.06f,.214f),V(.478f,.323f,.294f),Ink,18);
            for(int s=-1;s<=1;s+=2)
            {
                var e=V(s*.204f,-.036f,.478f);
                b.Oval(e,V(.102f,.138f,.056f),accent,16,0,s*16);
                b.Oval(e+V(-.023f,.052f,.044f),V(.032f,.041f,.023f),Color.white,10);
                b.Oval(V(s*.272f,.121f,.423f),V(.194f,.046f,.054f),Gold,12,s*16,s*23);
                b.Oval(V(s*.344f,-.155f,.416f),V(.056f,.024f,.02f),C(0xfe8b61),10,0,s*22);
                if(style==2)
                    b.Sweep(V(s*.334f,-.282f,.251f),V(s*.505f,-.643f,.36f),V(s*.672f,-.25f,.373f),.119f,.093f,0,accent);
                else if(style==1)
                    for(int i=0;i<3;i++)
                        b.Oval(V(s*(.253f+.123f*i),.418f-.068f*i,.032f),V(.162f,.304f,.139f),i==1?C(0x39844b):accent,12,-s*(19+i*22));
                else
                    b.Sweep(V(s*.374f,.216f,.023f),V(s*.679f,.3f,-.041f),V(s*.612f,.59f,-.129f),.138f,.104f,0,style==5?Gold:Cream);
            }
            b.Jewel(V(0,.241f,.398f),.109f,accent);
            b.Sweep(V(-.076f,-.213f,.469f),V(0,-.277f,.486f),V(.076f,-.213f,.469f),.012f,.017f,.012f,Cream);
            if(style==0||style==3)b.Sweep(V(0,.406f,.133f),V(0,.937f,-.105f),V(0,.526f,-.427f),.163f,.182f,0,accent);
            if(style==4||style==5)b.Turn(Vector3.zero,1,Gold,18,.249f,.487f,.306f,.447f);
        }
    }
}
