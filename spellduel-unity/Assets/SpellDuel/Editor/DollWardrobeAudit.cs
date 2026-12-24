using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SpellDuel.EditorTools
{
    public static class DollWardrobeAudit
    {
        // Run in Play Mode so shared effects and the character light use normal lifetimes.
        [MenuItem("SpellDuel/Art/Check 3D wardrobe",true)]
        static bool CanRun()=>Application.isPlaying;

        [MenuItem("SpellDuel/Art/Check 3D wardrobe")]
        public static void Run()
        {
            if(!Application.isPlaying)throw new InvalidOperationException("Enter Play Mode first.");
            var root=new GameObject("Wardrobe checks");
            try
            {
                var shader=Shader.Find("SpellDuel/Enamel");
                Require(shader && shader.isSupported,"Enamel shader");
                string[] bases={"novice","swordsman","archer","mage","assassin","priest"};
                string[] classes={"novice","swordsman","archer","mage","assassin","priest","paladin","berserker","marksman","ranger","archmage","summoner","ninja","shadowdancer","bishop","inquisitor"};
                string[] weapons={"長劍","大劍","長弓","十字弩","法杖","魔導書","雙匕首","短刃","權杖","聖典"};
                string[] hats={"頭盔","皮帽","兜帽","頭環"};
                for(int i=0;i<classes.Length;i++)
                {
                    int job=i<6?i:1+(i-6)/2;
                    var rig=CharacterRig.Create(bases[job],i<6?null:classes[i],root.transform);
                    Require((rig.AdvancedId??rig.ClassId)==classes[i],classes[i]);
                    var slot=new Item[5];
                    for(int k=0;k<hats.Length;k++)
                    {
                        slot[(int)Slot.Weapon]=new Item{slot=Slot.Weapon,name=weapons[2*Math.Max(0,job-1)+k%2],rarity=3};
                        slot[(int)Slot.Head]=new Item{slot=Slot.Head,name=hats[k],rarity=3};
                        var code=GearLook.Of(slot).Encode();
                        var decoded=GearLook.Parse(code);
                        Require(decoded.Encode()==code && !string.IsNullOrEmpty(decoded[Slot.Head].shape) &&
                            !string.IsNullOrEmpty(decoded[Slot.Weapon].shape),code);
                        rig.SetGear(decoded);
                        var parts=rig.GetComponentsInChildren<MeshFilter>();
                        Require(parts.Count(f=>f.name.StartsWith("Worn head/"))==1,classes[i]+" head");
                        Require(parts.Count(f=>f.name.StartsWith("Worn weapon/"))==(job==4 && k%2==0?2:1),classes[i]+" weapon");
                        rig.PlayHit();rig.SetVisible(false);rig.SetGear(null);rig.SetVisible(true);
                        Require(!rig.GetComponentsInChildren<MeshFilter>().Any(f=>f.name.StartsWith("Worn ")),classes[i]+" reset");
                    }
                    rig.gameObject.SetActive(false);
                }
                foreach(var set in new[]{SpriteMonsters.All,SpriteMonsters.Forest,SpriteMonsters.Sea,SpriteMonsters.Arena,SpriteMonsters.Canyon,new[]{SpriteMonsters.CastleBoss}})
                foreach(var enemy in set)
                {
                    var actor=SpriteEnemyView.Create(enemy,root.transform);
                    Require(actor.GetComponentsInChildren<MeshFilter>().Count(f=>f.sharedMesh.vertexCount>20)>=4,enemy.sheet);
                    actor.Windup(.3f);actor.Attack();actor.PlayHit();actor.SetDead(true);
                    actor.gameObject.SetActive(false);
                }
                Debug.Log("SpellDuel 3D wardrobe and enemy checks passed.");
            }
            finally { root.SetActive(false);Object.Destroy(root); }
        }
        static void Require(bool ok,string item)
        {
            if(!ok)throw new InvalidOperationException("3D art check failed for "+item);
        }
    }
}
