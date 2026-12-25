using UnityEngine;
using static SpellDuel.DollMesh;

namespace SpellDuel
{
    internal static class DollPeople
    {
        internal static readonly Color Chestnut=C(0x743e31), Peach=C(0xffd9bc);
        internal static void Face(DollMesh b,Color hair,Color skin,bool beard=false)
        {
            int face=b.Mark;
            // Keep the eye plane and lip depth while broadening the mandible.
            // The last few sections turn under the chin instead of tapering to a point.
            b.Turn(Vector3.zero,.91f,skin,48,
                -.43f,0,-.427f,.062f,-.418f,.12f,-.402f,.175f,-.377f,.23f,
                -.346f,.284f,-.313f,.331f,-.28f,.37f,-.24f,.40f,-.20f,.419f,
                -.166f,.432f,-.13f,.441f,-.096f,.445f,-.06f,.45f,
                .02f,.456f,.09f,.454f,.19f,.429f,.31f,.357f,.41f,.24f,.46f,0);
            b.Sculpt(face,p=>{
                float jaw=Mathf.Clamp01((-p.y-.096f)/.334f);
                float depth=1f-.269f*jaw;
                float offset=.107f*jaw+.061f*jaw*jaw;
                return V(p.x,p.y,p.z*depth+offset);
            });
            b.Tint(face,(p,c)=>{
                float blush=Wash(Mathf.Abs(p.x)-.285f,.091f)*Wash(p.y+.172f,.052f)*Mathf.Clamp01(p.z*5);
                var shadow=Color.Lerp(c,C(0xb95f58),.21f*Mathf.Clamp01((p.y-.012f)*6)+.13f*Wash(p.y+.432f,.083f));
                return Color.Lerp(shadow,C(0xfb7477),blush*.34f);
            });
            foreach(int s in new[]{-1,1})
            {
                b.Oval(V(.442f*s,-.095f,0),V(.077f,.10f,.066f),skin);
                b.Oval(V(.467f*s,-.095f,.049f),V(.036f,.06f,.023f),C(0xef886c));
                for(int i=0;i<2;i++)
                {
                    float x=.266f+.027f*i;
                    b.Oval(V(s*x,-.177f+.01f*i,.303f-.023f*i),V(.006f,.011f,.005f),C(0xf69182),8,-18,s*37);
                }
                b.Sweep(V(.067f*s,.045f,.415f),V(.171f*s,.12f,.409f),V(.302f*s,.095f,.325f),.009f,.022f,0,Ink);
                if(beard)b.Oval(V(.097f*s,-.28f,.302f),V(.139f,.065f,.069f),hair,12,-16*s);
            }
            if(beard)b.Oval(V(0,-.39f,.191f),V(.232f,.17f,.135f),hair);
            b.Ramp(face,.25f);
            int expression=b.Mark;
            b.Sweep(V(0,-.116f,.394f),V(.003f,-.158f,.459f),V(-.016f,-.196f,.394f),.009f,.027f,.004f,C(0xf7b18e));
            b.Sweep(V(-.024f,-.19f,.416f),V(-.011f,-.199f,.422f),V(.005f,-.199f,.414f),.002f,.008f,0,C(0xa65342));
            b.Sweep(V(-.092f,-.252f,.366f),V(.014f,-.281f,.381f),V(.089f,-.254f,.365f),.002f,.012f,.002f,C(0x612432));
            b.Ramp(expression,.75f);
        }
        internal static void Eyes(DollMesh b,Color iris)
        {
            int start=b.Mark;
            foreach(int s in new[]{-1,1})
            {
                var ink=C(0x201227);
                b.Lid(s,.122f,.076f,0,.001f,ink);
                b.Lid(s,.112f,.065f,-.004f,.007f,C(0xfff9f1));
                var p=V(.179f*s,-.001f,.405f);
                b.Oval(p,V(.068f,.076f,.014f),ink,20,0,18*s);
                b.Oval(p+V(0,-.005f,.006f),V(.059f,.063f,.012f),Color.Lerp(iris,Ink,.38f),18,0,18*s);
                b.Oval(p+V(0,-.032f,.011f),V(.048f,.033f,.012f),Color.Lerp(iris,Gold,.33f),16,0,18*s);
                b.Oval(p+V(0,.011f,.015f),V(.034f,.052f,.01f),ink,16,0,18*s);
                b.Sweep(V(.059f*s,-.004f,.427f),V(.148f*s,.101f,.438f),V(.297f*s,.041f,.348f),.006f,.023f,.013f,ink,.8f,10);
                b.Sweep(V(.232f*s,.054f,.393f),V(.286f*s,.043f,.365f),V(.337f*s,.079f,.319f),.009f,.024f,0,ink);
                b.Sweep(V(.079f*s,.044f,.423f),V(.19f*s,.121f,.399f),V(.283f*s,.084f,.346f),0,.009f,0,C(0xab5b54));
                b.Oval(p+V(-.021f,.029f,.03f),V(.018f,.021f,.007f),Color.white,10);
                b.Oval(p+V(.018f,-.038f,.025f),V(.009f,.008f,.005f),Cream,8);
            }
            b.Ramp(start,.75f);
        }
        // Chestnut side part shared by all sixteen class portraits. Hat cuts omit the crown tufts.
        internal static void Hair(DollMesh b,Color h,bool underHat,bool longHair)
        {
            int start=b.Mark;
            var light=Color.Lerp(h,C(0xfbb36c),.135f);
            var dark=Color.Lerp(h,Ink,.36f);
            b.Oval(V(0,.122f,-.088f),V(.505f,.471f,.455f),h,30);
            // The crown sweeps into stepped layers rather than radial cylinders.
            for(int j=-5;j<=5;j++)
            {
                float a=j*.307f, x=Mathf.Sin(a), z=-Mathf.Cos(a);
                float tip=longHair?-.866f:-.39f+.041f*((j+6)%3);
                b.Lock(V(.061f,.491f,-.147f),V(.72f*x,.125f,.675f*z-.137f),
                    V(.402f*x+.058f,tip,.384f*z-.021f),.158f,j%2==0?dark:h,.18f*j);
                b.Lock(V(.066f,.558f,.016f),V(.611f*x,.481f,.613f*z-.122f),
                    V(.523f*x-.091f,.017f-.079f*((j+6)%3),.55f*z-.042f),.155f,j%3==0?light:h,.31f*j);
            }
            for(int s=-1;s<=1;s+=2)
            {
                b.Lock(V(.121f*s,.486f,.158f),V(.491f*s,.287f,.287f),V(.418f*s,-.238f,.146f),.126f,dark,.33f);
                for(int i=0;i<3;i++)
                {
                    float y=.303f-.143f*i;
                    b.Lock(V(.092f*s,.503f,.169f),V(.44f*s,y+.133f,.263f),
                        V((.614f-.049f*i)*s,y-.079f,.118f),.115f,i==0?light:h,.44f*i);
                }
                b.Lock(V(.277f*s,.404f,.19f),V(.493f*s,.121f,.246f),V(.361f*s,-.164f,.28f),.079f,h,.79f);
            }
            b.Oval(V(0,.336f,.122f),V(.431f,.264f,.299f),h,24);
            // Off-centre part and wind-swept pointed fringe from the class portraits.
            b.Lock(V(.126f,.444f,.238f),V(.324f,.27f,.394f),V(.396f,-.102f,.266f),.122f,dark,.42f);
            b.Lock(V(.126f,.465f,.235f),V(.277f,.29f,.41f),V(.487f,.099f,.22f),.106f,h,.78f);
            b.Lock(V(.11f,.48f,.252f),V(.149f,.276f,.444f),V(.332f,.033f,.377f),.098f,h,.25f);
            b.Lock(V(.113f,.502f,.214f),V(-.25f,.406f,.453f),V(-.388f,-.147f,.315f),.161f,dark,.2f);
            b.Lock(V(.124f,.523f,.195f),V(-.188f,.469f,.481f),V(-.489f,.024f,.286f),.15f,h,.55f);
            b.Lock(V(.134f,.49f,.248f),V(-.116f,.375f,.498f),V(-.337f,-.057f,.364f),.125f,light,.81f);
            b.Lock(V(.102f,.485f,.247f),V(-.203f,.391f,.513f),V(-.213f,.015f,.421f),.115f,h,.11f);
            b.Lock(V(.107f,.451f,.29f),V(-.101f,.273f,.525f),V(-.072f,-.123f,.457f),.11f,h,.5f);
            b.Lock(V(.106f,.489f,.26f),V(.002f,.272f,.51f),V(-.192f,.114f,.423f),.093f,h,.38f);
            b.Lock(V(.079f,.44f,.302f),V(.115f,.175f,.507f),V(-.028f,-.019f,.464f),.051f,light,.6f);
            if(underHat)b.FitHat();
            else
            {
                b.Lock(V(.078f,.493f,.048f),V(.122f,.723f,.178f),V(.298f,.695f,.09f),.051f,h,.5f);
                b.Lock(V(.069f,.532f,.099f),V(-.168f,.739f,.111f),V(-.441f,.516f,.032f),.081f,h,.1f);
                b.Lock(V(.086f,.531f,.173f),V(.347f,.623f,.118f),V(.506f,.389f,.077f),.084f,light,.6f);
            }
            b.Ramp(start,.5f);
            // Narrow graphic highlights following the sweep of the forelocks.
            int gloss=b.Mark;
            var gleam=Color.Lerp(h,C(0xffd499),.49f);
            b.Sweep(V(-.268f,.296f,.43f),V(-.206f,.324f,.486f),V(-.169f,.351f,.45f),0,.019f,0,gleam,.47f);
            b.Sweep(V(-.18f,.33f,.452f),V(-.152f,.35f,.466f),V(-.129f,.376f,.446f),0,.009f,0,gleam,.52f);
            b.Sweep(V(.194f,.324f,.39f),V(.223f,.295f,.433f),V(.276f,.255f,.385f),0,.014f,0,gleam,.42f);
            if(underHat)b.FitHat();
            b.Ramp(gloss,.75f);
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
            bool tabard=id=="swordsman"||id=="mage"||id=="archmage"||id=="paladin"||id=="priest"||id=="bishop"||id=="inquisitor";
            if(tabard)
            {
                var lining=id=="paladin"?C(0x32458f):C(0xffeedb);
                b.Sweep(V(0,.492f,.176f),V(0,.294f,.264f),V(0,.111f,.209f),.117f,.148f,.112f,lining,.263f,10,16);
                for(int side=-1;side<=1;side+=2)
                {
                    b.Sweep(V(.097f*side,.431f,.203f),V(.084f*side,.238f,.258f),V(.089f*side,.129f,.21f),
                        .012f,.009f,.011f,main,.54f);
                    var a=V(.049f*side,.046f,.207f);
                    var m=V(.095f*side,hem*.56f,longCoat?.349f:.397f);
                    var tip=V((longCoat?.199f:.152f)*side,hem-(longCoat?.071f:.165f),longCoat?.314f:.276f);
                    b.Sweep(a,m,tip,.077f,.162f,0,lining,.247f,12,16);
                    b.Sweep(a+V(.03f*side,0,.02f),m+V(.116f*side,0,-.008f),tip,
                        .013f,.012f,0,trim,.8f,12);
                    b.Sweep(a+V(.009f*side,0,.046f),m+V(.014f*side,0,.068f),tip,.005f,.021f,0,main,.58f,12);
                }
                b.Sweep(V(-.201f,.451f,.19f),V(-.036f,.315f,.354f),V(.201f,.127f,.159f),.043f,.046f,.029f,Hide,.6f);
                b.Sweep(V(-.184f,.453f,.208f),V(-.021f,.319f,.371f),V(.202f,.127f,.165f),.006f,.006f,.003f,Gold);
            }
            if(longCoat&&!tabard)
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
            if(tabard)
            {
                for(int side=-1;side<=1;side+=2)
                {
                    var root=V(side*.192f,.472f,.087f);
                    b.Sweep(root,V(side*.24f,.604f,.026f),V(side*.205f,.66f,-.135f),.115f,.148f,.057f,main,.53f);
                    b.Sweep(V(.116f*side,.448f,.197f),V(.202f*side,.639f,.124f),V(.221f*side,.679f,-.158f),.008f,.021f,.012f,trim);
                }
                b.Turn(Vector3.zero,.89f,Cream,24,.441f,.15f,.517f,.176f,.575f,.133f,.59f,.114f);
            }
            else b.Turn(V(0,0,0),.88f,id=="ninja"||id=="assassin"?sash:main,18,.424f,.16f,.467f,.268f,.528f,.292f,.59f,.242f,.6f,.13f);
            b.Jewel(V(0,.454f,tabard?.231f:.245f),.055f,id=="mage"||id=="archmage"?C(0xe789ff):C(0x45dacc));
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
