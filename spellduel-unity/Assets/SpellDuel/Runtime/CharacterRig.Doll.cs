using UnityEngine;
using static SpellDuel.DollMesh;

namespace SpellDuel
{
    public partial class CharacterRig
    {
        Transform dollEyes, grip, secondGrip;
        GameObject hairTop, hairUnder, defaultHat, defaultWeapon, secondWeapon;
        string normalStyle;
        float jumpPose;
        public bool Airborne { get; set; }

        void BuildDoll()
        {
            string id=advancedId??classId;
            var outfit=PlayerClassArt.Design(id);
            var fabric=id=="swordsman"?C(0x29438f):id=="mage"?C(0x54318b):outfit.Main;
            var edging=Color.Lerp(outfit.Accent,DollMesh.Gold,.36f);
            var dark=outfit.Sub;
            bool armored=id=="swordsman"||id=="paladin"||id=="marksman";
            bool robe=outfit.AnimationHem>.15f;
            var plate=id=="paladin"?DollMesh.Cream:C(0xd8d9ec);
            body.localScale=V(.612f,.908f,.683f);
            head.localScale=V(.557f,.466f,.539f);
            neck.localPosition=V(0,.565f,0);
            head.localPosition=V(0,.266f,.019f);
            DollMesh.Part(neck,"Neckline",b=>b.Turn(Vector3.zero,.91f,DollPeople.Peach,20,-.098f,.115f,.06f,.096f,.193f,.121f));
            head.localRotation=Quaternion.Euler(1,0,-2);
            DollMesh.Part(head,"Hero face",b=>DollPeople.Face(b,DollPeople.Chestnut,DollPeople.Peach));
            dollEyes=Node(head,"Blink",V(0,-.073f,0));
            DollMesh.Part(dollEyes,"Amber eyes",b=>DollPeople.Eyes(b,C(0xd67a2c)));
            hairTop=DollMesh.Part(head,"Chestnut tufts",b=>DollPeople.Hair(b,DollPeople.Chestnut,false,false));
            hairUnder=DollMesh.Part(head,"Chestnut fringe",b=>DollPeople.Hair(b,DollPeople.Chestnut,true,false));
            hairUnder.SetActive(false);
            if(id=="bishop")
            {
                defaultHat=DollMesh.Part(head,"Bishop mitre",b=>DollEquipment.Hat(b,"mitre",dark,edging,2));
                hairTop.SetActive(false);hairUnder.SetActive(true);
            }

            DollMesh.Part(spine,id+" coat",b=>DollPeople.Coat(b,id,fabric,dark,edging,robe));
            cape=Pivot("Cape",spine,V(0,.495f,-.16f));
            DollMesh.Part(cape,id+" mantle",b=>{
                float length=robe?1.03f:id=="assassin"||id=="ninja"?.44f:.736f;
                Color cloth=id=="assassin"?C(0xa61c3f):id=="paladin"||id=="priest"?dark:fabric;
                int clothStart=b.Mark;
                b.Turn(V(0,0,-.067f),.248f,cloth,56,-length,0,-length,.394f,-length+.097f,.363f,-.24f,.284f,0,.255f,.046f,0);
                b.Tint(clothStart,(p,c)=>Color.Lerp(c,Ink,.2f+.16f*Mathf.Cos(32*p.x)+.12f*Wash(p.y,.142f)));
                b.Turn(V(0,0,-.067f),.256f,edging,56,-length+.021f,.392f,-length+.046f,.382f);
                b.Turn(V(0,0,-.067f),.258f,edging,56,-length+.065f,.376f,-length+.073f,.374f);
                b.Sculpt(clothStart,p=>{
                    float t=Mathf.Clamp01(-p.y/length);
                    return V(p.x,p.y-.024f*t*t*(1+Mathf.Cos(28*p.x)),
                        p.z-.142f*t*t+.034f*t*Mathf.Sin(32*p.x+.43f*t));
                });
                for(int s=-1;s<=1;s+=2)
                {
                    b.Sweep(V(.19f*s,-.054f,-.126f),V(.097f*s,-.224f,-.185f),V(0,-.273f,-.207f),.012f,.016f,.008f,edging);
                    b.Sweep(V(0,-.253f,-.192f),V(.034f*s,-.172f,-.187f),V(.131f*s,-.133f,-.176f),.013f,.036f,0,edging,.38f);
                }
                b.Oval(V(0,-.262f,-.196f),V(.042f,.062f,.023f),edging,12);
            });
            foreach(int s in new[]{-1,1})
            {
                var shoulder=s<0?shL:shR;var elbow=s<0?elL:elR;
                shoulder.localPosition=V(.265f*s,.435f,0);
                DollMesh.Part(shoulder,id+" sleeve",b=>{
                    b.Oval(V(0,-.13f,0),V(.119f,.196f,.12f),dark);
                    b.Turn(Vector3.zero,1,armored?plate:fabric,14,-.166f,.141f,-.06f,.156f,.035f,.128f,.095f,.065f,.107f,0);
                    b.Turn(Vector3.zero,1,edging,14,-.174f,.143f,-.149f,.149f);
                    if(armored)
                    {
                        b.Turn(Vector3.zero,1,edging,24,-.081f,.158f,-.062f,.169f,-.049f,.163f);
                        b.Turn(Vector3.zero,1,plate,24,-.056f,.165f,-.021f,.164f,.039f,.137f,.093f,.081f,.113f,0);
                        b.Jewel(V(0,-.025f,.158f),.036f,dark);
                    }
                    else b.Turn(Vector3.zero,1,dark,20,-.137f,.149f,-.117f,.154f);
                    for(int j=-1;j<=1;j+=2)b.Oval(V(.11f*j,-.113f,.103f),V(.014f,.014f,.012f),edging,10);
                });
                DollMesh.Part(elbow,id+" bracer",b=>{
                    b.Oval(V(0,-.112f,0),V(.101f,.165f,.102f),armored?plate:fabric);
                    b.Turn(Vector3.zero,1,dark,16,-.205f,.117f,-.131f,.114f,-.099f,.103f);
                    b.Turn(Vector3.zero,1,edging,12,-.219f,.11f,-.179f,.119f);
                    b.Turn(Vector3.zero,1,edging,12,-.145f,.116f,-.133f,.117f);
                });
                DollMesh.Part(s<0?handL:handR,"Glove "+s,b=>{
                    b.Oval(V(0,-.036f,0),V(.091f,.095f,.091f),Hide);
                    for(int finger=0;finger<4;finger++)
                    {
                        float z=.058f-.039f*finger;
                        var leather=Color.Lerp(Hide,Ink,.16f*finger);
                        b.Sweep(V(.036f*s,-.047f,z),V(.085f*s,-.138f,z),V(-.037f*s,-.118f,z),
                            .031f,.041f,.023f,leather,.82f,6,8);
                    }
                    b.Oval(V(-s*.083f,-.026f,.034f),V(.054f,.083f,.054f),Hide,10);
                });
                DollMesh.Part(s<0?hipL:hipR,id+" breeches",b=>b.Oval(V(0,-.191f,0),V(.127f,.286f,.138f),dark));
                var shoe=DollMesh.Part(s<0?knL:knR,id+" boots",b=>DollPeople.Boot(b,armored?plate:Hide,edging));
                leftSole=rightSole=shoe.GetComponent<MeshFilter>().sharedMesh.vertices;
            }
            if(id=="marksman")
                DollMesh.Part(head,"Monocle",b=>{
                    b.Ring(V(-.176f,-.069f,.436f),.131f,.012f,DollMesh.Gold);
                    b.Sweep(V(-.303f,-.061f,.434f),V(-.472f,-.203f,.293f),V(-.453f,-.083f,.057f),.007f,.007f,.007f,edging);
                });
            if(id=="ninja"||id=="assassin"||id=="shadowdancer"||id=="berserker")
            {
                scarfTail=Pivot("Ribbon",spine,V(.13f,id=="berserker"?.109f:.475f,-.202f));
                DollMesh.Part(scarfTail,id+" split sash",b=>{
                    var color=id=="ninja"?C(0x386cde):id=="shadowdancer"?C(0xd13c9d):C(0xe1324e);
                    for(int i=0;i<2;i++)
                        b.Sweep(Vector3.zero,V(.39f,-.143f,-.343f),V(.5f+.25f*i,-.525f+i*.236f,-.486f),.066f,.124f,0,color,.223f);
                });
            }
            if(id=="ranger"||id=="summoner")
            {
                bool bird=id=="ranger";
                var companion=Pivot("Companion",spine,V(.498f,.557f,-.057f));
                DollMesh.Part(companion,id+" familiar",b=>{
                    Color c=bird?C(0xa35a30):C(0xff8431);
                    b.Oval(Vector3.zero,V(.13f,.151f,.128f),c);
                    b.Oval(V(0,.144f,.022f),V(.166f,.137f,.15f),bird?DollMesh.Cream:c);
                    for(int s=-1;s<=1;s+=2){
                        b.Oval(V(.065f*s,.161f,.155f),V(.022f,.037f,.017f),Ink,8);
                        b.Oval(V(.121f*s,0,0),V(.059f,.107f,.123f),bird?Hide:DollMesh.Gold);
                    }
                    b.Oval(V(0,.108f,.162f),V(.042f,.024f,.069f),DollMesh.Gold,8);
                    if(!bird)b.Sweep(V(0,.243f,0),V(-.07f,.377f,0),V(.071f,.411f,0),.102f,.075f,0,DollMesh.Gold);
                });
            }
            if(id=="paladin")
            {
                shield=Pivot("Shield",elL,V(-.15f,-.15f,0));
                shieldIdlePos=shield.localPosition; shieldIdleRot=shield.localRotation=Quaternion.Euler(0,0,90);
                DollMesh.Part(shield,"Sun shield",b=>{
                    b.Oval(Vector3.zero,V(.296f,.057f,.392f),edging,16);
                    b.Oval(V(0,.041f,0),V(.254f,.046f,.346f),dark,16);
                    b.Rod(V(0,.093f,-.243f),V(0,.093f,.236f),.032f,DollMesh.Cream);
                    b.Rod(V(-.155f,.095f,.055f),V(.155f,.095f,.055f),.031f,DollMesh.Cream);
                });
            }
            if(id=="archmage"||id=="bishop")
            {
                floatingBook=Pivot("Grimoire",spine,V(-.41f,.31f,.05f));
                DollMesh.Part(floatingBook,id+" tome",b=>DollEquipment.Weapon(b,"book",fabric,edging,1));
            }
            normalStyle=classId=="archer"?"bow":classId=="mage"?"staff":classId=="priest"?"sun":
                classId=="assassin"?"dagger":classId=="novice"?"short":"sword";
            string pivot=normalStyle=="bow"?"Bow":normalStyle=="dagger"?"Dagger":classId=="mage"||classId=="priest"?"Staff":"Sword";
            grip=Pivot(pivot,classId=="archer"?handL:handR,V(0,-.04f,0));
            if(classId=="swordsman"||classId=="novice")grip.localRotation=Quaternion.Euler(0,29,0);
            if(classId=="priest"||classId=="mage")grip.localRotation=Quaternion.Euler(0,17,0);
            if(classId=="assassin")grip.localRotation=Quaternion.Euler(9,68,0);
            Color gem=id=="summoner"?C(0xff6527):classId=="mage"?C(0xcc7cff):id=="berserker"||classId=="assassin"?C(0xff426b):classId=="priest"?DollMesh.Gold:C(0x45ccff);
            Color blade=normalStyle=="bow"?Hide:normalStyle=="staff"?fabric:normalStyle=="sun"?edging:plate;
            defaultWeapon=DollMesh.Part(grip,id+" signature",b=>DollEquipment.Weapon(b,normalStyle,blade,gem,2));
            if(classId=="assassin")
            {
                secondGrip=Pivot("Dagger",handL,V(0,-.04f,0));
                secondGrip.localRotation=Quaternion.Euler(9,-68,0);
                secondWeapon=DollMesh.Part(secondGrip,id+" signature",b=>DollEquipment.Weapon(b,normalStyle,blade,gem,2));
            }
            heldHandL=classId=="archer"||classId=="assassin";
            heldHandR=classId!="archer";
            idlePresentation=HumanPersonality.Stance(id,false);
            battlePresentation=HumanPersonality.Stance(id,true);
            SetupPlayerPoses();
        }

        void DollMotion(float dt,float hurt,float down)
        {
            float blink=Mathf.Clamp01((Mathf.Abs(clock%3.78f-2.4f)-.022f)*16);
            float open=Mathf.Min(blink,1-Mathf.Max(down,hurt));
            dollEyes.localScale=V(1,.075f+.925f*open,1);
            jumpPose=Mathf.MoveTowards(jumpPose,Airborne&&!dead?1:0,dt*8);
            if(!phoneDriven&&jumpPose>0)
            {
                hipL.localRotation*=Quaternion.Euler(-34*jumpPose,0,0);
                knL.localRotation*=Quaternion.Euler(46*jumpPose,0,0);
                knR.localRotation*=Quaternion.Euler(28*jumpPose,0,0);
            }
            body.localPosition+=Vector3.up*(.21f*down);
        }

        internal void SyncOutfit(Item[] worn)
        {
            if(gear!=null && gear.Matches(worn))return;
            if(gear==null && (worn==null || System.Array.TrueForAll(worn,item=>item==null)))return;
            SetGear(GearLook.Of(worn));
        }

        void DressDoll(GearLook g)
        {
            var hat=g[Slot.Head];var item=g[Slot.Weapon];
            bool covered=hat.Has && hat.shape!="band" || !hat.Has && defaultHat!=null;
            hairTop.SetActive(!covered);hairUnder.SetActive(covered);
            if(defaultHat)defaultHat.SetActive(!hat.Has);
            defaultWeapon.SetActive(!item.Has);
            if(secondWeapon)secondWeapon.SetActive(!item.Has);
            heldHandL=classId=="archer" || classId=="assassin" && (!item.Has || string.IsNullOrEmpty(item.special) && item.shape!="knife");
            if(floatingBook)floatingBook.gameObject.SetActive(item.shape!="book"&&item.shape!="scripture");
            if(poseString)poseString.gameObject.SetActive(!item.Has || (string.IsNullOrEmpty(item.special) && (string.IsNullOrEmpty(item.shape)||item.shape=="bow")));
            if(classId=="archer")grip.localRotation=item.shape=="crossbow"?Quaternion.Euler(79,0,0):Quaternion.identity;
            if(classId=="priest"||classId=="mage")
                grip.localRotation=item.shape=="book"||item.shape=="scripture"?Quaternion.Euler(48,7,0):Quaternion.Euler(0,17,0);
            if(hat.Has)Wear(head,"head",hat);
            if(item.Has)
            {
                Wear(grip,"weapon",item);
                if(secondGrip && string.IsNullOrEmpty(item.special) && item.shape!="knife")Wear(secondGrip,"weapon",item);
            }
            if(g[Slot.Body].Has)Wear(spine,"body",g[Slot.Body]);
            if(g[Slot.Feet].Has){Wear(knL,"feet",g[Slot.Feet]);Wear(knR,"feet",g[Slot.Feet]);}
            if(g[Slot.Trinket].Has)Wear(elL,"trinket",g[Slot.Trinket]);
        }

        void Wear(Transform parent,string slot,GearLook.Piece piece)
        {
            if(AddBlueprint(parent,slot,piece))
            {
                var root=gearParts[gearParts.Count-1].transform;
                if(slot=="head"){root.localScale=V(2.55f,1.94f,2.55f);root.localPosition=V(0,.078f,0);}
                if(slot=="body"||slot=="feet"||slot=="trinket")root.localScale=V(1.4f,1,1.42f);
                return;
            }
            GearLook.PieceColors(piece,out var main,out var trim);
            string style=piece.shape;
            if(string.IsNullOrEmpty(style))style=slot=="head"?"helm":normalStyle;
            if(piece.special=="bp_bonsai")style="bonsai";
            if(piece.special=="bp_eelwhip")style="eel";
            string key="Worn "+slot+"/"+style+"/"+piece.rarity+"/"+piece.set+"/"+piece.special;
            GearPart(DollMesh.Part(parent,key,b=>{
                if(slot=="head")DollEquipment.Hat(b,style,main,trim,piece.rarity);
                else if(slot=="weapon")DollEquipment.Weapon(b,style,main,trim,piece.rarity);
                else if(slot=="feet")
                {
                    b.Turn(Vector3.zero,1,main,14,-.302f,.123f,-.117f,.143f,-.043f,.13f);
                    b.Jewel(V(0,-.143f,.135f),.052f,trim);
                }
                else if(slot=="body")
                {
                    b.Turn(Vector3.zero,.84f,main,16,.136f,.258f,.34f,.286f,.403f,.298f);
                    b.Turn(Vector3.zero,.86f,trim,16,.351f,.294f,.373f,.298f);
                    b.Jewel(V(0,.28f,.256f),.079f,trim);
                }
                else
                {
                    b.Turn(Vector3.zero,1,main,14,-.171f,.124f,-.104f,.122f);
                    b.Jewel(V(0,-.139f,.118f),.039f,trim);
                }
            }));
        }
    }
}
