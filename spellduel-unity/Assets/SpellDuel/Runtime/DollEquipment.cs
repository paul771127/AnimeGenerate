using UnityEngine;
using static SpellDuel.DollMesh;

namespace SpellDuel
{
    internal static class DollEquipment
    {
        internal static void Hat(DollMesh b,string style,Color main,Color trim,int tier)
        {
            bool band=style=="band",cap=style=="cap",hood=style=="hood";
            if(!band)
            {
                int shell=b.Mark;
                b.Turn(Vector3.zero,.99f,main,36,.21f,.546f,.266f,.558f,.324f,.549f,.399f,.524f,.46f,.482f,.51f,.423f,.55f,.353f,.589f,.29f,.623f,.22f,.647f,.112f,.656f,0);
                b.Tint(shell,(q,c)=>Color.Lerp(c,Ink,.31f*Wash(q.y-.25f,.086f)+.11f*Wash(q.y-.604f,.061f)));
                b.Turn(Vector3.zero,1,Color.Lerp(main,Ink,.39f),36,.253f,.564f,.314f,.557f);
                b.Turn(Vector3.zero,1,trim,36,.304f,.561f,.321f,.556f);
                for(int j=-4;j<=4;j++)
                {
                    float a=j*.333f;
                    b.Oval(V(.563f*Mathf.Sin(a),.279f,.563f*Mathf.Cos(a)),V(.013f,.013f,.013f),Gold,8);
                }
                if(!hood&&style!="bonsai"&&style!="mitre")
                {
                    for(int j=0;j<6;j++)
                    {
                        float a=j*Mathf.PI/3+.524f;
                        var dir=V(Mathf.Sin(a),0,.99f*Mathf.Cos(a));
                        b.Sweep(.551f*dir+V(0,.322f,0),.426f*dir+V(0,.624f,0),V(0,.659f,0),.016f,.015f,.009f,Color.Lerp(main,trim,.41f),1,12);
                    }
                }
                if(cap)
                {
                    b.Oval(V(0,.242f,.372f),V(.489f,.043f,.342f),main,20);
                    b.Oval(V(0,.644f,0),V(.082f,.053f,.082f),trim);
                }
                else if(hood)
                {
                    b.Oval(V(0,.112f,-.203f),V(.56f,.532f,.439f),main,18);
                    b.Sweep(V(0,.442f,-.181f),V(0,.942f,-.286f),V(.31f,.735f,-.438f),.323f,.152f,0,main,1,9,16);
                    b.Oval(V(.309f,.734f,-.439f),V(.072f,.083f,.074f),trim);
                }
                else if(style=="mitre")
                {
                    b.Turn(Vector3.zero,.68f,Cream,16,.35f,.521f,.6f,.397f,.91f,0);
                    b.Sweep(V(0,.243f,.563f),V(0,.55f,.418f),V(0,.903f,0),.05f,.062f,.012f,Gold);
                }
                else if(style=="bonsai")
                {
                    b.Turn(Vector3.zero,1,Hide,14,.51f,.295f,.686f,.379f,.71f,0);
                    b.Sweep(V(0,.67f,0),V(-.271f,.86f,0),V(.156f,.979f,0),.077f,.07f,.018f,Hide);
                    for(int i=-1;i<=1;i++)b.Oval(V(i*.165f,.99f-i*i*.08f,0),V(.185f,.115f,.198f),trim);
                }
                else
                {
                    for(int s=-1;s<=1;s+=2)
                    {
                        b.Oval(V(.498f*s,.074f,0),V(.119f,.198f,.205f),main);
                        b.Oval(V(.572f*s,.114f,.047f),V(.056f,.137f,.156f),trim);
                        b.Oval(V(.595f*s,.114f,.047f),V(.046f,.108f,.123f),main);
                        b.Oval(V(.631f*s,.114f,.047f),V(.025f,.044f,.044f),Gold);
                        b.Sweep(V(.16f*s,.303f,.49f),V(.259f*s,.449f,.415f),V(.226f*s,.548f,.271f),.026f,.039f,0,trim,.68f);
                        b.Sweep(V(s*.388f,.342f,0),V(s*.685f,.443f,0),V(s*.657f,.609f+tier*.04f,-.09f),.11f,.091f,0,trim);
                    }
                }
            }
            b.Turn(Vector3.zero,1,trim,24,.201f,.556f,.231f,.568f,.252f,.556f);
            if(band)b.Turn(Vector3.zero,1,main,24,.25f,.555f,.292f,.55f);
            b.Jewel(V(0,cap?.331f:.245f,.566f),.081f+.009f*tier,band?main:Color.Lerp(main,trim,.26f));
            if(tier>=3)for(int s=-1;s<=1;s+=2)
                b.Sweep(V(s*.062f,.26f,.56f),V(s*.221f,.304f,.55f),V(s*.296f,.405f,.484f),.026f,.046f,0,Gold);
        }
        internal static void Weapon(DollMesh b,string style,Color main,Color trim,int tier)
        {
            bool great=style=="great",knife=style=="dagger"||style=="knife";
            float k=1+.065f*tier;
            if(style=="bow"||style=="crossbow")
            {
                bool cross=style=="crossbow";
                for(int s=-1;s<=1;s+=2)
                {
                    var end=cross?V(.404f*s,.073f,.35f):V(0,.16f,.57f*s);
                    var m=cross?V(.26f*s,-.065f,.41f):V(0,-.115f,.36f*s);
                    var p=cross?V(0,0,.39f):Vector3.zero;
                    b.Sweep(p,m,end,.032f,.062f*k,.008f,main,1,10,9);
                    b.Sweep(p+V(0,-.032f,0),m+V(0,-.064f,0),end,.017f,.019f,0,trim);
                    if(cross)b.Rod(end,V(0,.08f,.04f),.005f,Cream);
                    b.Oval(end,V(.024f,.024f,.024f),trim,8);
                }
                if(cross)
                {
                    b.Oval(V(0,0,.159f),V(.059f,.065f,.369f),Hide);
                    b.Rod(V(0,.069f,.04f),V(0,.069f,.55f),.017f,Gold);
                }
                else b.Rod(V(0,0,-.114f),V(0,0,.114f),.046f,Hide);
                return;
            }
            if(style=="book"||style=="scripture")
            {
                for(int i=-1;i<=1;i++)
                {
                    var p=V(0,i*.063f,.156f);
                    b.Oval(p,V(.156f,.033f,.206f),i==0?Cream:main,12);
                    if(i==0)for(int j=-2;j<=2;j++)b.Rod(V(-.13f,j*.015f,.028f),V(-.13f,j*.015f,.283f),.01f,Cream);
                }
                for(int s=-1;s<=1;s+=2)
                    b.Rod(V(-.12f,.084f,.16f+s*.109f),V(.12f,.084f,.16f+s*.109f),.012f,Gold);
                b.Oval(V(0,.1f,.156f),V(.062f,.025f,.071f),trim,8);
                if(style=="scripture"){b.Rod(V(0,.122f,.049f),V(0,.122f,.258f),.014f,Gold);b.Rod(V(-.071f,.122f,.18f),V(.071f,.122f,.18f),.014f,Gold);}
                return;
            }
            if(style=="staff"||style=="sun")
            {
                b.Rod(V(0,0,-.32f),V(0,0,.742f),.033f,main);
                for(int i=0;i<4;i++)b.Oval(V(0,0,-.31f+.33f*i),V(.051f,.051f,.047f),trim,10);
                var center=V(0,0,.862f);
                b.Ring(center,.136f*k,.022f,Gold,true);
                b.Oval(center,V(.099f,.099f,.11f),trim,18);
                b.Oval(center+V(-.033f,.083f,.039f),V(.021f,.014f,.025f),Cream,10);
                for(int sign=-1;sign<=1;sign+=2)
                {
                    b.Sweep(V(0,0,.47f),V(.019f*sign,.03f,.642f),V(.153f*sign,0,.769f),.014f,.039f,0,Gold);
                    b.Oval(center+V(.148f*sign,0,0),V(.026f,.036f,.042f),Cream,12);
                }
                for(int i=0;i<8;i++)
                {
                    float a=Mathf.PI*i/4;
                    var d=V(Mathf.Cos(a),0,Mathf.Sin(a));
                    if(style=="sun")b.Sweep(center+d*.108f,center+d*.18f,center+d*(i%2==0?.255f:.19f)*k,.024f,.044f,0,Gold);
                }
                if(style!="sun")for(int s=-1;s<=1;s+=2)
                    b.Sweep(V(0,0,.614f),V(.257f*s,0,.745f),V(.19f*s,0,1.119f),.045f,.051f,0,main);
                return;
            }
            if(style=="eel")
            {
                b.Sweep(V(0,0,-.15f),V(.58f,0,.64f),V(-.22f,.02f,1.12f),.026f,.048f,.065f,main,1,16);
                b.Oval(V(-.22f,.02f,1.12f),V(.09f,.089f,.098f),trim);
                for(int s=-1;s<=1;s+=2)b.Oval(V(-.257f,.035f+s*.065f,1.146f),V(.026f,.027f,.024f),Ink);
                return;
            }
            float length=knife?(style=="knife"?.49f:.394f):great?.998f:style=="short"?.615f:.84f;
            float w=(great?.119f:knife?.057f:.074f)*k;
            b.Rod(V(0,0,-.161f),V(0,0,.12f),.036f,Hide);
            b.Oval(V(0,0,-.165f),V(.053f,.054f,.06f),trim,10);
            for(int s=-1;s<=1;s+=2)
            {
                b.Sweep(V(0,0,.102f),V(w*1.71f*s,0,.087f),V(2.15f*w*s,0,.195f),.044f,.049f,.005f,Gold);
                b.Sweep(V(.02f*s,0,.115f),V(s*w,.002f,.51f*length),V(0,0,length),w*.68f,w*.63f,0,
                    s==1?Color.Lerp(main,Color.white,.51f):main,.43f,7,8);
            }
            b.Sweep(V(0,.022f,.12f),V(0,.03f,.38f*length),V(0,0,.96f*length),.013f,.021f,0,trim);
            b.Oval(V(0,0,.123f),V(.087f,.074f,.085f),Gold,14);
            b.Oval(V(0,.016f,.129f),V(.059f,.073f,.063f),trim,14);
            for(int j=-1;j<=1;j+=2)
            {
                b.Sweep(V(0,0,.113f),V(w*1.41f*j,.016f,.137f),V(w*1.14f*j,0,.263f),.021f,.036f,0,Gold);
                b.Oval(V(w*1.91f*j,.002f,.151f),V(.024f,.029f,.032f),trim,10);
            }
        }
    }
}
