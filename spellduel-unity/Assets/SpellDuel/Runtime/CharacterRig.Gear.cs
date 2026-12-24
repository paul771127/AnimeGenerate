using System.Collections.Generic;
using UnityEngine;

namespace SpellDuel
{
    /// <summary>
    /// 身上裝備顯示在角色上（遠端隊友／對手、觀戰、角色畫面的預覽）。
    /// 換裝時先移除已卸下的部件，再由 DressDoll 依外觀碼裝回新部件。
    /// （CharacterRig.GearArt.cs；規格見 FACE_3D_BRIEF.md 第十五輪）。
    /// </summary>
    public partial class CharacterRig
    {
        string gearCode = "";
        GearLook gear;
        readonly List<GameObject> gearParts = new List<GameObject>();

        /// <summary>現在穿的裝備（Encode 後的字串；沒穿＝空）</summary>
        public string GearCode => gearCode;
        public GearLook Gear => gear;

        /// <summary>換裝：和現在一樣就不動；不一樣就拆掉舊部件、重新掛上</summary>
        public void SetGear(GearLook g)
        {
            string code = g == null || g.Empty ? "" : g.Encode();
            if (code == gearCode) return;
            bool wasFlashing=flashing;
            if(wasFlashing)SetFlash(false);
            gearCode = code; gear = g;
            foreach(var previous in gearParts)
            {
                if(!previous)continue;
                previous.SetActive(false);
                previous.transform.SetParent(null,false);
                RemoveVisual(previous);
            }
            gearParts.Clear();
            if(classId==DummyId)return;
            DressDoll(g??new GearLook());
            rends=body.GetComponentsInChildren<Renderer>(true);
            origMats=new Material[rends.Length];
            for(int i=0;i<rends.Length;i++)
            {
                origMats[i]=rends[i].sharedMaterial;
                rends[i].enabled=visible;
            }
            if(wasFlashing)SetFlash(true);
        }

        /// <summary>美術掛上的裝備部件要用這個登記，換裝時才拆得掉</summary>
        GameObject GearPart(GameObject go) { if (go) gearParts.Add(go); return go; }

        /// <summary>美術實作：依 g 的每個欄位（GearLook.PieceColors 取色）在對應關節掛部件</summary>
        partial void BuildGearArt(GearLook g);
    }
}
