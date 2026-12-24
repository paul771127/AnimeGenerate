using UnityEngine;
using static SpellDuel.DollMesh;

namespace SpellDuel
{
    internal static class DollPeople
    {
        internal static readonly Color Chestnut=C(0x80402b), Peach=C(0xffc594);
        internal static void Face(DollMesh b,Color hair,Color skin,bool beard=false)
        {
            b.Turn(Vector3.zero,.91f,skin,28,
                -.435f,0,-.415f,.14f,-.36f,.26f,-.285f,.36f,-.18f,.425f,-.06f,.454f,
                .06f,.46f,.19f,.429f,.31f,.357f,.41f,.24f,.46f,0);
            foreach(int s in new[]{-1,1})
            {
                b.Oval(V(.442f*s,-.095f,0),V(.077f,.10f,.066f),skin);
                b.Oval(V(.467f*s,-.095f,.049f),V(.036f,.06f,.023f),C(0xef886c));
                b.Oval(V(.283f*s,-.176f,.294f),V(.064f,.029f,.012f),C(0xff907f),12,0,s*37);
                b.Sweep(V(.092f*s,.053f,.417f),V(.177f*s,.111f,.407f),V(.264f*s,.08f,.344f),.012f,.032f,.004f,hair);
                if(beard)b.Oval(V(.097f*s,-.28f,.302f),V(.139f,.065f,.069f),hair,12,-16*s);
            }
            if(beard)b.Oval(V(0,-.39f,.191f),V(.232f,.17f,.135f),hair);
            b.Oval(V(0,-.167f,.387f),V(.025f,.019f,.017f),C(0xec926d),10);
            b.Sweep(V(-.072f,-.223f,.361f),V(0,-.293f,.358f),V(.072f,-.223f,.361f),.009f,.017f,.009f,Ink);
        }
        internal static void Eyes(DollMesh b,Color iris)
        {
            foreach(int s in new[]{-1,1})
            {
                var p=V(.175f*s,0,.38f);
                b.Oval(p,V(.09f,.121f,.028f),Ink,18,-s*5,s*21);
                b.Oval(p+V(0,-.009f,.007f),V(.082f,.108f,.029f),Cream,16,0,s*21);
                b.Oval(p+V(-s*.006f,.002f,.023f),V(.068f,.104f,.028f),Ink,16,0,s*21);
                b.Oval(p+V(-s*.004f,-.046f,.038f),V(.051f,.049f,.015f),iris,14,0,s*21);
                b.Oval(p+V(-s*.007f,.009f,.044f),V(.045f,.073f,.017f),C(0x28182b),14,0,s*21);
                b.Oval(p+V(-.024f,.052f,.062f),V(.022f,.026f,.011f),Color.white,10);
                b.Oval(p+V(.022f,-.049f,.057f),V(.009f,.009f,.006f),Cream,8);
            }
        }
        // Chestnut side part shared by all sixteen class portraits. Hat cuts omit the crown tufts.
        internal static void Hair(DollMesh b,Color h,bool underHat,bool longHair)
        {
            Color hi=Color.Lerp(h,C(0xf6ab61),.23f),low=Color.Lerp(h,Ink,.34f);
            b.Oval(V(0,.125f,-.092f),V(.505f,.451f,.441f),h,22);
            for(int i=0;i<11;i++)
            {
                float a=-1.68f+.336f*i,x=Mathf.Sin(a),z=-Mathf.Cos(a);
                float bottom=longHair?-.67f:-.29f+.048f*(i%3);
                b.Sweep(V(.24f*x,.39f,.23f*z),V(.57f*x,.1f,.57f*z-.055f),V(.435f*x,bottom,.43f*z-.038f),
                    .12f,.22f,0,i%3==0?low:h,.75f,7,10);
            }
            for(int s=-1;s<=1;s+=2)
            {
                b.Sweep(V(.28f*s,.36f,.13f),V(.518f*s,.14f,.145f),V(.403f*s,-.205f,.196f),.115f,.15f,0,low);
                b.Sweep(V(.18f*s,.427f,.2f),V(.514f*s,.26f,.251f),V(.408f*s,-.04f,.266f),.11f,.134f,0,h);
            }
            b.Oval(V(0,.32f,.155f),V(.427f,.252f,.288f),h,20);
            for(int i=0;i<6;i++)
            {
                float x=-.42f+.146f*i;
                var a=V(.132f+x*.32f,.442f,.29f);
                var m=V(x+.013f,.34f,.49f-.70f*x*x);
                var z=V(x-.035f,.057f+.058f*((i+1)%3),.458f-.82f*x*x);
                b.Sweep(a,m,z,.089f,.171f,0,i==2||i==5?hi:h,.69f,8,11);
                b.Sweep(a+V(0,0,.08f),m+V(-.018f,0,.1f),Vector3.Lerp(m,z,.65f)+V(0,0,.046f),0,.017f,0,hi);
            }
            if(underHat){b.FitHat();return;}
            for(int i=0;i<7;i++)
            {
                float a=i*.91f;
                b.Sweep(V(.09f,.43f,.01f),V(.21f*Mathf.Cos(a),.635f,.18f*Mathf.Sin(a)),
                    V(.43f*Mathf.Cos(a),.455f+.08f*(i%2),.37f*Mathf.Sin(a)),.11f,.115f,0,i%2==0?h:hi);
            }
            b.Sweep(V(.025f,.467f,0),V(.08f,.766f,0),V(-.204f,.642f,.034f),.079f,.058f,0,h);
        }

        internal static void Coat(DollMesh b,string id,Color main,Color inner,Color trim,bool longCoat)
        {
            bool leather=id=="novice"||id=="ranger"||id=="archer";
            var sash=id=="berserker"||id=="assassin"?C(0xc32e49):id=="ninja"?C(0x3758af):Hide;
            float hem=longCoat?-.49f:-.145f;
            b.Turn(Vector3.zero,.794f,main,18,hem,0,hem,.355f,hem+.056f,.351f,.084f,.269f,.307f,.268f,.435f,.295f,.52f,.185f,.56f,0);
            b.Turn(Vector3.zero,.81f,trim,18,hem+.019f,.359f,hem+.04f,.356f);
            if(longCoat)
            {
                Color panel=id=="berserker"?C(0x4d6596):id=="summoner"?C(0x76352b):id=="bishop"?C(0x744183):inner;
                b.Sweep(V(0,.065f,.208f),V(.012f,hem*.52f,.262f),V(0,hem+.022f,.286f),.069f,.099f,.128f,panel,.19f,8,12);
                b.Jewel(V(0,hem+.139f,.305f),.048f,trim);
                for(int s=-1;s<=1;s+=2)
                    b.Sweep(V(.065f*s,.08f,.219f),V(.087f*s,hem*.52f,.26f),V(.121f*s,hem+.016f,.282f),.012f,.015f,.016f,trim);
                if(id=="priest"||id=="bishop"||id=="inquisitor"){
                    b.Rod(V(0,-.077f,.253f),V(0,-.293f,.309f),.017f,Gold);
                    b.Rod(V(-.063f,-.148f,.283f),V(.063f,-.148f,.283f),.016f,Gold);
                }
            }
            b.Turn(Vector3.zero,.81f,inner,16,.082f,.237f,.14f,.24f);
            for(int s=-1;s<=1;s+=2)
            {
                b.Sweep(V(s*.196f,.5f,.138f),V(s*.106f,.29f,.246f),V(0,.132f,.19f),.041f,.024f,.006f,trim,.6f);
                b.Sweep(V(s*.09f,.09f,.174f),V(s*.128f,hem*.47f,.208f),V(s*.185f,hem,.204f),.014f,.018f,.008f,trim);
                b.Oval(V(s*.161f,.497f,.106f),V(.187f,.068f,.136f),main,12,19*s);
                b.Jewel(V(s*.174f,.462f,.237f),.043f,inner);
            }
            b.Sweep(V(-.21f,.467f,.162f),V(.015f,.286f,.309f),V(.202f,.12f,.13f),.035f,.041f,.029f,leather?Hide:inner,.55f);
            b.Turn(Vector3.zero,.84f,sash,16,.05f,.277f,.124f,.267f);
            b.Jewel(V(0,.09f,.236f),.058f,inner);
            b.Turn(V(0,0,0),.88f,id=="ninja"||id=="assassin"?sash:main,18,.424f,.16f,.467f,.268f,.528f,.292f,.59f,.242f,.6f,.13f);
            b.Jewel(V(0,.468f,.245f),.063f,id=="mage"||id=="archmage"?C(0xe789ff):C(0x45dacc));
            if(leather)
            {
                b.Oval(V(-.24f,.036f,.144f),V(.123f,.128f,.07f),C(0xa45935));
                b.Oval(V(-.24f,.079f,.166f),V(.127f,.072f,.063f),Hide);
                b.Jewel(V(-.24f,.039f,.23f),.026f,Gold);
            }
            if(id=="archer"||id=="marksman"||id=="ranger")
            {
                b.Rod(V(-.03f,.063f,-.265f),V(.31f,.476f,-.317f),.092f,Hide);
                for(int i=0;i<3;i++)
                {
                    var p=V(.412f+i*.06f,.63f-i*.05f,-.329f);
                    b.Rod(V(.284f,.376f,-.31f),p,.015f,Gold);
                    b.Oval(p,V(.03f,.082f,.027f),main,8,-39);
                }
            }
        }
        internal static void Boot(DollMesh b,Color main,Color trim)
        {
            b.Turn(Vector3.zero,1,main,14,-.37f,.113f,-.19f,.099f,-.108f,.126f,-.037f,.105f,.04f,.073f);
            b.Turn(Vector3.zero,1,trim,14,-.153f,.121f,-.112f,.131f,-.094f,.122f);
            b.Oval(V(0,-.329f,.062f),V(.137f,.103f,.193f),main,14);
            b.Oval(V(0,-.388f,.066f),V(.141f,.046f,.194f),Ink,14);
            b.Jewel(V(0,-.139f,.119f),.032f,trim);
        }
    }
}
