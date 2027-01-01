using System.Collections.Generic;
using UnityEngine;
using static SpellDuel.DollMesh;

namespace SpellDuel
{
    // Legacy component name keeps dungeon and escort references stable.
    public sealed class SpriteNpcView : MonoBehaviour
    {
        struct Palette
        {
            internal Color hair,coat,trim;
            internal string accessory;
            internal Palette(int hair,int coat,int trim,string accessory="")
            {
                this.hair=C(hair);this.coat=C(coat);this.trim=C(trim);this.accessory=accessory;
            }
        }
        static readonly Dictionary<string,Palette> people=new Dictionary<string,Palette>
        {
            {"erin",new Palette(0xdcd7f0,0x593988,0xe4b358,"staff")},
            {"xiaotie",new Palette(0x763924,0x95492e,0xde3430,"goggles")},
            {"laoyan",new Palette(0xe4ddd4,0xac302b,0xfcc056,"elder")},
            {"cui",new Palette(0xf5efce,0x6c9843,0xd9b657,"elf")},
            {"feng",new Palette(0x994b30,0x395b39,0xd69945,"bow")},
            {"haido",new Palette(0x212439,0x244d89,0xedb949,"sailor")},
            {"lingyin",new Palette(0x633731,0x76395a,0xf0c690,"book")},
            {"ark",new Palette(0x503234,0x54283a,0xd69b41,"key")},
            {"xiaomai",new Palette(0x955d36,0x558158,0xc59651,"goggles")},
            {"oldsmith_shade",new Palette(0xbdf4ff,0x327ab7,0x70ddff,"elder")},
            {"gearmerchant",new Palette(0xd78b37,0x5e3a54,0xf9b842,"automaton")},
            {"foreman",new Palette(0x574547,0x9c5836,0xe1b770,"smith")},
            {"ayan",new Palette(0x633821,0x486083,0xe3964c,"lamp")},
            {"bellsmith",new Palette(0x473039,0x433241,0xc08047,"hood")},
            {"jungle_elder",new Palette(0xede3ca,0x628651,0xeac571,"elder")},
            {"jungle_hunter",new Palette(0x75452e,0x88603f,0xcba045,"bow")},
            {"jungle_explorer",new Palette(0x754630,0x716344,0xd3a349,"book")},
            {"jungle_outpost",new Palette(0xded6e6,0x385c48,0xeac368,"spear")},
            {"jungle_herbalist",new Palette(0xa46844,0x7d9952,0xffce75,"flowers")},
            {"jungle_guardian",new Palette(0x473237,0x365c34,0xdba843,"guard")},
            {"jungle_spirit",new Palette(0xbbdf91,0x68be80,0xffe89d,"elf")},
            {"traveler",new Palette(0x7a4731,0xbb7138,0xffca68,"hood")}
        };
        public float MoveSpeed;
        public static System.Func<bool> ThirdPersonOn;
        public const float TpScale=.62f;   // 跟著主角的大小（主角 0.49 → 0.76）
        public static bool HasArt(string id)=>id!=null&&people.ContainsKey(id);
        public static string KeyFor(string npcId, string name)
        {
            string k = Story2D.IdOf(name);
            if (k == null && npcId != null)
            {
                switch (npcId)
                {
                    case "elder": k = "jungle_elder"; break;
                    case "hunter": k = "jungle_hunter"; break;
                    case "lost": k = "jungle_explorer"; break;
                    case "outpost": k = "jungle_outpost"; break;
                    case "herbalist": k = "jungle_herbalist"; break;
                    case "guardian": k = "jungle_guardian"; break;
                    case "spirit": k = "jungle_spirit"; break;
                    case "ev_walker": k = "traveler"; break;
                }
            }
            return k != null && HasArt(k) ? k : null;
        }


        Transform figure,face,eyes,armL,armR,legL,legR;
        DollLight lighting;
        float born,gestureAt=-50,nextGesture,hitAt=-50,deadAt=-1,step;
        bool hovering;
        public static SpriteNpcView Create(string id,Transform parent=null)
        {
            if(!HasArt(id))id="traveler";
            var t=Node(parent,"Resident "+id,Vector3.zero);
            var v=t.gameObject.AddComponent<SpriteNpcView>();
            v.Build(id,people[id]);
            BlobShadow.Attach(t,.3f,.24f);
            return v;
        }
        void Build(string id,Palette p)
        {
            born=Time.time;nextGesture=born+Random.Range(3f,9f);
            hovering=id=="jungle_spirit";
            bool old=p.accessory=="elder",child=id=="xiaomai"||id=="xiaotie";
            bool hood=p.accessory=="hood"||id=="erin",hat=hood||id=="haido";
            var skin=id=="oldsmith_shade"?C(0x91d4ff):id=="gearmerchant"?C(0xffad44):DollPeople.Peach;
            figure=Node(transform,"Figure",Vector3.zero);
            figure.localScale=V(.633f,.913f,.699f)*(child?.76f:1f);
            face=Node(figure,"Head",V(0,child?1.623f:1.596f,0));
            face.localScale=V(.598f,.485f,.549f)*(child?1.22f:1f);
            Part(figure,id+" neckline",b=>b.Turn(V(0,1.329f,0),.91f,skin,16,-.067f,.12f,.14f,.118f));
            Part(face,id+" head",b=>{
                DollPeople.Face(b,p.hair,skin,old||id=="foreman");
                if(p.accessory!="automaton")DollPeople.Hair(b,p.hair,hat,p.accessory=="elf"||id=="erin"||id=="jungle_guardian");
                if(hat)DollEquipment.Hat(b,hood?"hood":"cap",hood?p.coat:Cream,p.trim,0);
                if(old)b.Oval(V(0,.594f,-.097f),V(.181f,.187f,.181f),p.hair);
                for(int s=-1;s<=1;s+=2)
                {
                    if(p.accessory=="elf"||p.accessory=="flowers"){
                        if(p.accessory=="elf")b.Sweep(V(.389f*s,-.066f,0),V(.597f*s,.013f,0),V(.694f*s,.141f,0),.095f,.083f,0,skin);
                        for(int j=0;j<5;j++)b.Oval(V(.369f*s+.076f*Mathf.Cos(j*1.257f),.278f+.079f*Mathf.Sin(j*1.257f),.398f),V(.043f,.047f,.044f),Cream,8);
                        b.Jewel(V(.369f*s,.278f,.433f),.061f,p.trim);
                    }
                    if(p.accessory=="goggles"){
                        b.Oval(V(.152f*s,.314f,.501f),V(.149f,.127f,.06f),Hide);
                        b.Oval(V(.152f*s,.314f,.538f),V(.116f,.097f,.041f),C(0x64c5da));
                    }
                }
                if(p.accessory=="automaton"){
                    b.Ring(V(0,.081f,-.193f),.59f,.049f,Gold);
                    for(int i=0;i<12;i++)b.Oval(V(.663f*Mathf.Cos(i*.5236f),.081f+.663f*Mathf.Sin(i*.5236f),-.193f),V(.079f,.082f,.085f),Gold,8);
                }
            });
            eyes=Node(face,"Blink",V(0,-.073f,0));
            Part(eyes,id+" eyes",b=>DollPeople.Eyes(b,p.trim));
            var torso=Node(figure,"Torso",V(0,.77f,0));
            Part(torso,id+" tunic",b=>DollPeople.Coat(b,id,p.coat,Hide,p.trim,old||hovering||id=="cui"||id=="erin"));
            for(int s=-1;s<=1;s+=2)
            {
                var arm=Node(torso,"Arm",V(s*.266f,.417f,0));
                var leg=Node(figure,"Leg",V(s*.137f,.789f,0));
                if(s<0){armL=arm;legL=leg;}else{armR=arm;legR=leg;}
                Part(arm,id+" cuff",b=>{
                    b.Oval(V(0,-.189f,0),V(.137f,.293f,.136f),p.coat);
                    b.Oval(V(0,-.42f,0),V(.109f,.072f,.119f),p.trim);
                    b.Oval(V(0,-.487f,0),V(.096f,.104f,.107f),skin);
                });
                Part(leg,id+" trousers",b=>b.Oval(V(0,-.247f,0),V(.123f,.29f,.113f),p.coat));
                Part(Node(leg,"Ankle",V(0,-.358f,0)),id+" shoe",b=>DollPeople.Boot(b,Hide,p.trim));
            }
            if(p.accessory=="bow"||p.accessory=="staff"||p.accessory=="book"||p.accessory=="elder"||p.accessory=="spear"||p.accessory=="lamp"||p.accessory=="smith"||p.accessory=="key")
            {
                var grip=Node(armR,"Hand",V(0,-.48f,.025f));
                grip.localRotation=Quaternion.Euler(-49,34,0);
                Part(grip,id+" tool",b=>{
                    if(p.accessory=="elder"||p.accessory=="spear"||p.accessory=="smith"){
                        b.Rod(V(0,0,-.55f),V(0,0,.77f),.036f,Hide);
                        b.Oval(V(0,0,.76f),p.accessory=="smith"?V(.17f,.088f,.095f):V(.07f,.07f,.143f),p.trim);
                    }
                    else if(p.accessory=="lamp"||p.accessory=="key"){
                        b.Ring(V(0,0,.107f),.066f,.018f,Gold,true);
                        b.Oval(V(0,0,.213f),V(.097f,.087f,.123f),p.trim);
                    }
                    else DollEquipment.Weapon(b,p.accessory,Hide,p.trim,1);
                });
            }
            lighting=new DollLight(figure);
        }
        public void SetPose(Vector3 feet,Vector3 forward)
        {
            transform.position=feet;forward.y=0;
            if(forward.sqrMagnitude>1e-6f)transform.rotation=Quaternion.LookRotation(forward.normalized,Vector3.up);
        }
        public void PlayHit(){hitAt=Time.time;}
        public void SetDead(bool d){if(!d)deadAt=-1;else if(deadAt<0)deadAt=Time.time;}
        public void Gesture(){gestureAt=Time.time;nextGesture=Time.time+Random.Range(6f,12f);}
        void LateUpdate()
        {
            float now=Time.time,t=now-born,walk=Mathf.Clamp01(MoveSpeed*1.4f);
            if(now>=nextGesture&&walk<.1f&&deadAt<0)Gesture();
            float wave=Mathf.Sin(Mathf.PI*Mathf.Clamp01((now-gestureAt)/1.13f))*(1-walk);
            float dead=deadAt<0?0:Mathf.Clamp01((now-deadAt)/.8f);
            float size=ThirdPersonOn!=null&&ThirdPersonOn()?TpScale:1;
            transform.localScale=Vector3.one*Mathf.Max(.0001f,size*(1-dead)*Mathf.SmoothStep(.16f,1,t/.34f));
            step+=Time.deltaTime*Mathf.Clamp(MoveSpeed*8,5,14)*walk;
            float stride=29*Mathf.Sin(step)*walk;
            figure.localPosition=Vector3.up*(hovering?.123f+.047f*Mathf.Sin(t*2.6f):.052f*Mathf.Abs(stride)/29);
            face.localRotation=Quaternion.Euler(Mathf.Sin(2*t)*3,7*Mathf.Sin(t),wave*8);
            eyes.localScale=V(1,Mathf.Clamp(Mathf.Abs(t%4-3)*14,.08f,1),1);
            armL.localRotation=Quaternion.Euler(stride-13,0,-15-wave*(103+18*Mathf.Sin(now*18)));
            armR.localRotation=Quaternion.Euler(-stride-34,0,17);
            legL.localRotation=Quaternion.Euler(-stride,0,0);legR.localRotation=Quaternion.Euler(stride,0,0);
            lighting.Paint(transform,Mathf.Clamp01(1-(now-hitAt)/.2f),0,default,false);
        }
    }
}
