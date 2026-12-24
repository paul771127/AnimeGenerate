using UnityEngine;
using static SpellDuel.DollMesh;

namespace SpellDuel
{
    internal static class DollPeople
    {
        internal static readonly Color Chestnut=C(0x80402b), Peach=C(0xffcfaa);
        internal static void Face(DollMesh b,Color hair,Color skin,bool beard=false)
        {
            int face=b.Mark;
            b.Turn(Vector3.zero,.91f,skin,48,
                -.435f,0,-.429f,.073f,-.412f,.148f,-.38f,.224f,-.334f,.303f,-.28f,.369f,
                -.237f,.403f,-.20f,.426f,-.166f,.441f,-.13f,.451f,-.096f,.455f,-.06f,.457f,
                .02f,.46f,.09f,.454f,.19f,.429f,.31f,.357f,.41f,.24f,.46f,0);
            b.Tint(face,(p,c)=>{
                float blush=Wash(Mathf.Abs(p.x)-.285f,.091f)*Wash(p.y+.172f,.052f)*Mathf.Clamp01(p.z*5);
                var shadow=Color.Lerp(c,C(0xb95f58),.21f*Mathf.Clamp01((p.y-.012f)*6)+.13f*Wash(p.y+.432f,.083f));
                return Color.Lerp(shadow,C(0xfb7477),blush*.87f);
            });
            foreach(int s in new[]{-1,1})
            {
                b.Oval(V(.442f*s,-.095f,0),V(.077f,.10f,.066f),skin);
                b.Oval(V(.467f*s,-.095f,.049f),V(.036f,.06f,.023f),C(0xef886c));
                for(int i=0;i<2;i++)
                {
                    float x=.266f+.027f*i;
                    b.Oval(V(s*x,-.177f+.01f*i,.32f-.021f*i),V(.006f,.011f,.005f),C(0xffded0),8,-18,s*37);
                }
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
                int irisStart=b.Mark;
                b.Oval(p+V(-s*.004f,-.039f,.038f),V(.056f,.063f,.016f),iris,18,0,s*21);
                b.Tint(irisStart,(q,c)=>Color.Lerp(Color.Lerp(c,Ink,.68f),Color.Lerp(c,Gold,.55f),Mathf.Clamp01(-q.y*11)));
                b.Sweep(p+V(.037f*s,.094f,-.003f),p+V(.084f*s,.084f,-.006f),p+V(.11f*s,.091f,-.024f),.013f,.014f,0,Ink);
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
                float bottom=longHair?-.67f:-.308f+.047f*(i%3);
                b.Sweep(V(.24f*x,.39f,.23f*z),V(.605f*x,.07f,.58f*z-.055f),V(.353f*x,bottom,.382f*z-.038f),
                    .12f,.22f,0,i%3==0?low:h,.75f,7,10);
            }
            // Layers radiate from the crown and curl under the nape.
            for(int i=-4;i<=4;i++)
            {
                float a=.331f*i;
                float x=Mathf.Sin(a),z=-Mathf.Cos(a);
                float y=longHair?-.543f:-.268f+.039f*((i+5)%3);
                b.Lock(V(.065f+.081f*x,.508f,.112f*z-.062f),
                    V(.777f*x-.041f,.248f,.714f*z-.141f),
                    V(.405f*x+.042f,y,.422f*z-.064f),.134f,i%3==0?Color.Lerp(low,h,.51f):h,i*.3f);
            }
            for(int s=-1;s<=1;s+=2)
            {
                b.Sweep(V(.28f*s,.36f,.13f),V(.518f*s,.14f,.145f),V(.403f*s,-.205f,.196f),.115f,.15f,0,low);
                b.Sweep(V(.18f*s,.427f,.2f),V(.514f*s,.26f,.251f),V(.408f*s,-.04f,.266f),.11f,.134f,0,h);
            }
            for(int s=-1;s<=1;s+=2)
            {
                b.Lock(V(.287f*s,.34f,.108f),V(.551f*s,.071f,.139f),V(.392f*s,-.245f,.135f),.094f,h,.8f);
                b.Lock(V(.237f*s,.37f,.163f),V(.467f*s,.183f,.293f),V(.421f*s,-.13f,.204f),.079f,h,.2f);
            }
            b.Oval(V(0,.32f,.155f),V(.427f,.252f,.288f),h,20);
            // Asymmetric part and staggered tips leave the brows visible.
            b.Lock(V(.17f,.464f,.18f),V(.47f,.304f,.264f),V(.39f,-.128f,.286f),.113f,low,.4f);
            b.Lock(V(.11f,.46f,.21f),V(-.408f,.446f,.275f),V(-.397f,-.076f,.301f),.121f,h,.9f);
            b.Lock(V(.126f,.467f,.266f),V(-.262f,.462f,.435f),V(-.333f,.065f,.361f),.134f,h,.2f);
            b.Lock(V(.151f,.452f,.283f),V(.339f,.366f,.397f),V(.315f,.067f,.382f),.106f,h,.7f);
            b.Lock(V(.139f,.476f,.277f),V(.19f,.315f,.453f),V(.264f,.122f,.408f),.095f,h,.6f);
            b.Lock(V(.114f,.459f,.302f),V(.083f,.276f,.49f),V(-.104f,.043f,.451f),.119f,h,.2f);
            b.Lock(V(.112f,.473f,.318f),V(-.045f,.34f,.496f),V(-.237f,.125f,.418f),.123f,h,.05f);
            b.Lock(V(.104f,.431f,.341f),V(.052f,.238f,.514f),V(.122f,.096f,.453f),.071f,h,.8f);
            if(underHat){b.FitHat();return;}
            for(int i=0;i<7;i++)
            {
                float a=i*.91f;
                b.Sweep(V(.09f,.43f,.01f),V(.21f*Mathf.Cos(a),.635f,.18f*Mathf.Sin(a)),
                    V(.43f*Mathf.Cos(a),.455f+.08f*(i%2),.37f*Mathf.Sin(a)),.11f,.115f,0,i%2==0?h:hi);
            }
            b.Lock(V(.043f,.511f,.162f),V(-.161f,.722f,.144f),V(-.338f,.484f,.153f),.068f,h,.9f);
            b.Sweep(V(.025f,.467f,0),V(.08f,.766f,0),V(-.204f,.642f,.034f),.079f,.058f,0,h);
        }

        internal static void Coat(DollMesh b,string id,Color main,Color inner,Color trim,bool longCoat)
        {
            bool leather=id=="novice"||id=="ranger"||id=="archer";
            var sash=id=="berserker"||id=="assassin"?C(0xc32e49):id=="ninja"?C(0x3758af):Hide;
            float hem=longCoat?-.49f:-.145f;
            // Flared skirt panels share a continuous hemline with both rows of piping.
            int skirt=b.Mark;
            b.Turn(Vector3.zero,.794f,main,56,hem,0,hem,.365f,hem+.032f,.358f,
                Mathf.Lerp(hem,.084f,.44f),.304f,.064f,.271f,.084f,.269f,.178f,.258f,
                .283f,.28f,.374f,.293f,.435f,.295f,.52f,.185f,.56f,0);
            b.Tint(skirt,(p,c)=>{
                float a=Mathf.Atan2(p.x,p.z/.794f);
                float t=Mathf.Clamp01((.087f-p.y)/(.087f-hem));
                float shade=.12f+.11f*Mathf.Cos(8*a+.53f*t)*t+.22f*Wash(p.y-.093f,.059f)+.26f*Wash(p.y-.459f,.069f);
                return Color.Lerp(c,Ink,shade);
            });
            b.Turn(Vector3.zero,.799f,inner,56,hem-.004f,.363f,hem+.005f,.369f,hem+.052f,.355f);
            b.Turn(Vector3.zero,.809f,trim,56,hem+.009f,.368f,hem+.026f,.363f);
            b.Turn(Vector3.zero,.81f,trim,56,hem+.049f,.356f,hem+.056f,.354f);
            b.Sculpt(skirt,p=>{
                float a=Mathf.Atan2(p.x,p.z/.794f);
                float t=Mathf.Clamp01((.087f-p.y)/(.087f-hem));
                float fold=t*t*(.041f*Mathf.Sin(8*a+.52f*t)+.022f*Mathf.Sin(5*a));
                return V(p.x*(1+fold),p.y+t*t*(.018f*Mathf.Cos(6*a)-.021f+.03f*Mathf.Cos(a)),p.z*(1+fold));
            });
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
            // Raised lapels, braid and fastening tabs. Each trim sits on its own curved seam.
            bool magic=id=="mage"||id=="archmage"||id=="summoner"||id=="bishop"||id=="priest";
            for(int s=-1;s<=1;s+=2)
            {
                var collar=Color.Lerp(main,magic?Cream:inner,.34f);
                b.Sweep(V(.235f*s,.468f,.123f),V(.191f*s,.357f,.253f),V(.021f*s,.23f,.244f),
                    .072f,.087f,0,collar,.33f,9);
                b.Sweep(V(.259f*s,.447f,.144f),V(.199f*s,.317f,.277f),V(.019f*s,.223f,.251f),
                    .01f,.014f,.006f,trim,.84f,10);
                b.Sweep(V(.147f*s,.46f,.227f),V(.067f*s,.451f,.296f),V(0,.356f,.282f),
                    .049f,.04f,.014f,magic?inner:main,.55f);
                b.Sweep(V(.218f*s,.427f,.203f),V(.123f*s,.376f,.293f),V(0,.398f,.276f),
                    .009f,.011f,.009f,trim);
                for(int i=0;i<3;i++)
                    b.Oval(V((.088f+.049f*i)*s,.397f+.009f*i,.272f-.018f*i),V(.013f,.014f,.012f),Gold,8);
                b.Oval(V(.166f*s,.087f,.192f),V(.023f,.061f,.023f),Hide,10,0,38*s);
                b.Oval(V(.164f*s,.098f,.21f),V(.012f,.013f,.011f),Gold,8);
                if(magic)
                {
                    for(int i=0;i<3;i++)
                    {
                        var leaf=V((.168f+.043f*i)*s,hem+.075f,.244f-i*.027f);
                        b.Sweep(leaf,leaf+V(.013f*s,.05f,0),leaf+V(.046f*s,.117f-i*.026f,-.041f),
                            .006f,.036f,0,trim,.5f);
                    }
                }
            }
            b.Turn(Vector3.zero,.846f,sash,28,.038f,.278f,.056f,.287f,.123f,.279f,.14f,.265f);
            b.Turn(Vector3.zero,.849f,Color.Lerp(sash,Gold,.41f),28,.052f,.288f,.063f,.289f);
            b.Turn(Vector3.zero,.849f,Color.Lerp(sash,Gold,.41f),28,.113f,.284f,.122f,.282f);
            b.Ring(V(0,.092f,.252f),.068f,.012f,trim);
            if(!leather)
            {
                var pouch=V(-.258f,.026f,.129f);
                b.Oval(pouch,V(.084f,.107f,.09f),magic?C(0x74438f):Hide,16,-12);
                b.Oval(pouch+V(0,.035f,.033f),V(.088f,.057f,.067f),inner,14,-12);
                b.Jewel(pouch+V(0,.01f,.097f),.024f,trim);
                b.Sweep(V(-.112f,.067f,.235f),V(-.188f,-.065f,.272f),V(-.249f,.014f,.195f),.008f,.01f,.009f,Gold);
            }
            b.Jewel(V(0,.09f,.257f),.059f,inner);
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
            var edge=Color.Lerp(main,Ink,.52f);
            b.Turn(Vector3.zero,1,edge,18,-.279f,.114f,-.245f,.116f,-.226f,.111f);
            b.Turn(Vector3.zero,1,trim,18,-.272f,.115f,-.263f,.119f);
            b.Oval(V(0,-.364f,.078f),V(.142f,.048f,.187f),edge,20);
            for(int s=-1;s<=1;s+=2)
            {
                b.Sweep(V(s*.114f,-.324f,.158f),V(s*.097f,-.225f,.139f),V(0,-.229f,.1f),.012f,.016f,.011f,edge);
                b.Oval(V(.089f*s,-.245f,.085f),V(.019f,.018f,.014f),trim,10);
            }
            b.Jewel(V(0,-.139f,.119f),.035f,trim);
        }
    }
}
