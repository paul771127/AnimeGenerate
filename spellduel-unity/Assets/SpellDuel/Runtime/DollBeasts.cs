using UnityEngine;
using static SpellDuel.DollMesh;

namespace SpellDuel
{
    // Each family has its own silhouette. Chapter equipment is applied after the anatomy.
    internal sealed class DollBeasts
    {
        readonly string id;
        readonly Color coat,accent,light;
        readonly bool fungus,plant,fish,crab,wing,beast,hood,spirit,jelly,armored,horns,flower,skull;
        internal readonly bool hover;
        internal readonly Transform root,head,left,right,feetL,feetR;
        readonly Transform rearL,rearR;
        readonly Vector3 rest;
        bool Has(string word)=>id.Contains(word);
        internal DollBeasts(Transform parent,string key,float height)
        {
            id=key;
            coat=C(0xd44234);accent=C(0xff9a27);light=C(0xffdf57);
            if(Has("forest")){coat=C(0x30835e);accent=C(0x92d34e);light=C(0xffcc45);}
            if(Has("sea")){coat=C(0x2376ab);accent=C(0x46dbca);light=C(0xffcc52);}
            if(Has("arena")){coat=C(0x994052);accent=C(0xe59342);light=C(0xffcd71);}
            if(Has("canyon")){coat=C(0xc36532);accent=C(0x554791);light=C(0x6ae7c9);}
            if(Has("castle")||Has("void")){coat=C(0x463971);accent=C(0x9571e5);light=C(0x52ebff);}
            fungus=Has("spore")||Has("brood");
            flower=Has("spitter")||Has("chomper");
            plant=flower||Has("vine")||Has("seed")||Has("druid");
            jelly=Has("jelly")||Has("weaver");
            fish=!jelly&&(Has("fish")||Has("puffer")||Has("fin")||Has("eel")||Has("bubblerider"));
            wing=Has("_bat")||Has("bird")||Has("gargoyle")||Has("fairy")||Has("forest_elite_hunter");
            spirit=Has("ghost")||Has("spirit");
            crab=Has("crab");
            beast=Has("boar")||Has("beast")||Has("hound")||Has("panther")||Has("fox")||Has("lizard")||Has("charger")||Has("wolf");
            skull=Has("skeleton")||Has("castle_archer");
            hood=Has("mage")||Has("witch")||Has("priest")||Has("shaman")||Has("summon")||Has("archer")||Has("druid")||Has("assassin")||Has("binder")||Has("herder")||Has("apothecary");
            armored=Has("knight")||Has("boss")||Has("centurion")||Has("champion")||Has("guardian")||Has("chain")||Has("guard");
            horns=Has("imp")||Has("rock")||Has("gargoyle")||Has("rootbeast")||Has("lava_");
            hover=wing||spirit||fish||jelly;
            if(crab){coat=C(0xdf5142);accent=C(0xff964e);}
            if(fungus){coat=C(0xf3c28a);accent=Has("swift")?C(0x42b795):Has("brood")?C(0x8848bd):C(0xf45148);}
            if(Has("pumpkin")){coat=C(0xfe8222);accent=C(0x58954d);}
            if(Has("fox")){coat=C(0xf87939);accent=C(0xffe0aa);}
            if(Has("panther")){coat=C(0x246571);accent=C(0x4ff6bb);}
            if(Has("wolf")){coat=C(0x9eaadd);accent=C(0xf0edff);}
            if(Has("eel")){coat=C(0x385199);accent=C(0x94e2ff);}
            if(Has("bubblerider")){coat=C(0x438fbe);accent=C(0x92f1ff);}
            if(Has("puffer")){coat=C(0xffad28);accent=C(0xffdf6a);}
            if(Has("castle_archer"))coat=C(0x28805c);
            var pivot=Node(parent,key+" puppet",Vector3.zero);
            pivot.localScale=Vector3.one*(height/(hover?1.52f:beast?1.21f:1.69f));
            root=Node(pivot,"Balance",V(0,hover?.62f:beast?.41f:.51f,0));rest=root.localPosition;
            head=Node(root,"Look",V(0,beast?.234f:hover?.163f:.481f,beast?.331f:.043f));
            Part(head,key+" face",Face);
            Part(root,key+" body",Body);
            left=Arm(-1);right=Arm(1);
            if(!hover)
            {
                feetL=Foot(-1,false);feetR=Foot(1,false);
                if(beast){rearL=Foot(-1,true);rearR=Foot(1,true);}
            }
        }
        void Face(DollMesh b)
        {
            var skin=skull?Cream:spirit?C(0xd9c6ff):coat;
            var pale=Color.Lerp(skin,Cream,.62f);
            int start=b.Mark;
            b.Oval(Vector3.zero,V(.477f,.427f,.432f),skin,32);
            b.Sculpt(start,p=>{
                float cheeks=Wash(p.y+.117f,.171f);
                float width=1+(beast?.143f:wing?.106f:.073f)*cheeks-.07f*Mathf.Max(0,p.y);
                return V(p.x*width,p.y,p.z*(1+.025f*cheeks));
            });
            b.Tint(start,(p,c)=>{
                float blush=Wash(Mathf.Abs(p.x)-.293f,.117f)*Wash(p.y+.125f,.078f)*Mathf.Clamp01(p.z*4);
                float shadow=Wash(p.y-.23f,.145f)*(fungus||hood||armored||jelly?.45f:.05f)+.19f*Wash(p.y+.418f,.1f);
                return Color.Lerp(Color.Lerp(c,Ink,shadow),C(0xff7b79),blush*.31f);
            });
            if(Has("pumpkin"))for(int i=0;i<8;i++){
                float a=i*Mathf.PI/4;
                b.Oval(V(.316f*Mathf.Sin(a),0,.26f*Mathf.Cos(a)),V(.206f,.41f,.172f),skin);
            }
            if(hood||armored)b.Oval(V(0,-.045f,.197f),V(.414f,.34f,.279f),skull?Cream:Ink,16);
            float z=hood||armored?.47f:.429f;
            for(int s=-1;s<=1;s+=2)
            {
                var eye=V(s*.176f,-.012f,z-.013f);
                var iris=hood||armored?light:Ink;
                int eyeBase=b.Mark;
                b.Oval(eye,V(.091f,.116f,.048f),iris,18,0,s*18);
                b.Tint(eyeBase,(q,c)=>Color.Lerp(c,hood||armored?Cream:accent,.58f*Wash(q.y+.119f,.045f)));
                b.Oval(eye+V(.024f,-.024f,.049f),V(.011f,.013f,.008f),Cream,8);
                b.Oval(eye+V(-.017f,.043f,.042f),V(.026f,.031f,.011f),Color.white,8);
                b.Oval(eye+V(.018f,-.053f,.039f),V(.023f,.013f,.012f),hood||armored?Cream:accent,8);
                if(!fungus&&!spirit&&!jelly)
                {
                    b.Sweep(eye+V(-.097f*s,.071f,.023f),eye+V(.009f*s,.125f,.039f),eye+V(.142f*s,.168f,-.088f),
                        .014f,.056f,0,armored?accent:Ink,.74f);
                    if(!armored&&!hood)
                    {
                        b.Oval(eye+V(0,-.04f,.042f),V(.061f,.056f,.014f),accent,16,0,13*s);
                        b.Oval(eye+V(0,-.012f,.051f),V(.029f,.052f,.009f),Ink,14,0,s*14);
                        b.Oval(eye+V(-.028f,.028f,.056f),V(.016f,.017f,.006f),Cream,10);
                    }
                }
                b.Ramp(eyeBase,.75f);
                if(!armored&&!hood)
                    for(int i=0;i<2;i++)b.Oval(V(s*(.276f+i*.032f),-.139f+i*.012f,.36f-.019f*i),V(.008f,.014f,.008f),C(0xffcdb1),8,17*s,35*s);
                if(beast||Has("bat")||horns)
                {
                    for(int j=0;j<2;j++)
                    {
                        float y=-.081f-j*.099f;
                        b.Sweep(V(.321f*s,y,.064f),V(.477f*s,y-.063f,.129f),V((.571f-j*.052f)*s,y+.046f,.091f),
                            .108f,.092f,0,j==0?skin:Color.Lerp(skin,accent,.21f),.68f,8,12);
                    }
                }
                if(horns&&!armored)
                {
                    b.Sweep(V(s*.314f,.24f,0),V(s*.395f,.273f,.011f),V(s*.441f,.318f,.009f),.148f,.134f,.107f,accent);
                    b.Sweep(V(s*.428f,.294f,0),V(s*.448f,.316f,.005f),V(s*.46f,.337f,0),.117f,.119f,.108f,Gold);
                }
                if(horns||armored)
                    b.Sweep(V(s*.292f,.226f,0),V(s*.589f,.302f,.015f),V(s*.49f,.592f,-.057f),.137f,.119f,0,armored?Gold:Cream);
                if(beast||Has("bat"))
                {
                    b.Sweep(V(s*.226f,.23f,-.05f),V(.454f*s,.478f,-.023f),V(.442f*s,.607f,0),.164f,.122f,0,skin,.56f);
                    b.Oval(V(.355f*s,.377f,.052f),V(.057f,.125f,.033f),C(0xff997c),10,-s*26);
                }
                if(Has("boar")||Has("rootbeast"))
                    b.Sweep(V(s*.15f,-.26f,.297f),V(.254f*s,-.226f,.557f),V(s*.265f,-.056f,.497f),.084f,.088f,0,Cream);
                if(crab)b.Sweep(V(s*.22f,.163f,0),V(s*.31f,.496f,0),V(s*.419f,.526f,0),.058f,.03f,0,light);
            }
            if(beast)
            {
                b.Oval(V(0,-.186f,.368f),V(.19f,.123f,.113f),pale);
                b.Oval(V(0,-.145f,.466f),V(.085f,.062f,.042f),Ink);
            }
            else if(Has("bird")||Has("spitter")||Has("seedgunner")){
                b.Oval(V(0,-.163f,.422f),V(.116f,.082f,.151f),Gold);
                if(!Has("bird"))b.Oval(V(0,-.164f,.553f),V(.069f,.053f,.027f),Ink);
            }
            else if(!hood&&!armored){
                b.Oval(V(0,-.174f,.396f),V(.103f,.053f,.028f),Ink);
                b.Oval(V(0,-.195f,.412f),V(.059f,.022f,.018f),C(0xf56b71),8);
                if(horns||wing||Has("chomper"))for(int s=-1;s<=1;s+=2)
                    b.Sweep(V(s*.069f,-.139f,.43f),V(s*.07f,-.168f,.447f),V(s*.06f,-.207f,.436f),.026f,.015f,0,Cream);
            }
            if(fungus||jelly)
            {
                // A tilted, fluted bell with embedded spots, a rolled rim and gills.
                int capStart=b.Mark;
                b.Turn(Vector3.zero,.96f,jelly?C(0xb898fc):Cream,56,.102f,.243f,.096f,.446f,.097f,.527f,.124f,.604f,.167f,.641f);
                for(int i=0;i<24;i++)
                {
                    float a=i*Mathf.PI/12;
                    var dir=V(Mathf.Sin(a),0,.96f*Mathf.Cos(a));
                    b.Sweep(.414f*dir+V(0,.101f,0),.529f*dir+V(0,.071f,0),.61f*dir+V(0,.146f,0),
                        .01f,.024f,.009f,jelly?light:C(0xe9b580),1,4,6);
                }
                int bell=b.Mark;
                b.Turn(Vector3.zero,.96f,accent,56,.137f,.602f,.154f,.643f,.192f,.662f,.229f,.66f,
                    .292f,.628f,.371f,.575f,.452f,.504f,.529f,.406f,.597f,.282f,.64f,.146f,.659f,0);
                b.Tint(bell,(q,c)=>Color.Lerp(Color.Lerp(c,Ink,.34f*Wash(q.y-.145f,.094f)),Cream,.19f*Wash(q.y-.596f,.135f)));
                for(int i=0;i<11;i++)
                {
                    float a=(i+.27f)*2*Mathf.PI/11;
                    float y=i%2==0?.422f:.332f;
                    float r=i%2==0?.522f:.594f;
                    float w=i%2==0?.101f:.045f;
                    int spot=b.Mark;
                    b.Oval(V(r*Mathf.Sin(a),y,.96f*r*Mathf.Cos(a)),V(w,w,.029f),Cream,16,0,a*57.29578f);
                    b.Sculpt(spot,q=>{
                        float dy=q.y-y,offset=dy*(i%2==0?.91f:.72f)+dy*dy*1.23f;
                        return q-V(Mathf.Sin(a)*offset,0,.96f*Mathf.Cos(a)*offset);
                    });
                    b.Oval(V(.342f*Mathf.Sin(a+.15f),.544f,.328f*Mathf.Cos(a+.15f)),V(.039f,.036f,.037f),Cream,10);
                }
                b.Sculpt(capStart,q=>{
                    float a=Mathf.Atan2(q.x,q.z);
                    float r=1+.016f*Mathf.Sin(7*a)*Wash(q.y-.17f,.139f);
                    return V(r*q.x+.107f*q.y,q.y+.067f*q.x+.031f*Mathf.Sin(7*a+.64f)*Wash(q.y-.15f,.114f),r*q.z);
                });
                if(fungus)
                {
                    b.Sweep(V(.058f,.605f,0),V(.028f,.731f,0),V(.105f,.829f,-.01f),.03f,.02f,.007f,C(0x347752));
                    b.Sweep(V(.057f,.704f,0),V(-.068f,.867f,.053f),V(-.245f,.801f,.032f),.017f,.165f,0,C(0x73bc42),.42f);
                    b.Sweep(V(.057f,.717f,0),V(.139f,.856f,0),V(.248f,.84f,.026f),.013f,.107f,0,C(0xafda42),.46f);
                    b.Sweep(V(.057f,.704f,.02f),V(-.067f,.817f,.085f),V(-.2f,.805f,.058f),.013f,.008f,0,C(0xc6e658));
                }
            }
            else if(plant||flower)
            {
                for(int i=0;i<9;i++){
                    float a=i*Mathf.PI*2/9;
                    b.Oval(V(.447f*Mathf.Sin(a),.422f*Mathf.Cos(a),-.04f),V(.167f,.247f,.111f),flower?(i%2==0?C(0xff7085):C(0xd7426b)):accent,10,-i*40);
                }
            }
            else if(hood)
            {
                b.Turn(Vector3.zero,1,coat,16,.195f,.499f,.261f,.464f,.409f,.331f,.471f,0);
                if(!Has("archer")&&!Has("assassin")){
                    b.Turn(Vector3.zero,.92f,accent,20,.192f,0,.202f,.596f,.247f,.572f,.26f,0);
                    b.Sweep(V(0,.247f,0),V(0,.717f,0),V(.331f,.57f,-.142f),.396f,.155f,0,coat,1,8,16);
                    b.Oval(V(.33f,.58f,-.141f),V(.063f,.065f,.065f),light);
                }
            }
            else if(armored)
            {
                b.Turn(Vector3.zero,1,accent,16,.152f,.493f,.21f,.478f,.37f,.365f,.458f,.179f,.471f,0);
                b.Jewel(V(0,.224f,.447f),.098f,light);
                b.Sweep(V(0,.451f,.07f),V(0,.805f,-.05f),V(0,.451f,-.445f),.091f,.153f,0,Has("boss")?C(0xea4884):coat);
            }
            else if(horns||Has("bomb")||Has("pumpkin"))
                b.Sweep(V(0,.298f,0),V(-.115f,.54f,0),V(.11f,.708f,0),.166f,.131f,0,Has("pumpkin")?accent:light);
            if(Has("bat")||horns||beast)
            {
                for(int i=-1;i<=1;i++)
                    b.Lock(V(.092f*i,.322f,.058f),V(.178f*i+.08f,.544f-.048f*Mathf.Abs(i),.155f),
                        V(.175f*i-.06f,.317f-.048f*Mathf.Abs(i),.327f),.089f,Color.Lerp(skin,accent,.27f),.3f*i);
            }
            if(armored||hood)
            {
                var rim=armored?Gold:Color.Lerp(coat,accent,.62f);
                for(int s=-1;s<=1;s+=2)
                {
                    b.Sweep(V(0,.159f,.475f),V(.276f*s,.203f,.461f),V(.435f*s,.174f,.198f),.021f,.031f,.017f,rim);
                    b.Sweep(V(.367f*s,.155f,.296f),V(.504f*s,-.112f,.227f),V(.259f*s,-.327f,.237f),
                        .05f,.102f,.019f,armored?accent:coat);
                    b.Oval(V(.404f*s,.056f,.283f),V(.028f,.028f,.025f),rim,10);
                }
            }
            if(fish)
            {
                for(int s=-1;s<=1;s+=2)
                {
                    b.Sweep(V(s*.387f,-.098f,.046f),V(s*.61f,-.04f,.066f),V(s*.61f,.116f,-.107f),.074f,.125f,0,accent,.48f);
                    for(int j=0;j<3;j++)b.Oval(V(s*(.49f-.008f*j),-.079f+j*.054f,.106f),
                        V(.014f,.013f+j*.004f,.037f),light,10);
                }
            }
            if(fish||Has("lizard"))
                for(int j=-2;j<=2;j++)b.Oval(V(0,.383f-j*j*.045f,j*.132f),V(.038f,.121f,.074f),accent,8);
            if(Has("elite")&&!armored)b.Jewel(V(0,.261f,.416f),.092f,light);
            if(skull)
            {
                for(int i=-1;i<=1;i++)b.Oval(V(.058f*i,-.222f,z-.02f),V(.026f,.043f,.029f),Cream,8);
                b.Oval(V(0,-.09f,z+.008f),V(.031f,.038f,.014f),Ink,8);
            }
            if(Has("boss"))
            {
                b.Turn(Vector3.zero,1,Gold,16,.297f,.417f,.347f,.39f);
                for(int i=-2;i<=2;i++)
                {
                    var a=V(.138f*i,.315f,.364f-i*i*.032f);
                    b.Sweep(a,a+V(.02f*i,.091f,0),a+V(.03f*i,.254f-.034f*Mathf.Abs(i),0),.079f,.059f,0,Gold);
                }
                b.Jewel(V(0,.371f,.413f),.079f,C(0xff4397));
            }
            if(Has("puffer"))for(int i=0;i<14;i++){
                float a=i*Mathf.PI/7;
                var p=V(Mathf.Cos(a),Mathf.Sin(a),.16f);
                b.Sweep(p*.366f,p*.502f,p*.625f,.102f,.071f,0,Cream);
            }
            if(Has("bubblerider")){
                b.Oval(V(0,.549f,0),V(.254f,.242f,.23f),accent,16);
                for(int s=-1;s<=1;s+=2)b.Oval(V(.086f*s,.554f,.208f),V(.033f,.057f,.021f),Ink,10);
                b.Oval(V(-.108f,.68f,.158f),V(.048f,.039f,.019f),Cream);
                b.Oval(V(.273f,.761f,0),V(.073f,.073f,.072f),accent);
            }
            if(Has("eel"))
                for(int s=-1;s<=1;s+=2)b.Sweep(V(.071f*s,-.136f,.417f),V(.561f*s,-.52f,.538f),V(s*.59f,-.054f,.469f),.029f,.014f,0,light);
            if(Has("fox")||Has("hound"))for(int s=-1;s<=1;s+=2)
                b.Oval(V(s*.174f,-.207f,.308f),V(.177f,.119f,.078f),Cream,12,s*23,26*s);
            if(Has("drum")||Has("javelin")||Has("pirate")||Has("banner")||Has("blade")||Has("scout")||Has("hunter"))
            {
                b.Turn(Vector3.zero,1,accent,16,.169f,.461f,.241f,.424f,.249f,.377f);
                b.Jewel(V(0,.211f,.449f),.081f,light);
                for(int i=0;i<3;i++)b.Oval(V(.192f+i*.068f,.451f,0),V(.057f,.203f-i*.029f,.086f),i==1?Gold:accent,10,-21-i*13);
            }
            if(Has("sniper")||Has("gunner")||Has("crossbow"))
            {
                b.Ring(V(.185f,0,.469f),.129f,.021f,Gold);
                b.Rod(V(.212f,-.12f,.466f),V(.285f,-.267f,.336f),.009f,Gold);
            }
            if(Has("bomb")||Has("pumpkin"))
            {
                b.Sweep(V(0,.38f,0),V(.24f,.668f,0),V(.358f,.613f,0),.04f,.035f,.026f,Hide);
                b.Oval(V(.358f,.613f,0),V(.076f,.075f,.074f),Gold);
            }
            if(Has("swift"))
                for(int s=-1;s<=1;s+=2)b.Sweep(V(.336f*s,.095f,.133f),V(.621f*s,.164f,-.015f),V(.695f*s,.275f,-.189f),.082f,.091f,0,light);
        }

        void Body(DollMesh b)
        {
            if(beast||fish)
            {
                b.Oval(V(0,.015f,-.147f),V(.401f,.342f,.535f),coat,24);
                b.Sweep(V(0,0,-.51f),V(0,.113f,-.942f),V(0,.479f,-.913f),.113f,.18f,0,accent);
                if(fish||Has("lizard"))b.Oval(V(0,.147f,-.787f),V(.072f,.321f,.193f),light,10);
                if(Has("rootbeast")||Has("charger"))for(int i=0;i<3;i++)
                    b.Oval(V(0,.268f,-.182f*i),V(.378f,.163f,.182f),i==1?accent:Hide,10);
            }
            else if(spirit||jelly)
            {
                for(int i=0;i<7;i++){
                    float t=2*Mathf.PI*i/7;
                    var p=V(.223f*Mathf.Sin(t),0,.223f*Mathf.Cos(t));
                    b.Sweep(p,p+V(-.091f,-.273f,0),p+V(.052f,-.45f-(i%3)*.066f,0),.123f,.061f,0,i%2==0?accent:light);
                }
            }
            else
            {
                b.Turn(Vector3.zero,.92f,coat,32,-.259f,0,-.253f,.144f,-.228f,.24f,-.174f,.312f,-.089f,.355f,.015f,.362f,.077f,.35f,.242f,.246f,.268f,0);
                if(fungus||plant)
                    for(int i=-3;i<=3;i++)
                    {
                        float a=i*.513f;
                        var dir=V(Mathf.Sin(a),0,Mathf.Cos(a));
                        b.Sweep(dir*.194f+V(0,.151f,0),dir*.388f+V(0,.087f,0),dir*.393f+V(.022f,-.087f+.039f*(i%2),0),
                            .064f,.145f,0,i%2==0?C(0x429354):C(0x87be41),.57f);
                    }
                if(!armored&&!hood&&!wing)b.Oval(V(0,-.081f,.26f),V(.206f,.145f,.104f),Color.Lerp(coat,Cream,.5f));
                b.Turn(Vector3.zero,.92f,Has("arena")?C(0x484359):accent,16,.057f,.376f,.143f,.369f,.19f,.293f);
                b.Jewel(V(0,.092f,.346f),.079f,Has("arena")?Ink:light);
                if(armored||hood)
                {
                    b.Turn(Vector3.zero,.964f,coat,28,-.231f,.313f,-.199f,.342f,-.114f,.365f,.08f,.369f);
                    b.Turn(Vector3.zero,.978f,accent,28,-.22f,.33f,-.196f,.35f);
                    for(int sign=-1;sign<=1;sign+=2)
                    {
                        b.Sweep(V(.268f*sign,.119f,.223f),V(.14f*sign,-.081f,.389f),V(0,-.213f,.343f),
                            .04f,.028f,.01f,accent,.6f);
                        b.Oval(V(.159f*sign,-.062f,.324f),V(.021f,.021f,.018f),Gold,10);
                    }
                    b.Jewel(V(0,-.032f,.374f),.049f,light);
                }
                if(Has("arena"))for(int i=0;i<3;i++)b.Ring(V(-.145f,-.071f*i,.336f),.044f,.012f,C(0x656280),false,8);
                if(Has("drum"))
                {
                    b.Oval(V(0,-.146f,.404f),V(.319f,.209f,.143f),Hide);
                    b.Oval(V(0,-.145f,.49f),V(.291f,.196f,.088f),Cream);
                    b.Jewel(V(0,-.145f,.578f),.101f,coat);
                }
                if(Has("banner")||Has("herder"))
                {
                    b.Rod(V(-.253f,0,-.234f),V(-.533f,1.143f,-.264f),.029f,Gold);
                    b.Sweep(V(-.521f,.938f,-.251f),V(-.857f,.957f,-.296f),V(-.995f,.799f,-.202f),.182f,.196f,0,accent,.133f);
                }
                if(crab)b.Oval(V(0,.046f,-.316f),V(.426f,.379f,.316f),C(0xf5c69b));
                if(Has("canyon"))b.Sweep(V(-.247f,.121f,0),V(-.539f,.14f,-.409f),V(-.492f,.333f,-.612f),.09f,.101f,0,accent);
            }
        }
        Transform Arm(int s)
        {
            var t=Node(root,"Arm "+s,V(s*.31f,.084f,0));
            Part(t,id+" arm "+s,b=>{
                if(Has("eel")){
                    b.Sweep(Vector3.zero,V(.194f*s,-.055f,0),V(.194f*s,-.307f,-.282f),.089f,.17f,0,accent,.36f);
                }
                else if(Has("bat")||Has("gargoyle")){
                    b.Wing(s,coat,accent);
                }
                else if(wing||fish){
                    for(int i=0;i<3;i++)
                        b.Sweep(Vector3.zero,V(.255f*s,.357f-.164f*i,0),V(((fish?.393f:.56f)-.087f*i)*s,.236f-.19f*i,-.161f),.13f,.169f,0,i%2==0?accent:coat,.4f);
                }
                else if(crab){
                    b.Oval(V(s*.199f,.015f,.153f),V(.187f,.156f,.156f),coat);
                    for(int j=-1;j<=1;j+=2)b.Oval(V(s*(.209f+j*.087f),.144f,.162f),V(.088f,.16f,.127f),accent,10,j*26);
                }
                else if(beast||jelly)b.Oval(V(s*.015f,.01f,-.074f),V(.12f,.115f,.168f),accent);
                else{
                    b.Oval(V(s*.071f,-.106f,.082f),V(.127f,.198f,.145f),coat,12,s*21);
                    b.Oval(V(s*.132f,-.243f,.148f),V(.132f,.137f,.134f),accent);
                    b.Oval(V(s*.045f,-.224f,.218f),V(.069f,.07f,.068f),accent);
                    for(int i=-1;i<=1;i++)
                        b.Oval(V(s*(.137f+.056f*i),-.268f,.236f-.016f*i*i),V(.041f,.06f,.046f),accent,10);
                    if(armored||horns)b.Turn(V(s*.117f,-.142f,.13f),1,Gold,16,-.019f,.139f,.021f,.142f);
                }
            });
            if(!wing&&!beast&&!jelly&&!crab&&!fish)
            {
                string style=Has("archer")||Has("scout")||Has("hunter")?"bow":Has("gunner")||Has("crossbow")||Has("sniper")?"crossbow":
                    hood||Has("ghost")||Has("banner")||Has("fairy")?"staff":Has("assassin")?"dagger":
                    armored||skull||Has("blade")||Has("javelin")?"sword":null;
                if(Has("assassin"))style="dagger";
                if(Has("ghost")||Has("javelin"))style=null;
                if(Has("drum"))Part(t,id+" mallet",b=>{
                    b.Rod(V(0,-.22f,.14f),V(0,.024f,.393f),.024f,Hide);
                    b.Oval(V(0,.024f,.393f),V(.069f,.071f,.071f),Gold);
                });
                if(s>0&&(Has("javelin")||Has("ghost")||Has("chain")||Has("thrower")))
                    Part(t,id+" prop",b=>{
                        if(Has("javelin")){
                            b.Rod(V(.145f,-.558f,.127f),V(.169f,.629f,.166f),.034f,Hide);
                            b.Sweep(V(.169f,.593f,.166f),V(.169f,.751f,.166f),V(.169f,.902f,.166f),.061f,.14f,0,Gold);
                        }else if(Has("ghost")){
                            b.Ring(V(.19f,-.282f,.179f),.089f,.014f,Gold);
                            b.Oval(V(.19f,-.46f,.179f),V(.115f,.151f,.118f),light);
                            for(int i=-1;i<=1;i+=2)b.Oval(V(.19f,-.46f+i*.126f,.178f),V(.137f,.044f,.133f),Gold);
                        }else{
                            b.Rod(V(.107f,-.248f,.101f),V(.362f,.109f,.132f),.026f,Ink);
                            b.Oval(V(.36f,.109f,.15f),V(.202f,.201f,.19f),Hide,10);
                            b.Jewel(V(.36f,.109f,.336f),.087f,light);
                        }
                    });
                if(style!=null && (s>0||style=="dagger"))
                {
                    var hand=Node(t,"Grip",V(s*.134f,-.209f,.169f));
                    hand.localRotation=Quaternion.Euler(style=="staff"||style=="bow"?-82:-32,24*s,0);
                    hand.localScale=Vector3.one*.89f;
                    Part(hand,id+" "+style,b=>DollEquipment.Weapon(b,style,accent,light,Has("elite")?4:1));
                }
                if(s<0&&(armored||skull))Part(t,id+" buckler",b=>{
                    b.Oval(V(-.121f,-.176f,.255f),V(.212f,.222f,.073f),Gold);
                    b.Jewel(V(-.121f,-.176f,.311f),.146f,coat);
                });
            }
            return t;
        }
        Transform Foot(int s,bool back)
        {
            var t=Node(root,"Step",V(s*.181f,-.115f,beast?(back?-.447f:.168f):0));
            Part(t,id+" foot",b=>{
                b.Oval(V(0,-.118f,0),V(.107f,.167f,.119f),coat,10);
                float y=beast?-.194f:-.285f;
                var shoe=plant?accent:fungus?Hide:Color.Lerp(coat,Ink,.64f);
                b.Oval(V(0,y,.046f),V(.153f,.11f,.189f),shoe,18);
                if(beast||horns)
                    for(int i=-1;i<=1;i++)b.Oval(V(.072f*i,y-.026f,.21f-.024f*i*i),V(.036f,.039f,.057f),Cream,10);
                else b.Turn(V(0,y+.089f,0),1,accent,16,-.017f,.137f,.019f,.136f,.04f,.118f);
            });
            return t;
        }
        internal void Pose(float clock,float step,float walk,float wind,float hit,float strike,float dead,bool eating,float twist)
        {
            float hop=Mathf.Abs(Mathf.Sin(step))*walk;
            float breath=Mathf.Sin(clock*3.45f);
            float bounce=hover?.052f*breath:.012f*breath+.062f*hop;
            root.localPosition=rest+V(0,bounce-.087f*wind-.171f*dead,.183f*strike);
            root.localRotation=Quaternion.Euler(-16*wind+27*strike-18*hit+(eating?27+6*breath:0),twist,78*dead);
            head.localRotation=Quaternion.Euler(5*breath+10*hit-7*wind,7*Mathf.Sin(clock*1.63f),5*Mathf.Sin(step)*walk);
            float k=.071f*hop+.016f*breath-.118f*wind+.084f*strike;
            root.localScale=V(1-k*.43f,1+k,1-k*.43f);
            float flap=wing||fish?31*Mathf.Sin(clock*9f):6*breath;
            float stride=Mathf.Sin(step)*31*walk;
            left.localRotation=Quaternion.Euler(-stride-49*wind,0,-flap-18*wind);
            right.localRotation=Quaternion.Euler(stride-91*wind+84*strike,0,flap+26*wind);
            if(feetL){feetL.localRotation=Quaternion.Euler(stride,0,0);feetR.localRotation=Quaternion.Euler(-stride,0,0);}
            if(rearL){rearL.localRotation=feetR.localRotation;rearR.localRotation=feetL.localRotation;}
        }
    }
}
