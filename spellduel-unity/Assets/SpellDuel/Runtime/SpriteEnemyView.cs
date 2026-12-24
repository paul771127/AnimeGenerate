using UnityEngine;

namespace SpellDuel
{
    // Public name retained for existing level and combat hooks. No sprite sheets are loaded.
    public sealed class SpriteEnemyView : MonoBehaviour
    {
        public float MoveSpeed;
        public static bool CastleFog;
        /// <summary>主題的輪廓光（a＝強度；沒有加速紅光時用這個，讓角色從背景跳出來）與遠處的空氣色（a＝最多混多少）：SoloBattle 換場景時設定</summary>
        public static Color RimColor = new Color(1f, 1f, 1f, 0.22f), HazeColor = new Color(1f, 1f, 1f, 0f);
        public const float HazeNear = 9f, HazeFar = 26f;
        /// <summary>照場景主題設定輪廓光與空氣色（0 熔岩、1 森林、2 海上、3 角鬥場、4 山道；其他＝中性）</summary>
        public static void SetTheme(int theme)
        {
            switch (theme)
            {
                case 0: RimColor = new Color(1f, 0.55f, 0.3f, 0.38f); HazeColor = new Color(0.78f, 0.45f, 0.35f, 0.5f); break;
                case 1: RimColor = new Color(0.65f, 1f, 0.6f, 0.32f); HazeColor = new Color(0.55f, 0.75f, 0.6f, 0.5f); break;
                case 2: RimColor = new Color(0.6f, 0.9f, 1f, 0.34f); HazeColor = new Color(0.62f, 0.78f, 0.95f, 0.5f); break;
                case 3: RimColor = new Color(1f, 0.85f, 0.5f, 0.32f); HazeColor = new Color(0.88f, 0.76f, 0.6f, 0.45f); break;
                case 4: RimColor = new Color(1f, 0.8f, 0.5f, 0.32f); HazeColor = new Color(0.86f, 0.72f, 0.55f, 0.5f); break;
                default: RimColor = new Color(1f, 1f, 1f, 0.22f); HazeColor = new Color(1f, 1f, 1f, 0f); break;
            }
        }
        public Color Aura;
        public bool Eating, Sneaking;
        public const float FadeIn=.36f;
        DollBeasts doll;
        DollLight lightState;
        float born,step,windAt=-10,windLength,attackAt=-10,hurtAt=-10,deathAt=-1,staggerEnd;
        string move;
        public static bool HasArt(string sheet)=>!string.IsNullOrEmpty(sheet);
        public static SpriteEnemyView Create(SpriteMonsterDef d,Transform parent)
        {
            var root=DollMesh.Node(parent,"3D "+d.sheet,Vector3.up*d.lift);
            var v=root.gameObject.AddComponent<SpriteEnemyView>();
            v.born=Time.time;
            v.doll=new DollBeasts(root,d.sheet,.67f*(d.hiHeight>0?d.hiHeight:d.height));
            v.lightState=new DollLight(root);
            return v;
        }
        public void Windup(float duration,string skillId=null)
        {
            if(deathAt>=0)return;
            move=skillId;windAt=Time.time;windLength=Mathf.Max(.05f,duration);attackAt=-10;
        }
        public void Attack(string skillId=null)
        {
            if(deathAt>=0)return;
            move=skillId??move;attackAt=Time.time;windAt=-10;
        }
        public void PlayHit(){if(deathAt<0)hurtAt=Time.time;}
        public void Stagger(float duration){PlayHit();staggerEnd=Time.time+duration;attackAt=windAt=-10;}
        public void SetDead(bool dead)
        {
            if(dead==(deathAt>=0))return;
            deathAt=dead?Time.time:-1;attackAt=windAt=hurtAt=-10;
        }
        void LateUpdate()
        {
            if(doll==null)return;
            float now=Time.time,age=now-born;
            float dead=deathAt<0?0:Mathf.SmoothStep(0,1,(now-deathAt)/.59f);
            float walk=Mathf.Clamp01(MoveSpeed*1.55f)*(1-dead);
            step+=Time.deltaTime*Mathf.Clamp(MoveSpeed*6,4,15)*walk;
            float wind=windAt<0 || now-windAt>windLength+.2f ? 0 : Mathf.Clamp01((now-windAt)/windLength);
            float hit=Mathf.Clamp01(1-(now-hurtAt)/.23f);
            if(now<staggerEnd)hit=.6f+.3f*Mathf.Sin(age*33);
            float strike=Mathf.Sin(Mathf.Clamp01((now-attackAt)/.42f)*Mathf.PI);
            float twist=move=="k_cleave"?56*wind-83*strike:move=="k_wave"?-45*wind+60*strike:0;
            doll.Pose(age,step,walk,wind,hit,strike,dead,Eating,twist);
            float grow=.13f+.87f*Mathf.SmoothStep(0,1,age/FadeIn);
            if(deathAt>=0)grow*=1-Mathf.SmoothStep(0,1,(now-deathAt-.56f)/.49f);
            transform.localScale=Vector3.one*Mathf.Max(.0001f,grow);
            lightState.Paint(transform,hit,wind,Aura,Sneaking);
        }
    }

    internal sealed class DollLight
    {
        readonly Renderer[] parts;
        readonly MaterialPropertyBlock properties=new MaterialPropertyBlock();
        Color lastTint,lastGlow;
        internal DollLight(Transform root){parts=root.GetComponentsInChildren<Renderer>(true);}
        internal void Paint(Transform root,float hit,float wind,Color aura,bool sneak)
        {
            var tint=Color.white;
            var camera=Camera.main;
            if(camera)
            {
                float d=Vector3.Distance(camera.transform.position,root.position);
                if(SpriteEnemyView.CastleFog)
                {
                    float fog=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(ExploreArt.CastleFogNear,ExploreArt.CastleFogFar,d));
                    tint=new Color(fog,fog,fog,1);
                }
                else tint=Color.Lerp(tint,SpriteEnemyView.HazeColor,SpriteEnemyView.HazeColor.a*Mathf.InverseLerp(9,26,d));
            }
            if(sneak)tint*=.36f;
            Color glow=hit>.01f?new Color(1,.65f,.52f,hit):wind>0?new Color(1,.16f,.04f,.2f+.14f*Mathf.Sin(Time.time*18)):aura;
            glow.a*=tint.maxColorComponent;
            if(lastTint.Equals(tint)&&lastGlow.Equals(glow))return;
            lastTint=tint;lastGlow=glow;
            properties.SetColor("_Color",tint);properties.SetColor("_Glow",glow);
            foreach(var r in parts)if(r)r.SetPropertyBlock(properties);
        }
    }
}
