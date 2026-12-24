using System.Collections.Generic;
using System.IO;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SpellDuel.EditorTools
{
    /// <summary>
    /// 只拍新的 3D Q 版人偶（使用者要看圖；原本的 Snapshot.Render 會先跑舊美術的比對檢查，新人偶過不了就不出圖）：
    /// GameCI buildMethod：SpellDuel.EditorTools.Snapshot.RenderDolls → snapshots/dolls_*.png（職業、進階職業、NPC、各章敵人的總覽圖）。
    /// 不做任何檢查；單一角色出錯就跳過。
    /// </summary>
    public static partial class Snapshot
    {
        public static void RenderDolls()
        {
            Directory.CreateDirectory("snapshots");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            ToonStyle.Apply();
            foreach (var keyLight in Object.FindObjectsOfType<Light>()) if (keyLight.type == LightType.Directional) keyLight.transform.rotation = Quaternion.Euler(40f, 150f, 0f);
            var cam = new GameObject("SnapCam").AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.78f, 0.84f, 0.92f);
            cam.fieldOfView = 30f; cam.nearClipPlane = 0.05f;
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.transform.localScale = Vector3.one * 2f;
            floor.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = new Color(0.55f, 0.6f, 0.5f) };
            RenderSettings.ambientLight = new Color(0.55f, 0.58f, 0.66f);
            var front = new Vector3(0.35f, 0.12f, 1f);

            void One(List<string> list, string name, System.Func<GameObject> make, Vector3 dir)
            {
                GameObject go = null;
                try
                {
                    go = make(); if (!go) return;
                    go.transform.position = Vector3.zero;
                    DollShot(cam, go, name, dir);
                    list.Add(name);
                }
                catch (System.Exception e) { Debug.LogWarning($"[SpellDuel] doll shot {name} failed: {e.Message}"); }
                finally { if (go) Object.DestroyImmediate(go); }
            }

            // 職業（基本）＋初心者
            var shots = new List<string>();
            One(shots, "doll_novice", () => CharacterRig.Create("novice").gameObject, front);
            foreach (var cls in Skills.ClassOrder) { var c = cls; One(shots, "doll_" + c, () => CharacterRig.Create(c).gameObject, front); }
            if (shots.Count > 0) ContactSheet(shots, "dolls_classes", 6);
            // 進階職業
            shots = new List<string>();
            foreach (var cls in Skills.ClassOrder)
                foreach (var adv in Advanced.Of(cls)) { var c = cls; var a = adv.id; One(shots, "doll_" + a, () => CharacterRig.Create(c, a).gameObject, front); }
            if (shots.Count > 0) ContactSheet(shots, "dolls_advanced", 5);
            // 穿上裝備的樣子（武器＋頭盔）
            shots = new List<string>();
            foreach (var cls in Skills.ClassOrder)
            {
                var c = cls;
                One(shots, "doll_gear_" + c, () => { var r = CharacterRig.Create(c); r.SetGear(GearLook.Parse("3:flame/3:flame/3:flame/3:flame/3:flame")); return r.gameObject; }, front);
            }
            if (shots.Count > 0) ContactSheet(shots, "dolls_gear", 5);
            // NPC
            shots = new List<string>();
            foreach (var id in new[] { "erin", "ayan", "cui", "ark", "bellsmith", "foreman", "gearmerchant", "oldsmith_shade", "jungle_elder", "jungle_hunter", "jungle_explorer", "jungle_outpost", "jungle_herbalist", "jungle_guardian", "jungle_spirit", "traveler" })
            { var n = id; if (SpriteNpcView.HasArt(n)) One(shots, "doll_npc_" + n, () => SpriteNpcView.Create(n).gameObject, front); }
            if (shots.Count > 0) ContactSheet(shots, "dolls_npcs", 6);
            // 敵人（各章）：正面、背面各一張總覽（不確定模型朝哪邊）
            var sets = new (string set, SpriteMonsterDef[] defs)[] { ("castle", SpriteMonsters.All), ("forest", SpriteMonsters.Forest), ("sea", SpriteMonsters.Sea), ("arena", SpriteMonsters.Arena), ("canyon", SpriteMonsters.Canyon), ("boss", new[] { SpriteMonsters.CastleBoss }) };
            foreach (var (setName, defs) in sets)
            {
                shots = new List<string>(); var back = new List<string>();
                foreach (var def in defs)
                {
                    var d = def; if (d == null) continue;
                    One(shots, $"doll_enemy_{setName}_{d.sheet}", () => SpriteEnemyView.Create(d, null).gameObject, front);
                    One(back, $"doll_enemy_{setName}_{d.sheet}_b", () => SpriteEnemyView.Create(d, null).gameObject, new Vector3(-0.35f, 0.12f, -1f));
                }
                if (shots.Count > 0) ContactSheet(shots, "dolls_enemies_" + setName, 5);
                if (back.Count > 0) ContactSheet(back, "dolls_enemies_" + setName + "_b", 5);
            }
            Debug.Log("[SpellDuel] doll shots saved to " + Path.GetFullPath("snapshots"));
        }

        /// <summary>整個物件入鏡（照外框算距離）</summary>
        static void DollShot(Camera cam, GameObject go, string name, Vector3 direction)
        {
            var rs = go.GetComponentsInChildren<Renderer>();
            var bounds = new Bounds(go.transform.position + Vector3.up * 0.5f, Vector3.one * 0.02f);
            foreach (var r in rs) bounds.Encapsulate(r.bounds);
            var dir = direction.normalized; var forward = -dir;
            var right = Vector3.Cross(Vector3.up, forward).normalized;
            var up = Vector3.Cross(forward, right).normalized;
            float tan = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad), distance = 0.5f;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? -bounds.extents.x : bounds.extents.x, (i & 2) == 0 ? -bounds.extents.y : bounds.extents.y, (i & 4) == 0 ? -bounds.extents.z : bounds.extents.z);
                float depth = Vector3.Dot(corner, forward);
                distance = Mathf.Max(distance, (Mathf.Abs(Vector3.Dot(corner, up)) + 0.08f) / tan - depth);
                distance = Mathf.Max(distance, (Mathf.Abs(Vector3.Dot(corner, right)) + 0.08f) / (tan * W / H) - depth);
            }
            Shot(cam, go, name, bounds.center + dir * distance, bounds.center);
        }
    }
}
