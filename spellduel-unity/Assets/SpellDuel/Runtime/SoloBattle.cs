using System;
using System.Collections.Generic;
using UnityEngine;

namespace SpellDuel
{
    /// <summary>
    /// 單人對戰的畫面與操作（邏輯在 Battle / EnemyAI，這裡只負責顯示與輸入）。
    ///   開戰前：選我的職業與 3 個技能、敵人職業（可隨機）。
    ///   戰鬥中：點技能按鈕開始詠唱 → 蓄力完成後點畫面朝該方向發射（陷阱設在點到的地板）。
    ///   敵人、法術、陷阱都放在場地座標裡，用 AR 相機看到的是它們在房間裡的真實位置。
    /// </summary>
    public partial class SoloBattle : MonoBehaviour
    {
        public enum Phase { Hidden, Setup, Fighting, Over }
        public Phase phase { get; private set; } = Phase.Hidden;
        public Action RequestRedraw, RequestChangeMode;
        /// <summary>開戰前請玩家重新放置場地（GameRoot 顯示預覽，按確定才呼叫 go；取消就不開戰）</summary>
        public Action<Action> RequestAreaConfirm;
        bool areaGatePassed;

        /// <summary>
        /// 每場戰鬥（單人）開打前都要先重新放置一次場地，確認場地位置。回傳 true＝先去放場地，放好後會再呼叫 again。
        /// 連線、觀戰不問（場地由房主決定）；同一個開戰流程裡只問一次。
        /// </summary>
        bool GateArea(Action again)
        {
            if (areaGatePassed || NetMode || RequestAreaConfirm == null) return false;
            RequestAreaConfirm(() => { areaGatePassed = true; try { again(); } finally { areaGatePassed = false; } });
            return true;
        }
        public HandGesture Hand;          // 手勢（GameRoot 每幀更新）

        // ---------------------------------------------------------------- 雙人連線模式（由 GameRoot 設定）
        // 對手是真人：沒有 AI、沒有角色模型；對手的位置由 GameRoot 每幀提供（鏡頭偵測＋對手回報融合），
        // 判定採「攻擊方判定」：我的法術打到對手 → 送 hit2，對手自己扣血、套用格擋／護盾／反擊。
        public bool NetMode;
        /// <summary>遠端連線（不同地方）：對手／隊友不在鏡頭裡 → 用職業角色顯示他們的位置</summary>
        public bool RemotePlay;
        readonly Dictionary<int, CharacterRig> allyRigs = new Dictionary<int, CharacterRig>();
        readonly Dictionary<int, Vector3> allyLastFeet = new Dictionary<int, Vector3>();
        readonly Dictionary<int, float> peerCharge = new Dictionary<int, float>();   // 隊友蓄力進度（state 訊息）：角色擺蓄力姿勢
        readonly Dictionary<int, bool> peerGuard = new Dictionary<int, bool>();      // 隊友格擋／護盾中：防禦架勢

        /// <summary>合作（遠端、近距離都一樣）：每位隊友用他自己的角色造型（職業、進階職業、裝備）出現，跟著他回報的位置走</summary>
        void UpdateAllyRigs()
        {
            if ((!RemotePlay && !Watching && !(coop && NetMode)) || battle == null) return;   // 觀戰：每位玩家都用角色顯示
            float dt = Mathf.Max(1e-3f, Time.deltaTime);
            foreach (var a in battle.allies)
            {
                if(!AllyArtPresent(a.pid))continue;
                string artClass=a.cls!=null?a.cls.id:"mage";var artAdvanced=Advanced.Get(a.adv);string artAdv=artAdvanced!=null&&artAdvanced.baseCls==artClass?a.adv:null;
                allyRigs.TryGetValue(a.pid,out var rig);
                if(rig&&AllyPresentation.For(rig).Removing){if(!NetPeers.ContainsKey(a.pid))continue;rig=null;}
                if(rig&&(rig.ClassId!=artClass||rig.AdvancedId!=artAdv)){AllyPresentation.For(rig).BeginRemoval();rig=null;}
                if (!rig)
                {
                    rig = CharacterRig.Create(a.cls != null ? a.cls.id : "mage", a.adv);   // 進階職業有自己的外觀
                    allyRigs[a.pid] = rig; allyLastFeet[a.pid] = a.Feet;
                }
                rig.SetPose(WorldFrame.FromWorld(a.Feet), WorldFrame.DirFromWorld(a.forward));
                allyLastFeet.TryGetValue(a.pid, out var lf);
                rig.MoveSpeed = Mathf.Lerp(rig.MoveSpeed, Fighter.Flat(a.Feet - lf).magnitude / dt, 0.2f);
                allyLastFeet[a.pid] = a.Feet;
                rig.SetDead(!a.Alive);
                AllyPresentation.For(rig).State(a.Alive);
                ApplyPeerGear(rig, a.pid);   // 一樣就不動；換了裝會跟著換
                RefreshAllyArtGear(rig,a.pid);
                DriveFromPeer(rig, a.pid);
                rig.Charge = a.Alive && peerCharge.TryGetValue(a.pid, out var pc) ? pc : 0f;   // 蓄力姿勢（劍收在身後、拉弓、法杖聚光）
                rig.Guarding = a.Alive && peerGuard.TryGetValue(a.pid, out var pg) && pg;
            }
            foreach (var kv in new List<KeyValuePair<int, CharacterRig>>(allyRigs))
                if (battle.AllyByPid(kv.Key) == null) { if (kv.Value) AllyPresentation.For(kv.Value).BeginRemoval(); allyRigs.Remove(kv.Key); }
        }
        public Action<Msg> NetSend;
        public Func<double> SharedClock;
        public bool NetHasTarget, NetLock;
        public Vector3 NetEnemyHeadW, NetEnemyFwdW;
        public Rect NetLockRect;
        bool localReady, remoteReady;
        string remoteClass; string[] remoteLoadout;
        // 多人（2～4 人合作）：我的編號、房間裡其他人的編號與位置（GameRoot 設定）、每個人的準備狀態
        public int MyPid;
        public readonly List<int> PeerIds = new List<int>();
        public class PeerPose
        {
            public Vector3 head, fwd;
            // 真人分身用：手機的位置與朝向（world）、站姿／蹲姿高度、手勢的手
            public Vector3 phone, gestureAt; public Quaternion rot = Quaternion.identity;
            public float standH, crouchH, seen = -99f; public bool gesture;
        }

        /// <summary>這位玩家在我畫面上的 3D 角色（合作隊友；對戰時是對手）</summary>
        CharacterRig PeerRig(int pid) => allyRigs.TryGetValue(pid, out var r) && r ? r : (!coop && enemyRig ? enemyRig : null);

        /// <summary>隊友／對手的法術起點：他角色的手（跟收到的起點差太遠＝角色還沒跟上，照原本的）</summary>
        Vector3 PeerCastFrom(int pid, Vector3 sent)
        {
            var rig = PeerRig(pid); if (!rig) return sent;
            var hand = WorldFrame.ToWorld(rig.CastHandPos);
            return Vector3.Distance(hand, sent) < 1.5f ? hand : sent;
        }

        /// <summary>隊友放招／普攻：角色播對應動作（劍士揮砍、刺客突刺、弓箭手拉弓、法系舉杖前推），手上爆光</summary>
        void PeerAct(int pid, string skillId, bool basic, Vector3 dirW, bool reverse = false)
        {
            var rig = PeerRig(pid); if (!rig || !Skills.All.TryGetValue(skillId ?? "", out var sk)) return;
            string cls = peerInfo.TryGetValue(pid, out var pi) && pi.cls != null ? pi.cls : rig.ClassId;
            string kind = cls == Skills.Novice ? (Skills.IsMeleeBasic(sk) ? "novice" : "novice_throw") : AttackKindOf(cls);
            rig.PlayAttack(kind, basic ? 0.06f : 0.15f, reverse);
            if (!Skills.IsMeleeBasic(sk))
                SpellFx.CastBurst(cls == Skills.Novice ? SpellFx.NoviceStyle(sk.id) : cls == "swordsman" ? SpellFx.SwordStyle(sk.id) : cls, sk.color,
                    rig.CastHandPos, dirW.sqrMagnitude > 1e-4f ? WorldFrame.DirFromWorld(dirW.normalized) : rig.transform.forward, basic ? 0.4f : 0.5f);
        }

        /// <summary>讓這個角色照著那位真人的手機動（站蹲、轉向、拿手機的手、比手勢的手）</summary>
        void DriveFromPeer(CharacterRig rig, int pid)
        {
            if (!rig || !NetPeers.TryGetValue(pid, out var pp) || Time.time - pp.seen > 0.6f) return;
            rig.DrivePhone(WorldFrame.FromWorld(pp.phone), WorldFrame.RotFromWorld(pp.rot), pp.standH, pp.crouchH,
                pp.gesture, WorldFrame.FromWorld(pp.gestureAt));
        }
        public readonly Dictionary<int, PeerPose> NetPeers = new Dictionary<int, PeerPose>();
        class PeerInfo { public string cls, adv, gear; public string[] loadout; public bool ready; public int mode, maxHp; public float acc; }
        /// <summary>我（故事模式角色）的最大血量：ready 時送給對手／隊友</summary>
        int MyMaxHp { get { var f = new Fighter("我", Skills.Classes[myClass], myLoadout, true); ApplyProfile(f); return f.maxHp; } }
        /// <summary>我的命中率：ready 時送給對手（對戰時抵掉他的閃避）</summary>
        float MyAccuracy { get { var f = new Fighter("我", Skills.Classes[myClass], myLoadout, true); ApplyProfile(f); return f.accuracy; } }
        /// <summary>我身上裝備的外觀（送給隊友／對手／觀眾，他們畫面上的我才會穿著）</summary>
        string MyGearCode => GearLook.Of(Progress.Char(myClass).equipped).Encode();
        /// <summary>把某位玩家的裝備穿到他的角色上（沒收到＝不穿）</summary>
        void ApplyPeerGear(CharacterRig rig, int pid)
        {
            if (rig && peerInfo.TryGetValue(pid, out var pi)) rig.SetGear(GearLook.Parse(pi.gear));
        }
        readonly Dictionary<int, PeerInfo> peerInfo = new Dictionary<int, PeerInfo>();
        const int IdSpace = 1000000;                         // 遠端法術／陷阱的編號：發送者 pid × IdSpace ＋ 對方的編號（多人時不會撞號）
        static int RId(int pid, int id) => pid * IdSpace + id;
        void SendTo(int pid, Msg m) { m.to = pid + 1; NetSend?.Invoke(m); }

        /// <summary>進階職業的連線同步：召喚物（給別人顯示）、守護誓言（把傷害轉給聖騎士）</summary>
        void WireAdvNet()
        {
            battle.OnPetSpawn += p => NetSend?.Invoke(new Msg { t = "pet", id = p.id, k = p.kind, p = p.pos, s = p.until - battle.now });
            battle.OnPetGone += p => NetSend?.Invoke(new Msg { t = "petgone", id = p.id });
            battle.OnOathShare += (by, amt) => { if (by.isAlly) SendTo(by.pid, new Msg { t = "oath", dmg = Mathf.RoundToInt(amt) }); };
        }
        /// <summary>這位玩家在訊息裡的代碼：0＝沒有、否則 pid＋1（主機用來告訴大家 Boss／小怪在打誰）</summary>
        int TargetCode(Fighter f) => f == null ? 0 : f == Me ? MyPid + 1 : f.isAlly ? f.pid + 1 : 0;
        Fighter FromTargetCode(int code) => code <= 0 ? null : code - 1 == MyPid ? Me : battle?.AllyByPid(code - 1);
        /// <summary>GameRoot：有人離開房間</summary>
        public void OnPeerLeft(int pid)
        {
            peerInfo.Remove(pid); NetPeers.Remove(pid); allyArtDeparted.Add(pid);
            if(allyRigs.TryGetValue(pid,out var departed)&&departed)AllyPresentation.For(departed).BeginRemoval();
            var a = battle?.AllyByPid(pid);
            if (a != null && a.Alive) { a.hp = 0f; Say($"⚠ {a.name} 斷線了", 3f); }
            // 合作的隊友：房主（跑怪物的那一台）離開了 → 這場沒辦法繼續，直接結束（不然會卡在場上，小怪停在原地打不到）
            battle?.DropFriends(pid);   // 他的影分身、收服的魔物
            if (pid == 0) HostLeft();
        }
        /// <summary>合作的隊友：房主（跑怪物的那一台）離線了 → 這場沒辦法繼續：直接結算（不然會卡在場上，小怪停在原地打不到）</summary>
        public bool HostLeft()
        {
            if (!coop || NetIsHost || battle == null || phase != Phase.Fighting || battle.Over) return false;
            battle.FailStage("房主離線了");
            foreach (var mf in battle.minions) mf.hp = 0f;
            Say("⚠ 房主離線了，戰鬥結束", 4f);
            return true;
        }
        float lastHostMsgAt; bool hostHeard;
        /// <summary>
        /// 每幀（隊友端）：這場已經收過房主的訊息，之後 12 秒都沒有任何訊息（關掉 App、網路斷了但連線還沒逾時）→ 當作離線。
        /// 開打前、開場倒數、房主還在看開場影片（還沒送過訊息）都不算。
        /// </summary>
        void CheckHostAlive()
        {
            if (!coop || NetIsHost || !NetMode || battle == null || phase != Phase.Fighting || InIntro) { hostHeard = false; return; }
            if (hostHeard && Time.time - lastHostMsgAt > HostSilentLimit) HostLeft();
        }
        public const float HostSilentLimit = 12f;
        float nextState;
        Transform remoteAnchor;           // 對手位置的空物件（光效跟著它）
        public bool NetIsHost;            // 這支手機是主機（合作模式由主機跑 Boss）

        // ---------------------------------------------------------------- Boss 模式（單人，或雙人合作）
        // 合作：主機跑 Boss AI 與 Boss 血量，定時送 "boss" 狀態；隊友的法術打到 Boss → hit2 給主機；Boss 打到隊友 → 主機送 hit2。
        bool bossMode, coop, remoteCoop, resultShown, bossSeen;
        // 無盡模式：endless＝目前這場；netEndless／remoteEndless＝雙人選擇畫面上兩邊選的
        bool endless, netEndless, remoteEndless;
        float bossHideAt = -1f; int lastWaveSeen; bool bossAliveShown; int clientWaveRemaining;
        // 副本：正在打的副本（StartBossBattle 時從 pendingDungeon 帶進來；其他模式＝null）、已經說過旁白的房間
        DungeonDef dungeon, pendingDungeon; int dungeonRoomSaid = -1;
        bool netDungeon; string netDungeonId = "ash_mine";
        int WaveRemainingShown => battle == null ? 0 : (NetMode && !NetIsHost ? clientWaveRemaining : battle.WaveRemaining);

        // ---------------------------------------------------------------- 無盡模式：角色養成（能力值、技能樹、裝備；存檔保留）
        CharacterProfile prof;                    // 這一場用的角色（無盡模式）
        readonly CharacterPanel charPanel = new CharacterPanel();
        bool charOpen;                            // 角色畫面開著（單人無盡：戰鬥暫停）
        int lastXpSeen, lastKillsSeen, lastBossKillsSeen;
        bool levelLockSaid;
        string lastHitCls;   // 這次命中是哪個職業的特效／音效   // 這一場已經提示過「要轉職才能升級」
        readonly System.Random dropRng = new System.Random();
        int PendingUpgrades => endless && prof != null ? prof.statPoints + prof.UsableSkillPoints : 0;
        /// <summary>選技能畫面：這次是不是無盡模式（只有無盡模式用角色養成）</summary>
        bool EndlessSetup => NetMode ? netEndless || netDungeon : enemyClass == "endless" || enemyClass == "story" || enemyClass == "dungeon" || (prepGo != null && prepEndless);   // 故事、副本也用角色養成
        /// <summary>選技能畫面可以選的技能：無盡模式＝角色會的技能；其他模式＝職業全部技能</summary>
        /// <summary>所有模式都用故事模式的角色（等級、能力值、技能樹、裝備）；觀戰除外</summary>
        bool ProfileSetup => !Watching;
        string[] SetupSkills => ProfileSetup ? Progress.Char(myClass).KnownSkills().ToArray() : AllowedSkills;
        /// <summary>套用故事模式的角色到這位戰鬥者（等級、能力值、技能樹、裝備、進階職業）</summary>
        void ApplyProfile(Fighter me) => Progress.Char(myClass).ApplyTo(me, Skills.Classes[myClass], myLoadout);
        /// <summary>依我的等級把電腦對手變強（和小怪每波的成長一樣：血量 +3.5%／級、攻擊 +2%／級）</summary>
        static void ScaleToLevel(Fighter en, int level)
        {
            int l = Mathf.Max(0, level - 1);
            en.maxHp = Mathf.RoundToInt(en.maxHp * (1f + Battle.HpPerWave * l)); en.hp = en.maxHp;
            en.atkMul *= (0.75f + Battle.DmgPerWave * l) / 0.75f;
        }
        /// <summary>其他模式可以選的技能：職業全部技能＋（轉職後）進階職業的全部技能</summary>
        string[] AllowedSkills
        {
            get
            {
                var list = new List<string>(Skills.Classes[myClass].skills);
                var a = Progress.Char(myClass).Adv;
                if (a != null) list.AddRange(a.skills);
                return list.ToArray();
            }
        }
        /// <summary>
        /// 技能欄（使用者要求：取消進階技能格）：所有學會的技能都能放；一般 3 格，進階職業 4 格（任意技能）。
        /// AdvSlot 固定 false（沒有專用的進階格了）；BaseNeed＝要選幾個（學會的招不夠＝學會幾招選幾招）
        /// </summary>
        bool AdvSlot => false;
        int MaxSlots => Progress.Char(myClass).Adv != null ? 4 : 3;
        int BaseNeed => Mathf.Min(MaxSlots, SetupSkills.Length);
        int SlotCount => BaseNeed;
        int BaseCount => myLoadout.Count;
        int AdvCount => 0;
        bool LoadoutReady => BaseCount == BaseNeed;

        /// <summary>選一個技能：格子滿了就換掉最早選的</summary>
        /// <summary>沒經過整備畫面就開打（例如從地圖直接進關卡）而技能沒選滿：照順序補滿，免得少技能</summary>
        void EnsureLoadout() { if (!LoadoutReady) FixLoadout(true); }

        void PickSkill(string id)
        {
            if (myLoadout.Contains(id)) return;
            if (BaseCount >= Mathf.Max(1, BaseNeed)) myLoadout.RemoveAt(0);
            myLoadout.Add(id);
        }

        /// <summary>
        /// 技能配置只保留能選的、超過格數的拿掉。fill＝空格自動補（只有讀存檔、或沒經過整備就開打時才補；
        /// 整備時移除技能＝那一格空著，讓玩家自己選要換上的技能）
        /// </summary>
        void FixLoadout(bool fill = false)
        {
            var list = SetupSkills;
            myLoadout.RemoveAll(id => Array.IndexOf(list, id) < 0);
            while (BaseCount > BaseNeed) myLoadout.RemoveAt(0);
            if (!fill) return;
            foreach (var id in list) { if (BaseCount >= BaseNeed) break; if (!myLoadout.Contains(id)) myLoadout.Add(id); }
        }

        /// <summary>無盡模式：經驗值存進角色、升級提示、打倒敵人掉裝備</summary>
        void TrackProgress()
        {
            if (prof == null || battle == null) return;
            int dx = battle.xp - lastXpSeen;
            if (dx > 0)
            {
                lastXpSeen = battle.xp;
                PetShareXp(dx);   // 出戰的寵物分 40%（SoloBattle.Pets.cs）
                int ups = prof.AddXp(dx + Mathf.RoundToInt(dx * Souls.Sum(prof, SoulOp.Xp)));   // 精魄：經驗加成
                if (prof.LevelLocked && !levelLockSaid) { levelLockSaid = true; Say(prof.cls == Skills.Novice ? $"已達 {Skills.JobLevel} 級：回村子到職業工會選擇職業，才能繼續升級" : $"已達 {Advanced.Level} 級：到職業工會完成轉職試煉並轉職，才能繼續升級", 3.5f); }
                if (ups > 0)
                {
                    Progress.SaveChar(prof);
                    Say($"⬆ 等級 {prof.level}！獲得 {ups * CharacterProfile.StatPerLevel} 能力點、{ups * CharacterProfile.SkillPerLevel} 技能點（點「角色」分配）", 3f);
                    floaters.Add(new Floater { text = $"⬆ Lv {prof.level}", color = new Color(0.8f, 0.55f, 1f), born = Time.time, screen = true });
                    Sfx.Play("levelup", 0.8f); Haptics.Play(Haptics.Kind.Success);
                }
            }
            UpdateDungeonStory();   // 副本：房間的劇情字幕卡（SoloBattle.DungeonStory.cs）
            int dk = battle.kills - lastKillsSeen; lastKillsSeen = battle.kills;
            ComboOnKills(dk);   // 故事：連殺（SoloBattle.StageRating.cs）
            if (dk > 0 && prof != null && prof.NoviceKills(dk, dropRng)) { Progress.SaveChar(prof); NoviceQuestTick(); }   // 初心者的招式任務（打倒／收集）
            QuestKills(dk);   // 副本任務：打倒幾隻敵人、收集東西
            float goldMul = 1f + Souls.Sum(prof, SoulOp.Gold);   // 精魄：金幣加成
            for (int i = 0; i < dk; i++) pendingGold += Mathf.RoundToInt(Economy.MinionGold(battle.wave) * goldMul);
            if (dk > 0) { Sfx.Play("poof", 0.6f); Sfx.Play("coin", 0.35f, 1.1f); }   // 小怪倒下＋掉金幣
            int db = battle.bossKills - lastBossKillsSeen; lastBossKillsSeen = battle.bossKills;
            for (int i = 0; i < db; i++) pendingGold += Mathf.RoundToInt(Economy.BossGold(battle.wave) * goldMul);
            // 掉落（使用者要求）：精魄、裝備、各種材料都分開擲，一隻可以掉好幾樣；知道是哪種怪的（擊倒紀錄）一隻一隻擲，不知道的（合作隊友端漏掉的）只擲裝備
            var (mLogged, bLogged) = FlushKillDrops();
            for (int i = mLogged; i < dk; i++) TryDrop(false);
            for (int i = bLogged; i < db; i++) TryDrop(true);
            // 無盡模式（不是故事關卡、不是無盡塔）：清完一波＝過關，這一波的戰利品入袋（無盡塔：5 波打完才結算）
            if (storyStage == null && dungeon == null && !towerRun && battle.wave > lootWave)
            {
                if (lootWave > 0) GrantLoot($"第 {lootWave} 波過關");
                lootWave = battle.wave;
            }
        }

        // ---------------------------------------------------------------- 戰利品：過關才拿得到（故事＝通關、無盡＝清完一波；倒下就沒了）
        readonly List<Item> pendingItems = new List<Item>();
        readonly List<string> pendingSouls = new List<string>();   // 這場掉的精魄（過關才拿得到）
        int pendingGold, lootWave, lastKillLogSeen;

        void ResetLoot() { pendingItems.Clear(); pendingSouls.Clear(); pendingMats.Clear(); pendingGold = 0; lootWave = 0; lastKillLogSeen = 0; }

        Battle killLogBattle;
        /// <summary>還沒擲過的擊殺：一隻一隻擲（換了一場戰鬥就從頭算）；回傳這次處理了幾隻小怪、幾隻 Boss</summary>
        (int minions, int bosses) FlushKillDrops()
        {
            if (battle == null) return (0, 0);
            if (killLogBattle != battle) { killLogBattle = battle; lastKillLogSeen = 0; }
            int mn = 0, bs = 0;
            while (lastKillLogSeen < battle.killLog.Count)
            {
                string key = battle.killLog[lastKillLogSeen++];
                if (key.Length > 0 && key[0] == 'm') mn++; else bs++;
                DropOne(key);
            }
            return (mn, bs);
        }
        void FlushSoulDrops() => FlushKillDrops();

        /// <summary>一個敵人倒下：精魄、裝備、每種材料都分開擲（使用者要求：一隻可以掉好幾樣）。Boss：精魄、Boss 材料分開擲，裝備一定掉</summary>
        void DropOne(string key)
        {
            if (prof == null || string.IsNullOrEmpty(key)) return;
            if (key[0] == 'm' && int.TryParse(key.Substring(1), out int pk)) RollPetDrops(pk);   // 寵物誘餌、馴獸印片：另外擲（SoloBattle.Pets.cs）
            if (key == "m" + Battle.TreasureKind) { TrySoulDrop(key); GrantTreasure(); return; }   // 寶箱怪：精魄另外擲，寶物一定給
            TrySoulDrop(key);
            int diff = towerRun ? 1 : difficulty;
            if (key[0] == 'm' && int.TryParse(key.Substring(1), out int kind))
            {
                if (MonsterVariants.IsSummon(kind)) return;   // 召喚物：不掉寶（保險：正常不會記進擊倒紀錄）
                AddMat(Crafting.RollSky(kind, dropRng));   // 天穹飛毯的敵人：雲織絲、凝風晶、空賊航徽（獨立擲）
                AddMat(Crafting.RollRare(kind, dropRng));   // 稀有怪：特殊裝備的材料（獨立擲）
                if (battle.explore != null) AddMat(Crafting.RollExplore(kind == 28 || kind == 30 || kind == 32, dropRng));   // 故事探索：翠玉碎屑
                if ((battle.explore != null || kind != 28 && kind != 30 && kind != 32) && AddMat(Blueprints.RollRecipe(kind, dropRng, pendingMats)))   // 翠玉樹精耳環：只有探索的守衛掉   // 人形敵人：特殊裝備配方（獨立擲）
                { var bp = Blueprints.OfSource(kind); Say($"📜 掉落配方「{bp.name}」（Lv{bp.level}）！過關後交給鐵匠鋪的工匠就能學會", 5f); Sfx.Play("win", 0.8f, 1.2f); Haptics.Play(Haptics.Kind.Success); }
                if (kind == Battle.TreasureKind) { GrantTreasure(); return; }   // 寶箱怪：大把金幣＋一定掉一件裝備
                TryDrop(false);
                foreach (var mat in Crafting.RollMinion(MonsterVariants.BaseOf(kind), battle.Theme, diff, dropRng)) AddMat(mat);   // 變種怪：照原本的怪掉材料
            }
            else
            {
                if (key == Carpet.BossClass) AddMat("mat_airship_compass");   // 逐風號：飛艇羅盤必掉
                foreach (var mat in Crafting.RollBoss(key, diff, dropRng)) AddMat(mat);
                TryDrop(true);
            }
        }

        /// <summary>寶箱怪打倒的獎勵：Boss 金幣 ×TreasureGoldMul＋一件稀有以上的裝備，過關才拿得到</summary>
        public const float TreasureChance = 0.01f;   // 每一關出現寶箱怪的機率（只有故事模式；副本、無盡、無盡塔不出——使用者要求）
        public const int TreasureGoldMul = 5;        // 金幣＝Boss 金幣 ×5
        public const int TreasureMinRarity = 2;      // 寶物至少「稀有」
        void GrantTreasure()
        {
            float goldMul = 1f + Souls.Sum(prof, SoulOp.Gold);
            int g = Mathf.RoundToInt(Economy.BossGold(battle.wave) * TreasureGoldMul * goldMul * WeatherLootMul);
            pendingGold += g;
            TryDrop(true, TreasureMinRarity);
            floaters.Add(new Floater { text = $"💰 打倒寶箱怪！金幣 +{g}（過關後獲得）", color = new Color(1f, 0.85f, 0.3f), born = Time.time, screen = true });
            Sfx.Play("win", 0.6f, 1.3f); Haptics.Play(Haptics.Kind.Success);
        }

        /// <summary>這場掉的材料（過關才拿得到）</summary>
        readonly List<string> pendingMats = new List<string>();
        bool AddMat(string id)
        {
            if (id == null) return false;
            pendingMats.Add(id);
            var m = Crafting.GetMat(id); var bpd = Blueprints.Get(id);
            floaters.Add(new Floater { iconId=id, text = $"{(m != null ? (SkillIcons.IsSupply(id)?"":m.icon) + m.name : bpd != null ? "📜 配方：" + bpd.name : id)}（過關後獲得）", color = bpd != null ? new Color(1f, 0.85f, 0.4f) : new Color(0.8f, 0.9f, 1f), born = Time.time, screen = true });
            Sfx.Play("coin", 0.5f, 1.4f);
            return true;
        }

        /// <summary>打倒一隻怪物：擲這種怪物的精魄（key＝"m"＋小怪種類，或 Boss 的職業 id）；掉了回傳 true</summary>
        bool TrySoulDrop(string key)
        {
            if (prof == null || string.IsNullOrEmpty(key)) return false;
            var d = key[0] == 'm' && int.TryParse(key.Substring(1), out int kind) ? Souls.OfMinion(kind) : Souls.OfBoss(key);
            if (d == null) return false;
            float chance = d.chance * (1f + 0.01f * prof.Total(Stat.Luk));
            if (StoryCoop && !NetIsHost) return false;   // 故事合作：精魄只由房主擲（擲骰決定歸屬）
            if (dropRng.NextDouble() >= chance) return false;
            if (CoopRollSoul(d.id)) return true;
            pendingSouls.Add(d.id);
            floaters.Add(new Floater { text = $"💠 {d.name}！（過關後獲得）", color = d.color, born = Time.time, screen = true });
            Say($"💠 掉落精魄「{d.name}」：{Souls.Desc(d)}", 4f);
            Sfx.Play("win", 0.8f, 1.3f); Haptics.Play(Haptics.Kind.Success);
            return true;
        }

        // ---------------------------------------------------------------- 消耗道具（戰鬥中點按鈕使用）
        /// <summary>各種藥水什麼時候可以再喝（id → Time.time）</summary>
        readonly Dictionary<string, float> potionReady = new Dictionary<string, float>();
        float PotionReadyAt(string id) => potionReady.TryGetValue(id, out var t) ? t : 0f;
        bool PotionReady(string id) => Time.time >= PotionReadyAt(id);

        void UseConsumable(Economy.Consumable c)
        {
            if (battle == null || Me == null || !Me.Alive || CarryLeftOf(c.id) <= 0) return;
            if (IsTrial) { Say("⚔ 轉職試煉中不能使用道具", 2f); return; }
            if (c.scroll)
            {
                // 回城捲軸：帶著這關已經拿到的戰利品回城鎮（關卡不算通關）
                if (storyStage == null || NetMode) { Say("回城捲軸只能在故事關卡使用", 2f); return; }
                scrollAsk = true;   // 先暫停、問要不要回城（按「是」才用掉捲軸；按「否」繼續打、不消耗）
                Sfx.Play("click", 0.6f);
                return;
            }
            UsePotion(c);
        }

        // ---------------------------------------------------------------- 道具快捷欄：語音（「喝藥水」「大藥水」「魔力藥水」「回城」）、喝水手勢（🤙）
        /// <summary>這場戰鬥可以用道具（故事、副本、無盡；對戰與一般 Boss 戰沒有背包）</summary>
        bool ItemsUsable => battle != null && endless && phase == Phase.Fighting && !IsTrial;
        float itemVoiceLock;

        static readonly (string word, string id)[] ItemWords =
        {
            ("回城", "scroll"),
            ("大藥水", "hp_l"), ("大药水", "hp_l"), ("大治療", "hp_l"), ("大治疗", "hp_l"), ("大瓶", "hp_l"),
            ("魔力藥水", "mp_s"), ("魔力药水", "mp_s"), ("魔力水", "mp_s"), ("藍藥水", "mp_s"), ("蓝药水", "mp_s"), ("藍水", "mp_s"), ("蓝水", "mp_s"),
            ("補魔", "mp_s"), ("补魔", "mp_s"), ("回魔", "mp_s"), ("喝魔力", "mp_s"),
            ("小藥水", "hp_s"), ("小药水", "hp_s"), ("小治療", "hp_s"), ("小治疗", "hp_s"), ("紅藥水", "hp_s"), ("红药水", "hp_s"),
            ("治療藥水", "hp"), ("治疗药水", "hp"), ("喝藥水", "hp"), ("喝药水", "hp"), ("補血", "hp"), ("补血", "hp"), ("喝水", "auto"), ("藥水", "hp"), ("药水", "hp"),
        };

        /// <summary>語音：聽到道具名稱就用（同一句話只用一次）</summary>
        void ItemByVoice(string text)
        {
            if (!ItemsUsable || string.IsNullOrEmpty(text) || Time.time < itemVoiceLock) return;
            foreach (var (word, id) in ItemWords)
            {
                if (!text.Contains(word)) continue;
                itemVoiceLock = Time.time + 2f;
                var c = PickItem(id);
                if (c == null) { Say(id == "scroll" ? "沒帶回城捲軸" : id == "mp_s" ? "背包裡沒有魔力藥水（到道具店買）" : "背包裡沒有治療藥水（到道具店買）", 1.5f); return; }
                Say($"🎤 {c.name}", 1f);
                UseConsumable(c);
                return;
            }
        }

        /// <summary>選要用哪一瓶：hp＝治療藥水（血很少時優先大瓶）、auto＝看血量和 MP（喝水手勢用）</summary>
        Economy.Consumable PickItem(string id)
        {
            Economy.Consumable Have(string i) => CarryLeftOf(i) > 0 ? Economy.Find(i) : null;   // 藥水：背包裡有就能喝；回城捲軸：整備時帶出來的
            Economy.Consumable Ready(string i) => Have(i) != null && PotionReady(i) ? Economy.Find(i) : null;   // 有、而且不在冷卻
            if (id == "auto")
            {
                float hp = Me.hp / Mathf.Max(1f, Me.maxHp), mp = Me.mp / Mathf.Max(1f, Me.maxMp);
                id = hp < 0.6f || mp > 0.4f ? "hp" : "mp_s";
                if (id == "mp_s" && Have("mp_s") == null) id = "hp";
                if (id == "hp" && Have("hp_s") == null && Have("hp_l") == null && hp >= 0.6f) id = "mp_s";
            }
            if (id == "hp")
            {
                float hp = Me.hp / Mathf.Max(1f, Me.maxHp);
                // 先挑不在冷卻的（血很少時優先大瓶）；兩種都在冷卻就回傳原本會選的那瓶（UsePotion 會說還要等幾秒）
                return hp < 0.35f ? Ready("hp_l") ?? Ready("hp_s") ?? Have("hp_l") ?? Have("hp_s") : Ready("hp_s") ?? Ready("hp_l") ?? Have("hp_s") ?? Have("hp_l");
            }
            return Have(id);
        }

        /// <summary>喝水手勢：比「🤙」（拇指＋小指，像拿瓶子喝）維持一下 → 依血量／MP 自動選一瓶</summary>
        /// <summary>法術對撞時有沒有「維持手勢」：手還留在鏡頭前（沒有握拳），或手指按著螢幕</summary>
        bool clashPrevHold;
        bool SpellHoldNow()
        {
            if (Input.touchCount > 0 || Input.GetMouseButton(0)) return true;
            return Hand != null && Hand.HandVisible && Hand.Current != HandGesture.Shape.None && Hand.Current != HandGesture.Shape.Fist;
        }

        void ItemByGesture(HandGesture.Shape selected)
        {
            if (selected != HandGesture.Shape.Call || !ItemsUsable || Me.charging != null) return;
            var c = PickItem("auto");
            if (c == null) { Say("背包裡沒有藥水了（到道具店買）", 1.5f); return; }
            Say($"🤙 {c.name}", 1f);
            UseConsumable(c);
        }

        bool scrollRequested;

        // ---------------------------------------------------------------- 法師的魔力盾（開關）：說「魔力盾 開／關」，再比 3 確認
        static readonly string[] CoatWords = { "魔力盾開", "魔力盾關", "開魔力盾", "關魔力盾" };
        /// <summary>說了「魔力盾 開」（+1）／「關」（−1），等比 3 確認；0＝沒有</summary>
        int coatPending; float coatPendingUntil, coatHeardAt = -99f;
        public const float CoatConfirmTime = 6f;

        void CoatByVoice(string text)
        {
            if (myClass != "mage" || Me == null || string.IsNullOrEmpty(text)) return;
            string t = text.Replace(" ", "").Replace("　", "");
            if (!t.Contains("魔力盾") && !t.Contains("魔力頓") && !t.Contains("魔力顿")) return;
            bool off = t.Contains("關") || t.Contains("关") || t.Contains("取消");
            coatPending = off ? -1 : 1; coatPendingUntil = Time.time + CoatConfirmTime; coatHeardAt = Time.time;
            if (off && !Me.manaCoat) { coatPending = 0; Say("魔力盾本來就是關著的", 1.5f); return; }
            if (!off && Me.manaCoat) { coatPending = 0; Say("魔力盾已經開著了", 1.5f); return; }
            Say(off ? "🛡 比 3 關閉魔力盾" : "🛡 比 3 張開魔力盾（開著時受傷扣 MP，只能用奧術飛彈）", 2.5f);
            Sfx.Play("select", 0.6f, 1.1f);
        }

        /// <summary>每幀：說過「魔力盾 開／關」，6 秒內比 3 就切換</summary>
        void UpdateCoatGesture()
        {
            if (coatPending == 0 || Me == null) return;
            if (Time.time > coatPendingUntil) { coatPending = 0; return; }
            if (Hand == null || !Hand.HandVisible || Hand.Current != HandGesture.Shape.Three) return;
            bool on = coatPending > 0; coatPending = 0;
            Me.manaCoat = on;
            if (on) Me.charging = null;   // 正在唸的法術取消（魔力盾期間只能用奧術飛彈）
            Say(on ? "🛡 魔力盾張開！受到的傷害改扣 MP；只能用奧術飛彈（比 1）" : "魔力盾關閉，可以正常使用法術了", 2.5f);
            Sfx.Play(on ? "charged" : "select", 0.8f, on ? 0.9f : 1.2f); Haptics.Play(Haptics.Kind.Medium);
        }
        /// <summary>回城捲軸的確認視窗開著：戰鬥暫停（敵人、Boss、計時都停），等玩家按「是／否」</summary>
        bool scrollAsk;

        void DrawScrollAsk(float W, float H, int fs, int fsS)
        {
            if (!scrollAsk) return;
            if (battle == null || phase != Phase.Fighting || storyStage == null) { scrollAsk = false; return; }
            GUI.color = new Color(0f, 0f, 0.03f, 0.6f); GUI.DrawTexture(new Rect(0, 0, W, H), Texture2D.whiteTexture); GUI.color = Color.white;
            float cw = W * 0.86f, ch = fs * 9.5f, gap = fs * 0.5f;
            var card = new Rect((W - cw) / 2f, (H - ch) / 2f, cw, ch);
            var col = new Color(1f, 0.8f, 0.4f);
            UiKit.Card(card, 0.97f, col, 1f);
            UiKit.Text(new Rect(card.x + gap, card.y + gap, card.width - gap * 2, fs * 1.6f), "📜 使用回城捲軸？", Mathf.RoundToInt(fs * 1.2f), col, TextAnchor.MiddleCenter, true);
            UiKit.Text(new Rect(card.x + gap, card.y + fs * 2.4f, card.width - gap * 2, fs * 3.6f),
                $"遊戲已暫停。\n回城：帶著這關已經拿到的戰利品回到城鎮（這關不算通關），消耗 1 張回城捲軸（剩 {CarryLeftOf("scroll")} 張）。\n不回城：繼續戰鬥，不消耗。",
                fsS, new Color(0.95f, 0.96f, 1f), TextAnchor.UpperLeft, false, 0.6f);
            float bw = (card.width - gap * 3) / 2f, bh = fs * 2.2f, by = card.yMax - gap - bh;
            if (UiKit.Button(new Rect(card.x + gap, by, bw, bh), "✔ 是，回城", fs, true, new Color(1f, 0.6f, 0.25f)))
            { scrollAsk = false; scrollRequested = true; }   // 畫面繪製中不能結束戰鬥：下一幀在 Update 處理
            if (UiKit.Button(new Rect(card.x + gap * 2 + bw, by, bw, bh), "✖ 否，繼續戰鬥", fs, false, new Color(0.5f, 0.85f, 1f)))
            { scrollAsk = false; Say("繼續戰鬥（回城捲軸沒有消耗）", 1.5f); }
        }

        void DoReturnScroll()
        {
            scrollRequested = false;
            if (battle == null || storyStage == null || CarryLeftOf("scroll") <= 0) return;
            {
                Economy.AddItem("scroll", -1); SpendCarry("scroll");
                int theme = storyStage.theme;
                string loot = GrantLoot("使用回城捲軸", false);
                EndBattle(); ShowSetup();
                storyMapOpen = true; world.OpenTown(theme);
                Say("📜 回到城鎮" + (loot.Length > 0 ? "：" + loot : ""), 4f);
                Sfx.Play("heal", 0.8f);
            }
        }

        void UsePotion(Economy.Consumable c)
        {
            if (!PotionReady(c.id)) { Say($"{c.name}冷卻中（{PotionReadyAt(c.id) - Time.time:0.0} 秒）", 1f); return; }
            if (Me != null && !Me.Alive) { Say("倒下了不能喝藥水（要靠隊友的復活術）", 1.5f); return; }
            Economy.AddItem(c.id, -1); SpendCarry(c.id);
            potionReady[c.id] = Time.time + c.cooldown;
            if (c.hpFrac > 0f) Me.hp = Mathf.Min(Me.maxHp, Me.hp + Me.maxHp * c.hpFrac);
            if (c.mpFlat > 0f) Me.mp = Mathf.Min(Me.maxMp, Me.mp + c.mpFlat);
            floaters.Add(new Floater { text = $"{c.icon} {c.name}", color = new Color(0.5f, 1f, 0.6f), born = Time.time, screen = true });
            Sfx.Play("potion", 0.8f); Sfx.Play("heal", 0.5f);
            if (NetMode && coop) NetSend?.Invoke(new Msg { t = "hp2", hp = Mathf.CeilToInt(Me.hp) });
        }

        /// <summary>把暫存的戰利品放進背包、金幣入帳（背包滿了就寄到信箱，保留 7 天）</summary>
        string GrantLoot(string why, bool say = true)
        {
            FlushSoulDrops();   // 最後一擊（Boss）可能還沒擲
            if (pendingItems.Count == 0 && pendingGold == 0 && pendingSouls.Count == 0 && pendingMats.Count == 0) return "";
            int got = 0, mailed = 0, gold = pendingGold, souls = pendingSouls.Count, mats = pendingMats.Count;
            foreach (var id in pendingMats) Economy.AddItem(id, 1);   // 材料：放進道具欄
            pendingMats.Clear();
            if (souls > 0 && prof != null)
            {
                foreach (var id in pendingSouls) prof.souls[id] = (prof.souls.TryGetValue(id, out int n) ? n : 0) + 1;
                Progress.SaveChar(prof);
            }
            pendingSouls.Clear();
            foreach (var it in pendingItems)
            {
                if (Progress.AddToBagOrMail(it, why)) got++;
                else mailed++;
            }
            Economy.Gold += gold;
            lootLog.AddRange(pendingItems); lootGoldLog += gold;   // 給勝利結算窗格
            string msg = $"🎁 獲得裝備 {got + mailed} 件" + (mailed > 0 ? $"（背包滿了，{mailed} 件寄到 📬 信箱，⚠ {Progress.MailKeepDays} 天內沒領會被刪除）" : "") + $"、💰 {gold}" + (souls > 0 ? $"、💠 精魄 {souls} 個（到「📜 角色」→「🛡 裝備」鑲上）" : "") + (mats > 0 ? $"、🪨 材料 {mats} 個（藥劑師、工匠、鐵匠用）" : "");
            if (say) { Say($"{why}！{msg}", 3f); Sfx.Play("coin", 0.8f); Sfx.Play("charged", 0.5f, 1.2f); }
            pendingItems.Clear(); pendingGold = 0;
            return msg;
        }

        /// <summary>失敗：暫存的戰利品沒了</summary>
        void LoseLoot()
        {
            if (pendingItems.Count == 0 && pendingGold == 0 && pendingSouls.Count == 0 && pendingMats.Count == 0) return;
            Say($"💨 沒有過關，這次的戰利品（裝備 {pendingItems.Count} 件、💰 {pendingGold}" + (pendingSouls.Count > 0 ? $"、💠 精魄 {pendingSouls.Count} 個" : "") + (pendingMats.Count > 0 ? $"、材料 {pendingMats.Count} 個" : "") + "）沒拿到", 4f);
            pendingItems.Clear(); pendingGold = 0; pendingSouls.Clear(); pendingMats.Clear();
        }

        /// <summary>掉裝備（每個敵人最多一件）：小怪約 6%（幸運越高越多），Boss 一定掉一件稀有以上</summary>
        bool TryDrop(bool boss, int minRarity = 0)
        {
            if (prof == null) return false;
            int luk = prof.Total(Stat.Luk);
            float lootMul = (dungeon != null ? Dungeons.LootMul(coop ? 1 + PeerIds.Count : 1) : 1f) * WeatherLootMul;   // 副本：人越多掉寶率越高（最多 ×1.5）；月夜 ×1.5
            if (!boss) lootMul *= ComboLootMul;   // 故事：連殺越高掉寶率越高
            if (!boss && dropRng.NextDouble() > (0.06 + 0.002 * luk) * lootMul) return false;
            int rar = Mathf.Max(minRarity, ItemGen.RollRarity(dropRng, luk * 0.3f, boss ? 2 : 0));
            int ilvl = Mathf.Max(1, prof.level + dropRng.Next(-1, 3) + battle.wave / 10);   // 無盡：物品等級跟著角色等級（越後面的波次略高）
            if (dungeon != null) ilvl = dungeon.level + battle.levelBoost + dropRng.Next(-1, 2);   // 副本：物品等級＝副本等級（普通＋40、困難＋80）
            else if (storyStage != null)
            {
                // 故事：照地區的等級帶掉（熔岩 1～10、森林 11～20、海上 21～30），越後面的關卡越高
                var (lo, hi) = Story.LevelBand(storyStage.theme);
                ilvl = Mathf.Clamp(battle.wave + dropRng.Next(-2, 2), lo, hi) + battle.levelBoost;   // 簡單＝這一章的等級帶（第一章 1～10）；普通＋40、困難＋80
            }
            ItemGen.SetTheme = battle.Theme;   // 主題地圖掉對應的套裝
            ItemGen.ExclusiveSet = SkyDungeon ? "skyweave" : null;   // 天穹航裝：只有天穹飛毯副本掉
            if (CoopRollItem(ref rar, ilvl, battle.Theme)) return true;   // 故事合作：史詩以上由房主擲出來、大家擲骰（SoloBattle.StoryCoop.cs）
            var it = ItemGen.Make(dropRng, ilvl, rar, myClass);
            if (storyStage != null) { var (blo, bhi) = Story.LevelBand(storyStage.theme); it.reqLevel = Mathf.Clamp(it.reqLevel, blo + battle.levelBoost, bhi + battle.levelBoost); }   // 需求等級也在這一章的等級帶裡（簡單第一章 1～10；普通、困難再加難度的等級）
            pendingItems.Add(it);   // 先暫存：過關才拿得到
            floaters.Add(new Floater { text = $"🎁 [{Item.RarityNames[rar]}] {it.name}（過關後獲得）", color = Item.RarityColors[rar], born = Time.time, screen = true });
            Sfx.Play(rar >= 3 ? "win" : "select", rar >= 3 ? 0.7f : 0.8f, 1.2f);
            return true;
        }

        /// <summary>角色畫面（全螢幕）：能力值、技能樹、裝備；有改動就重新套用到戰鬥中的自己</summary>
        void DrawCharacter()
        {
            float W = Screen.width, H = Screen.height;
            var safe = Screen.safeArea;
            float topY = H - safe.yMax, botY = H - safe.y, pad = W * 0.03f;
            GUI.color = new Color(0f, 0f, 0f, 0.6f); GUI.DrawTexture(new Rect(0, 0, W, H), Texture2D.whiteTexture); GUI.color = Color.white;
            int fs = UiKit.BaseFont;
            float bh = fs * 2.2f;
            var p = Progress.Char(myClass);
            var r = new Rect(pad, topY + pad, W - pad * 2, botY - topY - pad * 3 - bh);
            if (charPanel.SetSkill == null)
            {
                // 裝備分頁的技能欄（CharacterPanel.DrawSkillSlots）
                charPanel.Loadout = () => myLoadout;
                charPanel.PetTown = () => phase != Phase.Fighting && storyMapOpen ? Mathf.Clamp(world.town, 0, 4) : -1;   // 寵物頁：在城鎮才能買誘餌、飼料
                charPanel.PetsEditable = () => phase != Phase.Fighting;
                charPanel.SkillChoices = () => SetupSkills;
                charPanel.IsAdvSkill = Advanced.IsAdvSkill;
                charPanel.Slots = () => (BaseNeed, AdvSlot);
                charPanel.SkillsEditable = () => phase == Phase.Setup;
                charPanel.ShowSkillInfo = id => infoSkill = id;
                charPanel.SetSkill = (id, on) =>
                {
                    if (!on) myLoadout.Remove(id);
                    else if (BaseCount >= BaseNeed) return "技能欄滿了：先點一個已裝上的技能卸下，再裝新的";
                    else myLoadout.Add(id);
                    SaveChoices(); PlayerPrefs.Save();
                    return null;
                };
            }
            bool infoUp = infoSkill != null && Skills.All.ContainsKey(infoSkill);
            if (infoUp) GUI.enabled = false;   // 說明視窗開著：底下的角色畫面不能按
            bool panelChanged = charPanel.Draw(r, p);
            GUI.enabled = true;
            if (panelChanged && battle != null && endless && phase != Phase.Setup)
            {
                var ids = new List<string>(); foreach (var s in Me.loadout) ids.Add(s.id);
                p.ApplyTo(Me, Skills.Classes[myClass], ids);
                ReapplyBuffPotions();   // 數值重算了：還有效的強化藥劑加回去
            }
            if (UiKit.Button(new Rect(W * 0.25f, botY - pad - bh, W * 0.5f, bh), phase == Phase.Setup ? "完成" : (coop ? "回到戰鬥" : "回到戰鬥（暫停中）"), fs, true, new Color(0.5f, 0.8f, 1f)))
            { charOpen = false; Progress.SaveChar(p); if (phase == Phase.Setup) FixLoadout(); }
            if (infoSkill != null && Skills.All.ContainsKey(infoSkill)) DrawSkillInfo();   // 技能欄長按：技能說明疊在角色畫面上
        }

        // ---------------------------------------------------------------- 故事模式（劇本：Resources/story.txt，格式見 STORY_FORMAT.md）
        StoryStage storyStage, pendingStage;      // 正在玩的關卡
        bool storyMapOpen; int storyChapter;
        List<StoryLine> dlg; int dlgIdx; Action dlgDone;   // 對話中

        void ShowDialogue(List<StoryLine> lines, Action done)
        {
            if (lines == null || lines.Count == 0) { done?.Invoke(); return; }
            dlg = lines; dlgIdx = 0; dlgDone = done; ResetVn();
        }

        void EndDialogue() { var d = dlgDone; dlg = null; dlgDone = null; d?.Invoke(); }

        // ---------------------------------------------------------------- 轉職試煉（職業工會）：海上礁石第 27～30 波，敵人更硬更痛、不能用道具
        bool IsTrial => storyStage != null && storyStage.id == "trial";

        void StartTrial()
        {
            int tth = Battle.ThemeOf(Advanced.TrialLastWave);
            var st = new StoryStage { id = "trial", title = "⚔ 轉職試煉", theme = tth, fromWave = Advanced.TrialFirstWave - 10 * tth, toWave = Advanced.TrialLastWave - 10 * tth, xp = 400, desc = WorldUI.TrialText };
            st.before.Add(new StoryLine { speaker = "公會長", tag = "guild", text = "新的道路先從這場試煉開始。地點在海上礁石，敵人更強，不能使用藥水。" });
            st.before.Add(new StoryLine { speaker = "公會長", tag = "guild", text = "撐過四波，打倒最後的深海巨妖。考的不是逞強，是危急時，你願意替誰留一條退路。" });
            st.after.Add(new StoryLine { speaker = "公會長", tag = "guild", text = "我看見你的答案了。回工會選擇進階職業吧；選定便不能更換，往後要守護誰，由你決定。" });
            storyMapOpen = false; storyStage = st;
            ShowDialogue(st.before, StartStageBattle);
        }

        /// <summary>點地圖上的關卡：開場對話 → 開打</summary>
        void StartStory(StoryStage st)
        {
            storyMapOpen = false; storyStage = st; storyGoalsDone = 0;
            // 故事只自動播一次；看過了直接開打（要看就在關卡說明按「📖 看故事」）
            if (Story.IsSeen(st.id)) { StartStageBattle(); return; }
            Story.MarkSeen(st.id);
            StoryVideo.Play(StoryVideo.For(st.id, true), () => ShowDialogue(st.before, StartStageBattle));   // 有劇情影片就先播影片，再接對話
        }

        /// <summary>開打副本：第一次（單人）先播開場故事；連線時大家同時開打（故事看說明裡的「看故事」）</summary>
        void StartDungeonRun(DungeonDef d, bool coopMode)
        {
            if (d == null) return;
            storyMapOpen = false; storyStage = null;
            if (d.labMode != null && !coopMode)
            {
                // 玩法實驗室：整個副本用一種故事玩法打（臨時的故事關卡：主題、波次照副本的第一個地點）
                var r0 = d.rooms.Count > 0 ? d.rooms[0] : null;
                int wv = r0 != null ? Mathf.Max(1, r0.wave) : 1, th = r0 != null ? d.ThemeOf(r0) : 0, local = (wv - 1) % 10 + 1;
                var lst = new StoryStage { id = "lab:" + d.id, title = d.name, theme = th, fromWave = local, toWave = Mathf.Min(10, local + 2), xp = 50, mode = d.labMode, desc = d.desc ?? "" };
                lst.before.AddRange(d.before); lst.after.AddRange(d.after);
                storyStage = lst; storyGoalsDone = 0;
                StartStageBattle();
                return;
            }
            void Go()
            {
                if (!coopMode && GateArea(Go)) return;
                pendingDungeon = d;
                // 副本大地圖（使用者要求：副本改成像翠蔭迷林那樣，在一張大地圖上探索打怪；飛毯副本不改）
                if (DungeonExploreOk(d, coopMode)) { pendingExplore = new ExploreRun(DungeonMaze.Build(d)); ExploreFx.Prefetch(); }
                StartBossBattle(coopMode, true);
            }
            if (d.id == TrapGallery.Id) { Story.MarkSeen("dg:"+d.id); Go(); return; }
            if (d.IsChapter) { ChapterIntro(d, Go); return; }   // 第一大關：開場影片＋劇情（有存檔就直接回到脫出點）
            string introKey = d.id == "castle_test" ? "dg:castle_test@2" : "dg:" + d.id;   // 月影古堡的開場劇情改過（使用者要求加劇情）：看過舊版的也再播一次
            if (!coopMode && !Story.IsSeen(introKey))
            {
                Story.MarkSeen(introKey); Story.MarkSeen("dg:" + d.id);
                var vclip = StoryVideo.ForDungeonIntro(d.id);   // 有開場影片就先播（影片已經演過開場台詞，就不再跳對話）
                StoryVideo.Play(vclip, () => ShowDialogue(vclip != null ? new List<StoryLine>() : d.before, Go));
            }
            else { Go(); Ticker(d.before); }   // 連線（或看過開場）：開場白改成戰鬥中的字幕卡，大家都看得到
        }

        /// <summary>重看副本的故事（開場＋通關過的結尾）</summary>
        void WatchDungeonStory(DungeonDef d)
        {
            // 重看：開場影片 → 開場對話 →（通關過）結局影片 → 結局對話；影片演過的台詞不再跳對話；可以長按跳過
            var vclip = StoryVideo.ForDungeonIntro(d.id);
            bool cleared = Dungeons.IsCleared(d.id);
            var eclip = cleared ? StoryVideo.ForDungeonEnd(d.id) : null;
            StoryVideo.Play(vclip, () => ShowDialogue(vclip != null ? new List<StoryLine>() : d.before, () =>
            {
                if (cleared) StoryVideo.Play(eclip, () => ShowDialogue(eclip != null ? new List<StoryLine>() : d.after, null), true);
            }), true);
        }

        /// <summary>重看故事：開場＋（通關過的）結尾，看完回到地圖</summary>
        void WatchStory(StoryStage st)
        {
            // 影片（開場）→ 開場對話 →（通關過）影片（結局）→ 結尾對話
            bool cleared = Story.IsCleared(st.id);
            StoryVideo.Play(StoryVideo.For(st.id, true), () => ShowDialogue(st.before, () =>
            {
                if (cleared) StoryVideo.Play(StoryVideo.For(st.id, false), () => ShowDialogue(st.after, null), true);
            }), true);   // 重看可以長按跳過
        }

        void StartStageBattle()
        {
            if (storyStage == null) return;
            if (GateArea(StartStageBattle)) return;   // 先重新放置場地
            if (StoryMazeMode(storyStage)) { StartStoryMaze(); return; }   // 探索、護送玩法：小地圖（SoloBattle.StoryModes.cs）
            pendingStage = storyStage;
            StartBossBattle(false, true);
            pendingStage = null;
            Say($"📖 {storyStage.title}" + (myClass == Skills.Novice && SmallArenaStage(storyStage.id) ? "\n🪵 近的敵人：手掌在鏡頭前橫劃一下用木棍敲；遠的：唸「投石」→ 握拳再張開" : ""), myClass == Skills.Novice ? 6f : 3f);
        }

        StoryStage NextStage(StoryStage st)
        {
            bool found = false;
            foreach (var s in Story.AllStages()) { if (found) return s; if (s == st) found = true; }
            return null;
        }

        /// <summary>故事模式：大地圖與城鎮（WorldUI）</summary>
        readonly WorldUI world = new WorldUI();

        void DrawStoryMap()
        {
            if (world.OnStartStage == null)
            {
                world.OnStartStage = st => { OpenPrep(st.title, true, null, () => { storyMapOpen = false; StartStory(st); }); prepStage = IsGuideStage(st) ? null : st; };   // 先整備再出發（可以邀請隊友一起打）
                world.OnWatchStory = WatchStory;
                world.OnStartDungeon = d => OpenPrep("🏰 " + d.name, true, null, () => StartDungeonRun(d, false));
                world.ChapterResumeInfo = ChapterSaveInfo; world.OnChapterResume = ChapterResumeFromWarp;   // 傳送陣：回到第一大關的脫出點
                world.OnStartExplore = () => OpenPrep("🌿 故事探索：翠蔭迷林", true, null, StartExplore);
                world.OnWatchDungeon = WatchDungeonStory;
                world.OnBack = () => storyMapOpen = false;
                world.OnCharacter = () => charOpen = true;
                world.OnStartTrial = () => OpenPrep("⚔ 轉職試煉", true, "轉職試煉不能使用道具", StartTrial);
                world.OnAdvPick = id =>
                {
                    // 30 級：選進階職業 → 自己職業的專業試煉（更難）；換職業＝兩關重來
                    var p = Progress.Char(myClass); var a = Advanced.Get(id);
                    if (p.cls == Skills.Novice || a == null || a.baseCls != p.cls || p.adv != null) return;
                    if (p.advPick != id) { p.advPick = id; p.advProPassed = false; p.trialPassed = false; Progress.SaveChar(p); }
                    if (!p.advProPassed) StartAdvProTrial();
                };
                world.OnJobChange = JobChange;
                world.NpcQuestLabel = NoviceQuestLabel;
                world.OnNpcQuest = n => NoviceQuestTalk(n);
                world.OnJobTrial = StartJobTrial; world.OnJobTrialPick = PickJobTrial;
                world.JobTrialNames = JobTrialNames; world.JobTrialDesc = JobTrialDesc;
                WireVillage();
            }
            if (prepGo == null && phase == Phase.Setup && !NetMode) enemyClass = "story";   // 在村子裡（整備取消了也一樣）：回到故事模式
            world.Draw(Progress.Char(myClass));
        }

        // ---------------------------------------------------------------- 可走動的 3D 城鎮
        readonly TownWalk townWalk = new TownWalk();
        static readonly List<string> NoSkills = new List<string>();
        bool speechTown;   // 語音辨識目前是用在城鎮（聽招呼語）還是戰鬥（聽技能名稱）

        /// <summary>正在城鎮裡走動（可以打招呼）</summary>
        bool TownWalking => world.Walking && dlg == null && !charOpen && storyMapOpen;
        float townWaveT;
        /// <summary>在城鎮／世界地圖（不是戰鬥）：沒有場地範圍</summary>
        public bool InTown => storyMapOpen && phase != Phase.Fighting;
        /// <summary>有視窗蓋在畫面上（整備、角色、地圖／村子、對話、技能說明、劇情影片、勝利結算）：GameRoot 的場地警告不要再疊上去</summary>
        public bool OverlayOpen => charOpen || storyMapOpen || dlg != null || prepGo != null || infoSkill != null || StoryVideo.Active || phase == Phase.Over;
        /// <summary>現在該播的背景音樂：戰鬥中＝依地圖主題（Boss 在場＝Boss 曲）；結算＝安靜；其他（城鎮、選單）＝城鎮曲</summary>
        public string MusicTrack => StoryVideo.Playing ? TownTrack   // 播劇情影片：整支用同一首城鎮曲（壓低音量，旁白聽得清楚）
            : phase == Phase.Over ? null   // 結算：勝利／失敗短曲另外播（Music.Jingle）
            : phase == Phase.Fighting && battle != null ? FightTrack
            : world != null && world.screen == WorldUI.Screen.Map ? "worldmap" : TownTrack;
        /// <summary>城鎮曲：炎之里、森之里、潮騷港、赤砂城、風沙驛各一首</summary>
        string TownTrack => "town_" + Mathf.Clamp(world != null ? world.town : 0, 0, 4);
        /// <summary>戰鬥曲：無盡塔、世界王、練習類各一首；其他每章、每個副本、故事探索各一首，Boss 戰是同一首的 Boss 版</summary>
        string FightTrack => towerRun ? "tower"
            : worldBossId != null ? "worldboss"
            : daily != null || dummyMode || classTrial != null || tutorial || IsTrial || IsJobTrial ? "practice"
            : Music.TrackFor(dungeon != null ? dungeon.id : NetMode && netDungeon ? netDungeonId : null, exploreRun != null, battle.Theme, bossMode && En.Alive);

        void UpdateTownWalk()
        {
            if (world.Walk == null)
            {
                world.Walk = townWalk;
                townWalk.OnGreet = GreetNpc;
                townWalk.OnExit = th => { world.OpenGate(th); Sfx.Play("select", 0.7f); };
                townWalk.OnWarp = () => { world.OpenWarp(); Sfx.Play("summon", 0.6f); };
            }
            world.Cam = cam;
            bool want = storyMapOpen && phase == Phase.Setup && world.walkMode && world.screen != WorldUI.Screen.Map && cam != null;
            if (want && (!townWalk.Active || townWalk.Town != world.town)) townWalk.Enter(world.town, cam, cam.transform.position.y - 1.4f);
            else if (!want && townWalk.Active) townWalk.Leave();
            if (!townWalk.Active) return;
            UpdateTownPet();   // 出戰的寵物在城鎮裡跟著走（SoloBattle.Pets.cs）
            if (TownWalking) townWalk.Update(cam, Mathf.Min(Time.deltaTime, 0.1f), world.PadLive && world.DashHeld, world.PadLive ? world.PadMove : Vector2.zero, world.PadLive ? world.PadTurn : 0f);
            // 揮手打招呼：居民在面前時，張開手掌舉在鏡頭前 0.5 秒
            bool palm = TownWalking && Hand != null && Hand.HandVisible && Hand.Current == HandGesture.Shape.Open;
            townWaveT = palm ? townWaveT + Time.deltaTime : 0f;
            if (townWaveT >= 0.5f && townWalk.Near != null) { townWaveT = -1.5f; townWalk.Greet(); }
            world.SpeechNote = !UseSpeech ? "這支手機沒有語音辨識：走近居民，舉起手掌揮一揮就能聊天" : speech.Running ? null : $"語音：{speech.Status}";
        }

        bool speechCalib, speechChant;
        void OnSpeechText(string text)
        {
            if (VoiceCalib.Open) { VoiceCalib.Heard(text); return; }
            if (phase == Phase.Fighting && battle != null) { if (scrollAsk) return; if (ExDialogSpeech(text)) return; if (MapModeSpeech(text)) return; if (ClassTrialSpeech(text)) return; if (RoomEventSpeech(text)) { DungeonSpeech(text); return; } DungeonSpeech(text); if (PotionByVoice(text)) return; ItemByVoice(text); CoatByVoice(text); return; }   // 回城確認中：暫停，不聽指令
            if (!TownWalking) return;
            if (Greeting.Find(text) != null) { world.Heard = text; world.HeardAt = Time.time; }
            townWalk.Heard(text);
        }

        /// <summary>打招呼：居民說完自己的話；店員說完打開設施</summary>
        void GreetNpc(TownWalk.Npc n)
        {
            if (NoviceQuestTalk(n.name)) return;   // 初心者：居民教招式的任務（SoloBattle.NoviceQuests.cs）
            var lines = new List<StoryLine>();
            int k = n.lines.Length;
            for (int i = 0; i < k; i++) lines.Add(new StoryLine { speaker = n.name, tag = "npc", text = n.lines[(n.lineAt + i) % k] });
            n.lineAt = (n.lineAt + 1) % Mathf.Max(1, k);
            Sfx.Play("talk", 0.7f); Haptics.Play(Haptics.Kind.Light);
            string opens = n.opens; bool tshop = WorldUI.IsTrialShopNpc(n.name);   // 凪：聊完打開試煉商店
            ShowDialogue(lines, () => { if (tshop) world.OpenTrialShop(); else if (opens != null) world.OpenFacility(opens); });
        }

        // 對話介面：SoloBattle.VnDialogue.cs（《永遠的7日之都》風格）

        int NetModeCode => coop ? (netStory ? 4 : netDungeon ? 3 : netEndless ? 2 : 1) : 0;
        /// <summary>首頁直接選模式（例如「🏰 副本」）：0 對戰、1 合作 Boss、2 無盡合作、3 副本</summary>
        public void PresetNetMode(int mi) { coop = mi >= 1; netEndless = mi == 2; netDungeon = mi == 3; netStory = mi == 4; localReady = false; }
        BossRig bossRig; BossAI bossAi; GameObject slamGo, slamFanGo;
        /// <summary>月影古堡的首領（魔劍士惡靈）：2D 圖（3D 的 bossRig 照樣在、縮到看不見，只用來帶位置與原本的流程）</summary>
        GameObject bossSpriteRoot; SpriteEnemyView bossSprite;
        VolcanoScene volcano;   // 無盡模式第 1～10 波的熔岩火山場景
        ForestScene forest;     // 第 11～20 波的森林場景
        SeaScene sea;           // 第 21～30 波的海上礁石場景
        ArenaScene arenaScene;  // 第 31～40 波的角鬥場（第 4 章）
        CanyonScene canyon;     // 第 41～50 波的黃土山道（第 5 章）
        readonly Dictionary<Fighter, MinionRig> minionGo = new Dictionary<Fighter, MinionRig>();
        readonly Dictionary<Fighter, float> minionLastHp = new Dictionary<Fighter, float>();
        readonly HashSet<Fighter> minionWinding = new HashSet<Fighter>(), esWinding = new HashSet<Fighter>();
        readonly Dictionary<Fighter, GameObject> minionWarn = new Dictionary<Fighter, GameObject>();   // 近身重擊預備的紅色扇形
        /// <summary>第二～五章的 x-4、x-5（不是 Boss 關）：這一章的特殊敵人；其他關卡 −1</summary>
        public static int SpecialKindOfStage(StoryStage st)
        {
            if (st == null || st.HasBoss) return -1;
            var a = (st.id ?? "").Split('-');
            if (a.Length != 2 || !int.TryParse(a[0], out var ch) || !int.TryParse(a[1], out var no)) return -1;
            return no == 4 || no == 5 ? Battle.SpecialKindOfChapter(ch) : -1;
        }
        static readonly Dictionary<float, Mesh> fanMeshes = new Dictionary<float, Mesh>();
        /// <summary>地上的扇形（半徑 1、朝 +Z、左右各 half 度（預設 Battle.MeleeFanHalf；180＝整圈）；兩面都看得到）</summary>
        static Mesh FanMesh(float half = Battle.MeleeFanHalf)
        {
            if (fanMeshes.TryGetValue(half, out var fanMesh) && fanMesh != null) return fanMesh;
            int seg = Mathf.Max(24, Mathf.CeilToInt(half / 4f));
            var v = new Vector3[seg + 2]; v[0] = Vector3.zero;
            for (int i = 0; i <= seg; i++)
            {
                float a = Mathf.Deg2Rad * Mathf.Lerp(-half, half, i / (float)seg);
                v[i + 1] = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
            }
            var t = new int[seg * 6];
            for (int i = 0; i < seg; i++)
            {
                t[i * 6] = 0; t[i * 6 + 1] = i + 1; t[i * 6 + 2] = i + 2;
                t[i * 6 + 3] = 0; t[i * 6 + 4] = i + 2; t[i * 6 + 5] = i + 1;
            }
            fanMesh = new Mesh { name = "MinionFan", vertices = v, triangles = t };
            fanMesh.RecalculateNormals(); fanMesh.RecalculateBounds();
            fanMeshes[half] = fanMesh;
            return fanMesh;
        }
        readonly Dictionary<Fighter, GameObject> aimLines = new Dictionary<Fighter, GameObject>();   // （已不用：狙擊手改成射出後才畫紅線）
        readonly Dictionary<Projectile, GameObject> projLine = new Dictionary<Projectile, GameObject>();   // 敵人已放出的攻擊：飛行路線紅線
        readonly Dictionary<Battle.Lane, GameObject> laneGo = new Dictionary<Battle.Lane, GameObject>();   // 藤蔓／衝刺路線
        string bossWindup, bossChargingId; float nextBossState, lastBossHp;
        public const int BossHpSolo = 200;   // 合作時再乘上人數倍率（每多一人 +30%）
        Fighter Ally => battle?.ally;

        // 電腦難度：0 簡單、1 普通、2 困難（電腦出招慢／瞄得不準／少防禦，玩家受到的傷害也打折）
        int difficulty = 1;
        static readonly string[] DifficultyNames = { "簡單", "普通", "困難" };
        /// <summary>故事關卡、副本的難度＝等級：普通＝簡單再加 40 級、困難＝再加 80 級（敵人、掉落裝備照加的等級變強；其他設定和簡單一樣）。簡單全破才開普通、普通全破才開困難</summary>
        public const int LevelPerDifficulty = 40;
        public static int LevelBoostFor(int d) => Mathf.Clamp(d, 0, 2) * LevelPerDifficulty;
        /// <summary>難度的獎勵倍率（經驗、金幣）：普通 ×1.5、困難 ×2</summary>
        public static float RewardMulFor(int d) => 1f + 0.5f * Mathf.Clamp(d, 0, 2);
        /// <summary>這一場是「難度＝等級」的模式（故事關卡、副本；轉職試煉除外）</summary>
        bool LevelDifficulty => (pendingStage != null && pendingStage.id != "trial") || dungeon != null || exploreRun != null;
        static float DamageTakenFor(int d) => d == 0 ? 0.5f : d == 1 ? 0.75f : 1f;
        /// <summary>故事關卡、副本的受傷倍率（使用者要求）：簡單 0.7、普通 0.9、困難 1.0</summary>
        public static float StoryTakenFor(int d) => d <= 0 ? 0.7f : d == 1 ? 0.9f : 1f;
        /// <summary>故事各章的 Boss：血量（簡單難度、1 人）、攻擊倍率（第一章＝1）</summary>
        // ---------------------------------------------------------------- 無盡塔：每次 5 波、6m×6m 場地
        public const int TowerBlock = 5;
        public const float TowerArena = 6f;
        bool towerRun, towerRestart; int towerFrom = 1;
        /// <summary>無盡塔已經通過幾段（每段 5 波）：下一次從第 段數×5＋1 波開始</summary>
        int TowerBlocks
        {
            get { try { return PlayerPrefs.GetInt(CharacterSlots.Key("sd_tower_blocks"), 0); } catch { return 0; } }
            set { try { PlayerPrefs.SetInt(CharacterSlots.Key("sd_tower_blocks"), value); PlayerPrefs.Save(); } catch { } }
        }
        /// <summary>故事 1-1～1-3 的敵人血量、傷害倍率（新手關調低）</summary>
        public const float EarlyStageMul = 0.6f;
        public static readonly float[] StoryBossHp = { 800f, 1600f, 2500f, 7000f, 11000f }, StoryBossDmg = { 1f, 1.5f, 2f, 5f, 6f };   // Boss 照舊（使用者：Boss 先不用調整）   // 第四、五章 Boss 血量 5000／8000 → 7000／11000（使用者回報成長太弱：原本第四章 Boss 和第三章一樣硬）   // 第四、五章 ×2（使用者要求：劍仙打起來太輕鬆）
        public const float LateDmgMul = 1.5f;
        public const float LateMinionDmgMul = 1.5f;
        /// <summary>故事各章小怪的傷害倍率（第一章不用；第二章起取代疊加的倍率）：忍者簡單難度約 7 下倒</summary>
        public const int StoryExtraPerWave = 3;
        public static readonly float[] StoryMinionDmg = { 1f, 1.9f, 2.8f, 3.8f, 4.8f };   // 攤平：原本 1／2.9／3.4／8／8.5，換章時傷害突然 ×2～3   // 第三章 2.2 → 3.4（原本比第二章還不痛）
        /// <summary>
        /// 故事各章小怪的血量倍率（使用者回報「從第二章開始敵人的成長曲線太弱」）：
        ///   以前第二、三章 ×2，第四、五章 ×1 → 第四章的小怪反而比第三章好打。現在每章往上，
        ///   同一章裡每往後一波再 +StageHpGrowth（第 9 波約 +32%），章與章之間接得起來。
        ///   以推薦等級的玩家算「打倒一隻要花的力氣」（第一章≈1）：第二章 2.0→2.7、第三章 2.8→3.7、第四章 3.9→5.2、第五章 5.2→7.0。
        /// </summary>
        /// <summary>副本比同等級的故事關卡強多少（使用者要求 ×2；小怪與 Boss 都是）</summary>
        public const float DungeonVsStory = 2f;
        /// <summary>副本的一個地點（波次 w）：小怪、Boss＝同等級的故事關卡 × DungeonVsStory（人數倍率照舊另外乘）</summary>
        void ApplyDungeonStrength(int w)
        {
            if (battle == null) return;
            ApplyEquivalentStrength(Mathf.Max(1, w), Mathf.Clamp((Mathf.Max(1, w) - 1) / 10, 0, StoryMinionHp.Length - 1), dungeon != null && dungeon.StoryStrength ? 1f : DungeonVsStory);   // 故事的探索／護送小地圖：跟故事關卡一樣強（不 ×2）
        }

        /// <summary>
        /// 照「同等級」設定敵人強度：w＝這一關在簡單難度的波次，加上難度的等級（普通 +40、困難 +80）就是等效波次，
        /// 用等效波次那一章、那個位置的小怪與 Boss 倍率（第五章以後停在第五章，等級照樣往上長）。
        /// 例：普通第一章（等效 41～50 波）＝簡單第五章。Boss 已經跳過的等級不再重複加（bossBoostOverride）。
        /// sceneCh＝場景的章節（算 Boss 跳過了幾級用）；mul＝額外倍率（副本 ×2）
        /// </summary>
        void ApplyEquivalentStrength(int w, int sceneCh, float mul)
        {
            int last = StoryMinionHp.Length - 1;
            int weq = Mathf.Max(1, w + battle.levelBoost);
            int sc = Mathf.Clamp((weq - 1) / 10, 0, last), pos = weq > (last + 1) * 10 ? 10 : (weq - 1) % 10 + 1;
            battle.enemyHpMul = (sc >= 1 ? StoryMinionHpOf(sc, pos) : 1f) * mul;
            battle.enemyDmgMul = (sc >= 1 ? StoryMinionDmg[sc] : 1f) * mul;
            // Boss：照那一章的故事 Boss（第二章起 ×1.3、第三章起傷害 ×1.5、第三章 ×2）
            battle.storyBossHp = StoryBossHp[sc] * (sc >= 1 ? LateBossMul : 1f) * (sc == 2 ? 2f : 1f) * mul;
            battle.storyBossDmg = StoryBossDmg[sc] * (sc >= 2 ? LateDmgMul : 1f) * (sc == 2 ? 2f : 1f) * (sc >= 1 ? LateBossMul : 1f) * mul;
            battle.bossHpMul = 1f;
            battle.bossBoostOverride = Mathf.Max(0, battle.levelBoost - 10 * Mathf.Max(0, sc - Mathf.Clamp(sceneCh, 0, last)));
        }
        public static readonly float[] StoryMinionHp = { 1f, 2f, 2.5f, 3.2f, 4f };   // 照舊（使用者回報血少的職業打同級敵人幾乎秒殺：血量不再降）
        public const float StageHpGrowth = 0.04f;
        public static float StoryMinionHpOf(int theme, int fromWave) => StoryMinionHp[Mathf.Clamp(theme, 0, StoryMinionHp.Length - 1)] * (1f + StageHpGrowth * Mathf.Clamp(fromWave - 1, 0, 9));   // 第四章 4 → 8、第五章 4.25 → 8.5（使用者要求：再 ×2）
        /// <summary>故事敵人的命中率（使用者要求）：第一章 0%，之後每章 +5%；普通再 +35%、困難再 +60%</summary>
        /// <summary>Boss 的命中率額外 +30%（使用者要求）</summary>
        public const float BossAccuracyBonus = 0.30f;
        public static float StoryEnemyAccuracy(int theme, int difficulty) => 0.05f * Mathf.Max(0, theme) + (difficulty >= 2 ? 0.60f : difficulty == 1 ? 0.35f : 0f);   // 第二章以後：小怪（不含 Boss）的傷害再 ×1.5（輪次出怪、數量變少的補償）
        static float BossHpFor(int d) => d == 0 ? 0.7f : d == 1 ? 0.85f : 1f;

        // 語音詠唱：唸出咒語就開始詠唱（本機比對自己錄的樣本）
        readonly MicInput mic = new MicInput();
        SpeechInput speech;               // 手機內建語音辨識：直接唸技能名稱（不用錄音）；不支援時改用錄音比對
        bool UseSpeech => speech != null && speech.Supported;
        VoiceTemplates voice;
        bool voiceOn;
        string recordingSkill;            // 正在錄哪個技能的咒語樣本
        string heard = ""; float heardUntil;

        Camera cam;
        PlayArea area;
        Material mat;
        Battle battle;
        EnemyAI ai;

        // 選擇（存在 PlayerPrefs）
        string myClass, enemyClass;           // enemyClass = "random" 或職業 id
        readonly List<string> myLoadout = new List<string>();
        string enemyClassUsed;

        // 顯示物件
        GameObject enemyShield;
        CharacterRig enemyRig;            // 敵人外觀（依職業造型，會走路、詠唱、被打中、倒地）
        Vector3 lastEnemyFeet; float lastEnemyHp; bool enemyDeadShown;
        ChargeFx myChargeFx, enemyChargeFx;   // 詠唱光效（依職業）
        SkillDef myFxSkill, enemyFxSkill;
        bool dummyMode;                   // 木頭人練習：不會動、不會攻擊、打不死，統計傷害
        float dummyDamage; int dummyHits;
        readonly Dictionary<Projectile, GameObject> projGo = new Dictionary<Projectile, GameObject>();
        readonly Dictionary<Trap, GameObject> trapGo = new Dictionary<Trap, GameObject>();
        readonly Dictionary<BurnZone, GameObject> burnGo = new Dictionary<BurnZone, GameObject>();
        // 攻擊預警：敵人蓄力時地上的紅線、隕石落點的紅圈
        GameObject warnLine; readonly Dictionary<Projectile, GameObject> landGo = new Dictionary<Projectile, GameObject>();
        // 身體閃避：站立時手機高度（基準）、最近的位置（判斷快速側跨）
        float standY = -1f, nextDodgeOk;
        readonly Queue<KeyValuePair<float, Vector3>> moveHist = new Queue<KeyValuePair<float, Vector3>>();
        public const float CrouchDrop = 0.32f, SidestepDist = 0.55f, SidestepWindow = 0.35f, DodgeTime = 0.35f, DodgeCooldown = 1.8f;
        class Floater { public Vector3 posMap; public string text,iconId; public Color color; public float born; public bool screen; }
        readonly List<Floater> floaters = new List<Floater>();
        string message = ""; float messageUntil;
        float incomingFlash, hitFlash;
        // 打擊感：畫面震動（像素）、命中停頓（重擊時戰鬥時間停一下下）、蓄滿提示音只響一次
        float shake, hitStopUntil, lastWarn = -9f;
        bool chargeWasFull;
        void Kick(float px, float stop) { shake = Mathf.Max(shake, px); if (!NetMode && stop > 0f) hitStopUntil = Mathf.Max(hitStopUntil, Time.time + stop); }
        static float DmgOf(string text) => text != null && text.StartsWith("-") && float.TryParse(text.Substring(1), out var d) ? d : 0f;
        // AR 追蹤中斷（對著白牆、遮住鏡頭…）：單人練習整場暫停（敵人、法術、判定都停住），恢復後繼續。
        // 只是把鏡頭轉開、看不到敵人時不暫停，敵人照樣從畫面外攻擊。
        bool frozen;
        // 鎖定：敵人出現在我的畫面中才能發射攻擊法術（和雙人模式相同）
        bool enemyOnScreen; Rect enemyRect; float enemyScreenSide;   // enemyScreenSide：敵人在左(<0)／右(>0)
        GUIStyle label, small, button, big, center, iconButton;

        Fighter Me => battle?.player;
        float healSayUntil;   // 補師治療的大字提示：6 秒內只說一次
        Fighter En => battle?.enemy;

        public void Init(Camera camera, PlayArea playArea, Material baseMat)
        {
            cam = camera; area = playArea; mat = baseMat;
            ReadCharacterChoices();
            dailyPick = Mathf.Clamp(PlayerPrefs.GetInt("sd_daily_pick", 0), 0, DailyChallenge.KindCount - 1);
            difficulty = Mathf.Clamp(PlayerPrefs.GetInt("sd_difficulty", 0), 0, 2);
            voiceOn = true;   // 一定要唸技能名稱才能詠唱，語音固定開啟
            voice = VoiceTemplates.Load();
            speech = new SpeechInput();
            speech.OnSkill += OnSpeechSkill;
            speech.OnText += OnSpeechText;
            VoiceAliases.Load = k => PlayerPrefs.GetString(k, "");   // 語音校正的別名：記在手機上（所有角色共用）
            VoiceAliases.Store = (k, v) => { PlayerPrefs.SetString(k, v); PlayerPrefs.Save(); };
            VoiceCalib.Skills = () => SetupSkills;   // 語音校正：學會的技能（VoiceCalib.cs）
            VoiceCalib.Supported = () => UseSpeech;
            // 存檔：每個角色自己一份（CharacterSlots.Key 加上角色欄位的前綴）；倉庫三個角色共用
            Progress.Get = k => PlayerPrefs.GetString(CharacterSlots.Key(k), "");
            Progress.Set = (k, v) => { PlayerPrefs.SetString(CharacterSlots.Key(k), v); PlayerPrefs.Save(); };
            Progress.GetShared = k => PlayerPrefs.GetString(k, "");
            Progress.SetShared = (k, v) => { PlayerPrefs.SetString(k, v); PlayerPrefs.Save(); };
            Story.Get = Progress.Get; Story.Set = Progress.Set;
            Story.Gate = st => st.id == "1-1" && NoviceQuests.StoneLessonPending(Progress.Char(myClass)) ? "先到炎之里找米菈上投石課"
                : st.id == "1-4" && Progress.Char(myClass).cls == Skills.Novice ? "先到職業工會轉職" : null;   // 初心者：1-3 打完要轉職才能打 1-4
            Progress.MarkReady();   // 存檔接好了（之前讀到的空白內容全部丟掉，重新從手機讀）
            LoadLoadout();
            Sfx.Ensure();
        }

        /// <summary>初心者轉職（職業工會選的）：角色換成那個職業，技能換成新職業的預設技能</summary>
        void JobChange(string cls)
        {
            var np = Progress.ChangeJob(cls);
            if (np == null) return;
            myClass = cls; prof = np;
            myLoadout.Clear(); myLoadout.AddRange(Skills.Classes[cls].defaultLoadout); FixLoadout(true);
            SaveChoices(); PlayerPrefs.Save();
            levelLockSaid = false;
            Say($"🎉 轉職成功！你現在是「{Skills.Classes[cls].name}」\n初心者的技能樹與招式保留（角色 → 技能樹 → 🌱 初心者）；新職業的技能點從 {Skills.JobLevel + 1} 級開始，每升一級 1 點", 6f);
            Sfx.Play("levelup", 0.9f); Haptics.Play(Haptics.Kind.Success);
            TryStarterGift(() => StartWalk("smith"));   // 新手指引的最後：小鐵的武器＋500 金幣 → 穿上、到鐵匠鋪強化（SoloBattle.StarterGift.cs）
        }

        /// <summary>讀現在這個角色的職業、對手選擇（換角色時也會叫）</summary>
        void ReadCharacterChoices()
        {
            myClass = PlayerPrefs.GetString(CharacterSlots.Key("sd_my_class"), Skills.Novice);   // 新角色從初心者開始
            if (!Skills.Classes.ContainsKey(myClass) || (myClass != Skills.Novice && Array.IndexOf(Skills.ClassOrder, myClass) < 0)) myClass = Skills.Novice;
            enemyClass = PlayerPrefs.GetString(CharacterSlots.Key("sd_enemy_class"), "story");
        }

        /// <summary>選角色（選角畫面按「進入遊戲」）：之後所有存檔都是這個角色的；記憶體裡的舊角色資料全部丟掉重讀</summary>
        public void UseSlot(int s)
        {
            if (!CharacterSlots.Select(s)) return;
            Progress.ReloadStorage(); Story.ResetCache(); Dungeons.ResetCache(); Economy.ResetCache();
            ReadCharacterChoices();
            prof = null; levelLockSaid = false;
            LoadLoadout(); ResetCarryLeft(); ReloadWalk(); world.ResetWorldMapState();
        }
        /// <summary>選角畫面刪掉了某個角色：如果是正在玩的，放掉（記憶體裡的資料丟掉）。回傳是不是正在玩的</summary>
        public bool CharacterSlotGone(int s)
        {
            if (CharacterSlots.Current >= 0) return false;
            Progress.ReloadStorage(); Story.ResetCache(); Dungeons.ResetCache(); Economy.ResetCache();
            ReadCharacterChoices(); prof = null; LoadLoadout(); ReloadWalk();
            return true;
        }
        /// <summary>現在的角色：名字、職業、等級（首頁顯示）</summary>
        public string CharacterLabel
        {
            get
            {
                if (CharacterSlots.Current < 0) return "";
                var p = Progress.Char(myClass);
                return $"{CharacterSlots.Name(CharacterSlots.Current)}・{(p.Adv != null ? p.Adv.name : Skills.Classes[myClass].name)} Lv{p.level}";
            }
        }

        void LoadLoadout()
        {
            myLoadout.Clear();
            var saved = PlayerPrefs.GetString(CharacterSlots.Key("sd_loadout_" + myClass), "");
            var cls = Skills.Classes[myClass];
            var allowed = AllowedSkills;
            foreach (var raw in saved.Split(','))
            {
                var id = myClass == "archer" && raw == "focus" ? "mindfocus" : raw;   // 舊存檔：獵人的精神集中原本 id 是 "focus"（和牧師的精準聖歌撞名）
                if (Array.IndexOf(allowed, id) >= 0 && !myLoadout.Contains(id)) myLoadout.Add(id);
            }
            if (BaseCount == 0) myLoadout.AddRange(cls.defaultLoadout);   // 沒有存檔：預設技能
            FixLoadout(true);
        }

        void SaveChoices()
        {
            PlayerPrefs.SetString(CharacterSlots.Key("sd_my_class"), myClass);
            PlayerPrefs.SetString(CharacterSlots.Key("sd_enemy_class"), enemyClass);
            PlayerPrefs.SetInt("sd_difficulty", difficulty);
            PlayerPrefs.SetString(CharacterSlots.Key("sd_loadout_" + myClass), string.Join(",", myLoadout));
        }

        public void ShowSetup() { EndBattle(); phase = Phase.Setup; localReady = false; }

        // ================================================================ 雙人：準備 → 開戰
        void SendReady()
        {
            SaveChoices();
            localReady = true;
            NetSend?.Invoke(new Msg { t = "ready", k = myClass, ks = myLoadout.ToArray(), e = NetModeCode, a = Progress.Char(myClass).adv ?? "", g = MyGearCode, hp = MyMaxHp, s = MyAccuracy });
            Say("已準備，等待對手…", 3f);
            TryStartNet();
        }

        void TryStartNet()
        {
            if (!NetMode || !localReady || PeerIds.Count == 0) return;
            if (coop && (netDungeon || netStory)) return;   // 副本、故事合作：等大家到齊、準備好，由房主按「開始」（HostStartDungeon／HostStartStory）
            foreach (var pid in PeerIds) if (!peerInfo.TryGetValue(pid, out var pi) || !pi.ready) return;
            localReady = remoteReady = false;
            foreach (var pi in peerInfo.Values) pi.ready = false;
            foreach (var pid in PeerIds) if (peerInfo[pid].mode != NetModeCode) { Say("大家選的模式不同（對戰／合作打 Boss／無盡），請選一樣的再按準備", 4f); return; }
            if (!coop && PeerIds.Count > 1) { Say($"⚔ 對戰只能兩個人（現在房間有 {PeerIds.Count + 1} 人），請選合作模式", 4f); return; }
            if (coop && netDungeon) StartDungeonRun(Dungeons.Get(netDungeonId), true);
            else if (coop) StartBossBattle(true, netEndless); else StartNetBattle();
        }

        /// <summary>副本隊伍：其他人都準備好了嗎（房主才看這個）</summary>
        bool PartyReady => PeerIds.TrueForAll(pid => peerInfo.TryGetValue(pid, out var pi) && pi.ready && pi.mode == 3);

        /// <summary>房主按「開始副本」：先送自己的職業與技能（隊友畫面上的角色用），再通知大家一起開打</summary>
        void HostStartDungeon()
        {
            if (!NetIsHost || !(coop && netDungeon) || !PartyReady) return;
            var d = Dungeons.Get(netDungeonId);
            if (d == null) return;
            SaveChoices();
            NetSend?.Invoke(new Msg { t = "ready", k = myClass, ks = myLoadout.ToArray(), e = NetModeCode, a = Progress.Char(myClass).adv ?? "", g = MyGearCode, hp = MyMaxHp, s = MyAccuracy });
            NetSend?.Invoke(new Msg { t = "dstart", k = d.id, e = difficulty });
            localReady = remoteReady = false;
            foreach (var pi in peerInfo.Values) pi.ready = false;
            StartDungeonRun(d, true);
        }

        void StartNetBattle()
        {
            EndBattle();
            var ec = Skills.Classes.TryGetValue(remoteClass, out var found) ? found : Skills.Classes["mage"];
            enemyClassUsed = ec.id;
            dummyMode = false;
            EnsureLoadout();
            var me = new Fighter("我", Skills.Classes[myClass], myLoadout, true);
            ApplyProfile(me);   // 故事模式的角色（等級、能力值、技能樹、裝備、進階職業）
            var radv = peerInfo.TryGetValue(PeerIds.Count > 0 ? PeerIds[0] : 0, out var rpi0) ? Advanced.Get(rpi0.adv) : null;
            var en = new Fighter($"對手{(radv != null ? radv.name : ec.name)}", ec, remoteLoadout ?? new string[0], false);
            Advanced.ApplyStats(en, radv);
            if (rpi0 != null && rpi0.maxHp > 0) { en.maxHp = rpi0.maxHp; en.hp = en.maxHp; }
            if (rpi0 != null) en.accuracy = rpi0.acc;   // 對手的命中率（抵掉我的閃避）   // 對手的最大血量（他的等級與裝備，ready 送來）
            en.head = NetEnemyHeadW;
            SyncPlayer(me);
            battle = new Battle(me, en) { remoteEnemy = true };
            battle.OnEvent += OnBattleEvent; battle.OnSlashLine += ShowSlashLine; battle.OnShotWarn += ShowShotLine;
            battle.OnSpawn += p => NetSend?.Invoke(new Msg { t = "cast2", id = p.id, k = p.skill.id, p = p.basePos, d = p.dir, t0 = SharedClock?.Invoke() ?? 0, ok = p.reflected, rad = p.curveAmp, s = p.pathLen });
            battle.OnRemoteBurn += (sk, dmg, at) => NetSend?.Invoke(new Msg { t = "burn2", k = sk.id, dmg = Mathf.RoundToInt(dmg), p = at });
            battle.OnRemoteHit += (sk, dmg, at, id) => NetSend?.Invoke(new Msg { t = "hit2", id = id, k = sk.id, dmg = dmg, p = at, e = battle.LastProcs });
            battle.OnTrapPlaced += t => NetSend?.Invoke(new Msg { t = "trap2", id = t.id, k = t.skill.id, p = t.pos, s = t.armAt - battle.now });
            battle.OnTrapGone += id => NetSend?.Invoke(new Msg { t = "trapgone", id = id });
            battle.OnDispel += (c, r) => NetSend?.Invoke(new Msg { t = "dispel", p = c, rad = r });
            battle.OnSlice += (id, theirs) => NetSend?.Invoke(new Msg { t = "slice", id = id, ok = theirs });
            battle.OnClash += (mine, theirs) => NetSend?.Invoke(new Msg { t = "clash", id = mine, e = theirs });   // 斬擊對撞：法術突破
            // 法術角力：房主算位置與結果，對手送手勢過來
            battle.clashAuthority = NetIsHost;
            battle.OnClashStart += (mine, theirs, t) => NetSend?.Invoke(new Msg { t = "cls", id = mine, e = theirs, s = t });
            battle.OnClashState += t => NetSend?.Invoke(new Msg { t = "clss", s = t });
            battle.OnClashEnd += r => NetSend?.Invoke(new Msg { t = "cle", e = r });
            battle.OnClashPulse += dmg => NetSend?.Invoke(new Msg { t = "clp", e = dmg });
            battle.OnChip += (big, dmg) => NetSend?.Invoke(new Msg { t = "chip", id = big, e = dmg });   // 我的小法球削了對手的法術
            WireAdvNet();
            ai = null;
            if (RemotePlay) { enemyRig = CharacterRig.Create(ec.id, en.adv); if (PeerIds.Count > 0) ApplyPeerGear(enemyRig, PeerIds[0]); }   // 遠端對戰：對手是虛擬角色（進階職業、身上裝備都看得到）
            remoteAnchor = new GameObject("Remote Anchor").transform;
            lastEnemyFeet = en.Feet; lastEnemyHp = en.hp; enemyDeadShown = false;
            enemyShield = Prim(PrimitiveType.Sphere, new Color(0.4f, 0.7f, 1f, 0.25f));
            phase = Phase.Fighting;
            Say($"⚔ 對手：{ec.name}（{string.Join("・", Array.ConvertAll(remoteLoadout ?? new string[0], id => Skills.All.TryGetValue(id, out var sd) ? sd.name : id))}）", 4f);
        }

        /// <summary>選技能畫面：電腦難度（單人、合作打 Boss）</summary>
        void DrawDifficultyRow(ref float y, float pad, float gap, float u, int fsS, float W)
        {
            float lw = W * 0.2f, bw = (W - pad * 2 - lw - gap * 3) / 3f;
            UiKit.Text(new Rect(pad, y, lw, u * 1.1f), "難度", fsS, new Color(1f, 0.9f, 0.6f));
            Color[] cols = { new Color(0.4f, 0.9f, 0.5f), new Color(1f, 0.8f, 0.3f), new Color(1f, 0.35f, 0.35f) };
            for (int i = 0; i < 3; i++)
                if (UiKit.Button(new Rect(pad + lw + gap + i * (bw + gap), y, bw, u * 1.1f), Story.DifficultyOpen(i) ? DifficultyNames[i] : "🔒 " + DifficultyNames[i], fsS, difficulty == i, cols[i], Story.DifficultyOpen(i)))
                { difficulty = i; PlayerPrefs.SetInt("sd_difficulty", difficulty); }
            y += u * 1.1f + gap;
        }

        // ================================================================ Boss 模式
        /// <summary>開打 Boss：單人（coopMode=false）或雙人合作（主機跑 Boss，隊友端的 Boss 由主機的狀態驅動）</summary>
        void StartBossBattle(bool coopMode, bool endlessMode = false)
        {
            if (!coopMode && pendingStage == null && pendingDungeon == null && GateArea(() => StartBossBattle(coopMode, endlessMode))) return;   // 討伐 Boss、無盡塔：先重新放置場地
            towerRun = endlessMode && !coopMode && !NetMode && pendingStage == null && pendingDungeon == null && villageReturn == WorldUI.Screen.Tower;
            if (towerRun) { towerFrom = (towerRestart ? 0 : TowerBlocks) * TowerBlock + 1; towerRestart = false; storyStage = null; }   // 之前打過的故事關卡要清掉（不然結算會被當成故事關卡，塔的進度存不到）
            else if (!coopMode && pendingStage == null && villageReturn == WorldUI.Screen.Bounty) storyStage = null;
            SaveChoices();
            EndBattle();
            bossMode = true; coop = coopMode; endless = endlessMode; dummyMode = false; enemyClassUsed = "boss";
            dungeon = pendingDungeon; pendingDungeon = null; dungeonRoomSaid = -1; ClearTicker();
            exploreRun = pendingExplore; pendingExplore = null;   // 故事探索（SoloBattle.Explore.cs）
            dummyDamage = 0f; dummyHits = 0; lastWaveSeen = 0; bossHideAt = -1f; bossAliveShown = false;
            ResetLoot(); potionReady.Clear();
            EnsureLoadout();
            var me = new Fighter("我", Skills.Classes[myClass], myLoadout, true);
            prof = null; charOpen = false;
            if (endlessMode)
            {
                // 無盡模式：用角色養成的能力值、技能樹、裝備
                prof = Progress.Char(myClass);
                prof.ApplyTo(me, Skills.Classes[myClass], myLoadout);
                lastXpSeen = 0; lastKillsSeen = 0; lastBossKillsSeen = 0; levelLockSaid = false;
            }
            else ApplyProfile(me);   // 討伐 Boss、合作打 Boss：也用故事模式的角色（Boss 依等級變強，見下面）
            var bc = Skills.Classes["boss"];
            // 無盡模式的 Boss 不召喚小怪（小怪由場地邊緣陸續冒出）
            var bossSkills = new List<string>(bc.defaultLoadout);
            if (endlessMode) bossSkills.Remove("b_summon");
            var boss = new Fighter(bc.name, bc, bossSkills, false) { bodyRadius = (Battle.BossModelRadius + Battle.BossBodyExtra) * DevSeed.BossScale };   // 判定半徑：模型 0.75m＋1m（玩家碰到就靠不過去）
            int partyN = coopMode ? 1 + PeerIds.Count : 1;
            float party = 1f + 0.5f * (partyN - 1);   // 參與人數倍率：每多一人，Boss 血量 +50%（攻擊力 +20%、施法頻率 +25% 在 BossAI）
            // 故事／副本：其他設定都照簡單，難度只加等級（下面的 battle.levelBoost）；無盡塔（單人無盡）固定普通；討伐 Boss、合作照選的難度
            int diff = LevelDifficulty ? 0 : endlessMode && !coopMode ? 1 : difficulty;
            boss.maxHp = Mathf.RoundToInt(BossHpSolo * party * BossHpFor(diff) * Battle.BossHpCut); boss.hp = boss.maxHp;   // 所有 Boss 血量 ×70%
            me.damageTakenMul = LevelDifficulty ? StoryTakenFor(difficulty) : DamageTakenFor(diff);   // 故事／副本：受傷倍率照選的難度（以前固定簡單的 0.5）
            float dungeonRelief = 1f;
            if (dungeon != null)
            {
                // 副本：以 3 人隊伍設計的難度；角色等級遠高於副本時才變簡單（每台手機用自己的等級算自己受到的傷害）
                dungeonRelief = dungeon.StoryStrength ? 1f : Dungeons.LevelRelief(prof != null ? prof.level : 1, dungeon.level);   // 故事的小地圖：照故事關卡的難度
                me.damageTakenMul *= dungeonRelief;   // 等級差修正（敵人攻擊 ×2 在 battle.enemyDmgMul）
            }
            SyncPlayer(me);
            battle = new Battle(me, boss);
            boss.accuracy = BossAccuracyBonus;   // Boss 的命中率：比同關小怪多 30%（故事關卡下面再加上章節、難度）
            if (LevelDifficulty) battle.levelBoost = LevelBoostFor(difficulty);   // 普通＋40 級、困難＋80 級
            else if (!endlessMode)
            {
                // 討伐 Boss／合作打 Boss：Boss 依（房主的）角色等級變強（血量 +3.5%／級、攻擊 +2%／級，召喚的小怪也一樣）
                battle.levelBoost = Mathf.Max(0, Progress.Char(myClass).level - 1);
                boss.maxHp = Mathf.RoundToInt(boss.maxHp * battle.BoostHpMul); boss.hp = boss.maxHp;
            }
            battle.OnEvent += OnBattleEvent; battle.OnSlashLine += ShowSlashLine; battle.OnShotWarn += ShowShotLine;
            bool host = !coopMode || NetIsHost;
            if (coopMode)
            {
                foreach (var pid in PeerIds)
                {
                    if (pid == MyPid) continue;   // 自己不是隊友
                    peerInfo.TryGetValue(pid, out var pi);
                    var rc = Skills.Classes.TryGetValue(pi?.cls ?? "", out var found) ? found : Skills.Classes["mage"];
                    var head = NetPeers.TryGetValue(pid, out var pp) ? pp.head : NetEnemyHeadW;
                    var aadv = Advanced.Get(pi?.adv);
                    string an = aadv != null ? aadv.name : rc.name;
                    var af = new Fighter(PeerIds.Count > 1 ? $"{(pid == 0 ? "房主" : $"隊友{pid}")}・{an}" : $"隊友{an}", rc, pi?.loadout ?? new string[0], false) { head = head, isAlly = true, pid = pid };
                    Advanced.ApplyStats(af, aadv);
                    if (pi != null && pi.maxHp > 0) { af.maxHp = pi.maxHp; af.hp = af.maxHp; }   // 隊友的最大血量（他的等級與裝備）
                    battle.allies.Add(af);
                }
                battle.coopHost = NetIsHost;
                battle.OnDealtNumber += (at, dn, crit) => NetSend?.Invoke(new Msg { t = "dmgn", p = at, dmg = Mathf.RoundToInt(dn), ok = crit });   // 我的傷害數字：隊友也看得到
                battle.OnEliteWarn += (em, es, ec, ef, et) => NetSend?.Invoke(new Msg { t = "ewarn", id = em.minionId, k = es.id, p = ec, d = ef, s = et });
                battle.OnSpecialStrike += (sm, ss, sc, sf, sd) => NetSend?.Invoke(new Msg { t = "spx", id = sm.minionId, k = ss.id, p = sc, d = sf, dmg = sd });   // 稀有怪出招：隊友自己重現、判定
                battle.remoteEnemy = !NetIsHost;   // 隊友端：Boss 是主機的代理
                battle.OnSpawn += p => NetSend?.Invoke(new Msg { t = "cast2", id = p.id, k = p.skill.id, p = p.basePos, d = p.dir, t0 = SharedClock?.Invoke() ?? 0, ok = p.reflected, rad = p.curveAmp, s = p.pathLen, e = p.owner == battle.enemy || p.owner.isMinion ? 1 : 0 });
                battle.OnAllyHit += (who, sk, dmg, at, id) => SendTo(who.pid, new Msg { t = "hit2", id = id, k = sk.id, dmg = dmg, p = at });   // 主機：只送給被打到的那位
                battle.OnTeamBuff += sk => NetSend?.Invoke(new Msg { t = "tbuff", k = sk.id, s = sk.buffDur, dmg = sk.buffAmount, rad = sk.buffReduce, hp = sk.heal, ok = true });   // 連技能樹強化後的時間、數值一起送
                battle.OnTaunt += sk => SendTo(0, new Msg { t = "taunt", k = sk.id });   // 隊友端：嘲諷交給主機算仇恨
                battle.OnRemoteHit += (sk, dmg, at, id) => NetSend?.Invoke(new Msg { t = "hit2", id = id, k = sk.id, dmg = dmg, p = at, e = battle.LastProcs });
                battle.OnRemoteBurn += (sk, dmg, at) => SendTo(0, new Msg { t = "burn2", k = sk.id, dmg = Mathf.RoundToInt(dmg), p = at });
                battle.OnTrapPlaced += t => NetSend?.Invoke(new Msg { t = "trap2", id = t.id, k = t.skill.id, p = t.pos, s = t.armAt - battle.now });
                battle.OnTrapGone += id => NetSend?.Invoke(new Msg { t = "trapgone", id = id });
                battle.OnDispel += (c, r) => NetSend?.Invoke(new Msg { t = "dispel", p = c, rad = r });
                // 斬開法球：送「發射者 pid 空間」的編號（自己的法術換成 RId(我, id)；遠端的本來就是）
                battle.OnSlice += (id, theirs) => NetSend?.Invoke(new Msg { t = "slice", id = theirs ? id : RId(MyPid, id) });
                WireAdvNet();
                WireFriendNet();   // 影分身、收服的魔物、主教治療、障壁（SoloBattle.Friends.cs）
                WireEnemySkillNet();   // 補師、輔助型、人形敵人的招式（SoloBattle.EnemySkills.cs）
                battle.OnMinionHit += (id, dmg, sk) => SendTo(0, new Msg { t = "mhit", id = id, dmg = dmg, k = sk.id, e = battle.LastProcs });
                // 觀眾：只有被打的人收得到的命中（Boss／小怪打到玩家、打到小怪、房主打到 Boss）另外廣播一則，讓那一發在觀眾畫面上爆開消失
                battle.OnProjectileHit += p => NetSend?.Invoke(new Msg { t = "whit", id = p.id, k = p.skill.id, p = p.pos, ok = p.alive });
                // 主機：藤蔓／衝刺路線送給隊友顯示（傷害由主機判定）
                battle.OnLane += ln => { if (!ln.remote && NetIsHost) NetSend?.Invoke(new Msg { t = "lane", k = ln.kind, pts = new[] { ln.a, ln.b }, rad = ln.grow, s = ln.until - battle.now }); };
            }
            battle.OnLane += ShowLane;
            battle.OnPool += pl => PlantFx.PoisonPool(WorldFrame.FromWorld(pl.pos), pl.radius, Mathf.Max(0.1f, pl.until - battle.now));
            WireHazards();   // 角鬥場的陷阱、山道的落石（SoloBattle.Hazards.cs）
            // Boss 出生點：場地內、離玩家們夠遠的地方（隊友端先放在遠處，等主機的位置）
            battle_MeForSpawn = me;
            boss.head = host && !RemotePlay ? BossStartPoint(me) : new Vector3(0f, BossRig.Height * DevSeed.BossScale, 0f);   // 遠端：Boss 在大家圍成的圓中間（開戰時才定座位）
            boss.head.y = BossRig.Height * DevSeed.BossScale;   // 開發版 Boss 體積減半（DevSeed.BossScale）
            boss.forward = Fighter.Flat(me.head - boss.head);
            bossSeen = host;
            if (host)
            {
                var exr = exploreRun;   // 故事探索：Boss 待在王座（迷宮走道），不受實體場地限制
                bossAi = exr != null ? new BossAI(battle, boss, p => exr.map.Walkable(p, 1f), p => 5f, Environment.TickCount) { center = exr.map.arenas.Find(a => a.n == 4).center }
                    : new BossAI(battle, boss, p => area.Inside(WorldFrame.FromWorld(p)), p => area.DistanceToEdge(WorldFrame.FromWorld(p)), Environment.TickCount);
                bossAi.OnEnrage += OnBossEnrage;
                bossAi.OnPhase += p => { if (p == 2) OnBossPhase2(); };
                bossAi.OnShellBroken += OnBossShellBroken;
                bossAi.SetDifficulty(diff);
                bossAi.storyIntense = endlessMode && (pendingStage != null || dungeon != null);   // 故事／副本 Boss：出招更頻繁、更多大範圍招式
                if (endlessMode)
                {
                    battle.bossBaseHp = 150f * BossHpFor(diff);
                    battle.edgePoint = () => OutsideEdgePoint();          // 小怪：場地邊緣外 1～2m 出現（淡入），再走進來
                    battle.edgePointAt = a => OutsideEdgeAt(a);           // 三拍出怪：依相對我面向的方位出現
                    battle.rhythmMaxAlive = difficulty == 0 ? 3 : 4;      // 簡單 3 隻、其他 4 隻同時在場（故事關的 diff 固定 0，這裡看選的難度）
                    battle.easySides = true;                              // 敵人一次只從一面來、偶爾一隻從別面偷襲（使用者要求：所有難度）
                    battle.bossPoint = () => OutsideEdgePoint(true);      // Boss 也一樣（優先在我面前）
                    battle.OnBossSpawn += w => bossAi.Respawn(Mathf.Max(0.7f, 1f - 0.06f * w));
                    if (pendingStage != null)
                    {
                        battle.stageEnemyMul = Battle.StoryEnemyMul(pendingStage.theme);   // 敵人數量：熔岩 0.5 → 每章 +0.1
                        // 各章 Boss（使用者要求）：血量 800／1600／2500／5000／8000，攻擊為第一章的 ×1／1.5／2／2.5／3（普通、困難再照等級加成）
                        if (pendingStage.id != "trial" && pendingStage.id != JobTrialStageId && pendingStage.theme >= 0 && pendingStage.theme < StoryBossHp.Length)
                        { battle.storyBossHp = StoryBossHp[pendingStage.theme]; battle.storyBossDmg = StoryBossDmg[pendingStage.theme]; }
                        if (pendingStage.theme == 1 && pendingStage.id != "trial") { battle.enemyDmgMul = 2f; battle.rangedWindupMul = 1.5f; battle.rangedShotSpeedMul = 0.5f; battle.meleeHpMul = 0.7f; battle.rangedRecoverAdd = 3f; }   // 第二章：遠程小怪出手前準備 ×1.5、飛行速度 ×0.5、每次出手後多休息 3 秒；近戰小怪血量 ×0.7   // 第二章森林：小怪血量、攻擊 ×2（Boss 照上面的表）
                        battle.secondMovesOff = pendingStage.id == "1-1" || pendingStage.id == "1-2" || pendingStage.id == "1-3";   // 新手關：小怪只用原本那一招
                        if ((pendingStage.id == "1-1" || pendingStage.id == "1-2" || pendingStage.id == "1-3") && difficulty == 0) { battle.enemyHpMul *= EarlyStageMul; battle.enemyDmgMul *= EarlyStageMul; }   // 1-1～1-3 簡單：敵人血量、傷害 ×60%（新手關；普通、困難照一般設計）
                        if (pendingStage.theme >= 2 && pendingStage.id != "trial") { battle.enemyDmgMul *= LateDmgMul; battle.storyBossDmg *= LateDmgMul; }   // 第三章以後（使用者要求）：敵人（含 Boss）傷害再 ×1.5
                        if (pendingStage.theme >= 1 && pendingStage.id != "trial")
                        {
                            // 第二章以後（使用者要求）：輪次出怪——每輪一次出齊（簡單 4、普通 5、困難 6 隻），排成不同陣形，
                            // 全部打完停 3 秒才出下一輪，一波 2～3 輪；小怪傷害再 ×1.5（數量變少的補償）
                            battle.groupSize = difficulty <= 0 ? 4 : difficulty == 1 ? 5 : 6;
                            battle.enemyDmgMul *= LateMinionDmgMul;
                        }
                        if (pendingStage.theme == 2 && pendingStage.id != "trial")
                        {
                            battle.rangedCountMul = 0.5f; battle.meleeCountMul = 1.5f; battle.spawnGapAdd = 5f;   // 第三章海上：遠程小怪減半、近戰與飛鳥 ×1.5、同一波每批小怪多等 5 秒（使用者要求）
                            // 第三章潮騷港（使用者要求）：敵人血量、傷害 ×2（Boss 也是）；出手前的預備時間（紅圈閃爍）×2；海鳥移動速度 ×0.5；一批出齊後打倒一隻要等 20 秒才補下一隻
                            battle.enemyDmgMul *= 2f; battle.storyBossHp *= 2f; battle.storyBossDmg *= 2f;   // 小怪血量改由 StoryMinionHp
                            battle.minionWindupMul = 2f; battle.birdSpeedMul = 0.5f;
                            if (bossAi != null) { bossAi.chargeExtra = 2f; boss.chargeScale *= 2f; }
                        }   // 第三章海上：遠程小怪減半、近戰與飛鳥 ×1.5、同一波每批小怪多等 5 秒（使用者要求）
                        // 小怪傷害倍率（使用者要求，取代上面疊加的倍率）：以 HP、減傷最少的職業（忍者）在簡單難度、該關的正常等級，
                        // 被主力近戰打 6～8 下才倒來反推（第二章食人花咬、第三章巨螯、第四五章小鬼爪擊）；普通、困難照難度等級與受傷倍率再往上
                        if (pendingStage.theme >= 1 && pendingStage.theme < StoryMinionDmg.Length && pendingStage.id != "trial") battle.enemyDmgMul = StoryMinionDmg[pendingStage.theme];
                        // 小怪血量（使用者回報「從第二章開始敵人成長曲線太弱」）：每章一個倍率，同一章裡越後面的關卡越硬（每往後一波 +StageHpGrowth）
                        if (pendingStage.theme >= 1 && pendingStage.theme < StoryMinionHp.Length && pendingStage.id != "trial" && pendingStage.id != JobTrialStageId)
                            battle.enemyHpMul = StoryMinionHpOf(pendingStage.theme, pendingStage.fromWave);
                        // 敵人命中率（使用者要求）：刺客系點滿閃避、在對應等級的關卡裡大約一半被打中（被圍、不在伏擊後 2 秒時）
                        if (pendingStage.theme >= 0 && pendingStage.id != "trial") { battle.enemyAccuracy = StoryEnemyAccuracy(pendingStage.theme, difficulty); boss.accuracy = battle.enemyAccuracy + BossAccuracyBonus; }
                        if (pendingStage.id == "trial") { battle.hpBoost = Advanced.TrialHpMul; me.damageTakenMul *= Advanced.TrialDmgMul; }   // 轉職試煉
                        ApplyNoviceRoute(pendingStage);   // 1-1～1-3：4m×4m 小場地；1-1、1-2 只有近戰小怪（SoloBattle.NoviceRoute.cs）
                        SetupNoviceBattle(pendingStage);  // 新手關：小鬼／衝鋒獸的血量、1-1／1-2 的戰鬥教學（SoloBattle.BattleTutorial.cs）
                        battle.specialKind = SpecialKindOfStage(pendingStage);
                        // 菁英怪（使用者要求）：普通（以上）難度，每一關 15% 機率出一隻這一章的菁英怪（一關最多一隻）；新手關、試煉不出
                        bool eliteOk = difficulty >= 1 && pendingStage.id != "trial" && pendingStage.id != JobTrialStageId && pendingStage.id != "1-1" && pendingStage.id != "1-2" && pendingStage.id != "1-3";
                        if (eliteOk) battle.RollStoryElite(Battle.StoryEliteChance, pendingStage.FirstWave, pendingStage.LastWave);
                        // 故事出怪（使用者要求）：Boss 以外場上同時最多 5 隻 × 人數；一批出齊後，打倒敵人 5 秒後補滿
                        if (pendingStage.id != "trial" && pendingStage.id != JobTrialStageId) { battle.storyMaxAlive = StoryMaxAlive * partyN; battle.refillDelay = StoryRefillDelay; }
                        // 第二章以後的 Boss：血量、傷害 ×1.3
                        if (pendingStage.theme >= 1 && pendingStage.id != "trial") { battle.storyBossHp *= LateBossMul; battle.storyBossDmg *= LateBossMul; }
                        // 普通、困難（使用者要求）：只有簡單難度的第一章特別簡單；其他照「同等級」的章節算強度（普通第一章＝簡單第五章）
                        if (difficulty >= 1 && pendingStage.id != "trial" && pendingStage.id != JobTrialStageId)
                            ApplyEquivalentStrength(pendingStage.theme * 10 + Mathf.Clamp(pendingStage.fromWave, 1, 10), pendingStage.theme, 1f);
                        SetupStageMods(pendingStage);   // 天候、小目標（SoloBattle.StageMods.cs）
                        if (pendingStage.id != "trial" && pendingStage.id != JobTrialStageId && pendingStage.id != "1-1" && pendingStage.id != "1-2" && pendingStage.id != "1-3") { battle.treasureChance = TreasureChance; battle.extraPerWave = StoryExtraPerWave; }   // 每波多 3 隻（新手關、試煉不加）   // 寶箱怪：新手關、試煉不出（Combat.Treasure.cs）
                        if (pendingStage.mode == "bossrush")
                        {
                            battle.StartDungeon(BossRushWaves(pendingStage));   // Boss 連戰：三個 Boss 波次接著打（中間不回血）
                            battle.bossAfterMinions = false;
                        }
                        else if (pendingStage.mode == "survive")
                        {
                            // 生存玩法（使用者要求）：一塊區域，怪越出越多，撐過時間就贏（強度照這一關的最後一波）
                            battle.stageMode = "survive"; battle.surviveTime = SurviveSecondsOf(pendingStage);
                            battle.StartStage(pendingStage.LastWave, pendingStage.LastWave);
                        }
                        else
                        battle.StartStage(pendingStage.FirstWave, pendingStage.LastWave);   // 故事關卡
                        ApplyCombatMode(pendingStage);   // 玻璃大砲、鬥場賭局、Boss 連戰的說明（SoloBattle.MapModes.cs）
                    }
                    else if (exploreRun != null && !exploreRun.IsDungeon) SetupExploreBattle();   // 故事探索：大迷宮（SoloBattle.Explore.cs）
                    else if (dungeon != null)
                    {
                        battle.castleSprites = dungeon.style == "castle";           // 城堡副本：小怪換成 2D 圖片的城堡敵人（Combat.SpriteMonsters.cs）
                        battle.dungeonParty = dungeon.StoryStrength ? partyN : Dungeons.PartyScale(partyN);          // 副本：浮動難度（最少 2 人；敵人數量、Boss 血量 ×人數）；故事的小地圖照實際人數
                        battle.scaleAllies = battle.dungeonParty - 1;               // Boss 出招頻率、召喚數也照人數
                        battle.hpBoost = dungeonRelief;                          // 等級差修正（主機的等級決定）
                        // 副本強度（使用者要求）：比照同等級的故事關卡（同一章、同一個位置的倍率），再 ×2；小怪與 Boss 都是。每個地點照它的波次設定
                        battle.OnDungeonNode = ApplyDungeonStrength; ApplyDungeonStrength(1);
                        if (exploreRun != null) SetupDungeonExplore();   // 副本大地圖（SoloBattle.DungeonExplore.cs）
                        else
                        battle.StartDungeonMap();   // 副本地圖：每個地點由 BeginDungeonRun／房主選路線決定（SoloBattle.DungeonMap.cs）
                    }
                    else if (towerRun)
                    {
                        // 無盡塔：每次挑戰 5 波（6m×6m 場地），第 5 波有精銳、第 10 波有大 Boss；打完 5 波就結算、回到塔外
                        battle.eliteWaves = true;
                        battle.StartStage(towerFrom, towerFrom + TowerBlock - 1);
                    }
                    else battle.StartEndless();
                    if (classTrial != null || tutorial) battle.treasureChance = 0f;   // 職業試煉、教學：不出寶箱怪
                }
                battle.minionInside = p => area.Inside(WorldFrame.FromWorld(p)) && area.DistanceToEdge(WorldFrame.FromWorld(p)) >= 0.3f;
                battle.attackHalf = Battle.AttackZoneHalf;   // 小怪進到中間 6m×6m 才出手（場地本身 10m×10m）
                if (exploreRun != null) { var exm = exploreRun.map; battle.minionInside = p => exm.Walkable(p, 0.45f); battle.attackHalf = 0f; }   // 故事探索：怪物走迷宮走道、沒有攻擊區
                battle.minionSpeed = diff == 0 ? 0.75f : diff == 1 ? 0.95f : 1.15f;
            }
            ai = null;
            bossRig = BossRig.Create(); ApplyBossRigScale(0);   // 熔岩巨像大兩倍（使用者要求）
            bossRig.SetVisible(bossSeen);
            if (bossSeen && !endlessMode) SpawnFade.Play(bossRig.gameObject);   // 淡入出現
            lastEnemyFeet = boss.Feet; lastEnemyHp = boss.hp; lastBossHp = boss.hp; enemyDeadShown = false;
            enemyShield = Prim(PrimitiveType.Sphere, new Color(0.4f, 0.7f, 1f, 0.25f));
            enemyShield.SetActive(false);
            phase = Phase.Fighting;
            Sfx.Play("roar");
            Haptics.Play(Haptics.Kind.Heavy);
            if (endlessMode)
            {
                if (!host) battle.endless = true;   // 隊友端：只用來判斷結束（兩人都倒下才結束）
                bossRig.SetVisible(false);
                if (dungeon != null && exploreRun != null && exploreRun.map.nodeAreas) BeginDungeonExploreRun();   // 千機迴廊大地圖：保留原本的地點流程（機關、抉擇、寶箱），走進房間才開打
                else if (dungeon != null && exploreRun != null && dungeon.story != null) StoryMazeBegun();   // 故事的探索／護送（SoloBattle.StoryModes.cs）
                else if (dungeon != null && exploreRun != null) Say($"🏰 {dungeon.name}：在大地圖上探索，清除每個地點才會打開往下一站的門", 4f);   // 副本大地圖：不用一站一站的地點流程
                else if (dungeon != null) BeginDungeonRun();   // 副本：從第一個地點開始（房主開打；隊友跟著房主的訊息走）
                else if (towerRun) Say($"🗼 無盡塔 第 {towerFrom}～{towerFrom + TowerBlock - 1} 波：" + (towerFrom % 10 == 6 ? "第 5 波（第 " + (towerFrom + 4) + " 波）有大 Boss！" : "最後一波有精銳敵人！") + "全部打完就挑戰成功", 4f);
                else Say("♾ 無盡模式：小怪會從場地邊緣不斷出現，每 60 秒來一隻 Boss！撐越久越好", 4f);
            }
            else Say(coopMode ? $"🔥 合作討伐：熔岩巨像（HP {boss.maxHp}）— 和隊友一起打倒它！" : $"🔥 Boss：熔岩巨像（HP {boss.maxHp}）— 看紅圈、紅線閃避！", 4f);
        }

        /// <summary>
        /// 敵人出生點：場地邊緣外 1～2m 的隨機點（世界座標，地上），離玩家至少 3m；出生後自己走進場地。
        /// preferFront：開場的對手／Boss 優先出現在我面前那一側（一開打就看得到）。
        /// </summary>
        Vector3 OutsideEdgePoint(bool preferFront = false)
        {
            var poly = area.Polygon;
            var pm = Me ?? battle_MeForSpawn;
            var fwd = pm != null ? Fighter.Flat(pm.forward) : Vector3.forward;
            var fallback = (pm != null ? pm.Feet : Vector3.zero) + fwd * 6f;
            if (poly == null || poly.Count < 3) return fallback;
            var c = Vector3.zero; foreach (var q in poly) c += q; c /= poly.Count;
            Vector3 best = fallback; float bestScore = float.MinValue;
            for (int tries = 0; tries < 24; tries++)
            {
                int i = UnityEngine.Random.Range(0, poly.Count);
                var ps = Vector3.Lerp(poly[i], poly[(i + 1) % poly.Count], UnityEngine.Random.value);
                var outward = ps - c; outward.y = 0f;
                if (outward.sqrMagnitude < 1e-4f) continue;
                // 角鬥場：圍牆離邊界最近只有 1.5m，出生點不要超過 1.3m（才不會出生在牆後）
                float outMax = battle != null && battle.Theme == Battle.ArenaTheme ? 1.3f : SpawnOutsideMax;
                ps += outward.normalized * (SpawnOutsideMin + UnityEngine.Random.value * (outMax - SpawnOutsideMin));
                if (canyon && battle != null && battle.Theme == Battle.CanyonTheme && canyon.InGap(ps)) continue;   // 山道：山口沒有崖頂，不從那裡跳下來
                var pw = WorldFrame.ToWorld(ps); pw.y = 0f;
                float d = MinPartyDist(pw);
                float score = Mathf.Min(d, 6f) + (preferFront && pm != null ? 2f * Vector3.Dot(Fighter.Flat(pw - pm.Feet).normalized, fwd) : 0f) + UnityEngine.Random.value * 0.5f;
                if (d < 3f) score -= 10f;
                if (score > bestScore) { bestScore = score; best = pw; }
            }
            return best;
        }
        public const float SpawnOutsideMin = 1f, SpawnOutsideMax = 2f;

        /// <summary>依方位出生：bearing＝相對我面向的角度（0 正前、90 右、180 後）。在邊緣外取樣，挑方向最接近的一點（離我太近扣分）</summary>
        Vector3 OutsideEdgeAt(float bearing)
        {
            var poly = area.Polygon;
            var pm = Me ?? battle_MeForSpawn;
            var fwd = pm != null ? Fighter.Flat(pm.forward) : Vector3.forward; if (fwd == Vector3.zero) fwd = Vector3.forward;
            var want = Quaternion.AngleAxis(bearing, Vector3.up) * fwd.normalized;
            var origin = pm != null ? pm.Feet : Vector3.zero;
            var fallback = origin + want * 6f;
            if (poly == null || poly.Count < 3) return fallback;
            var c = Vector3.zero; foreach (var q in poly) c += q; c /= poly.Count;
            Vector3 best = fallback; float bestScore = float.MinValue;
            for (int tries = 0; tries < 32; tries++)
            {
                int i = UnityEngine.Random.Range(0, poly.Count);
                var ps = Vector3.Lerp(poly[i], poly[(i + 1) % poly.Count], UnityEngine.Random.value);
                var outward = ps - c; outward.y = 0f;
                if (outward.sqrMagnitude < 1e-4f) continue;
                float outMax = battle != null && battle.Theme == Battle.ArenaTheme ? 1.3f : SpawnOutsideMax;
                ps += outward.normalized * (SpawnOutsideMin + UnityEngine.Random.value * (outMax - SpawnOutsideMin));
                if (canyon && battle != null && battle.Theme == Battle.CanyonTheme && canyon.InGap(ps)) continue;
                var pw = WorldFrame.ToWorld(ps); pw.y = 0f;
                var to = Fighter.Flat(pw - origin); if (to == Vector3.zero) continue;
                float score = Vector3.Dot(to.normalized, want) * 4f + Mathf.Min(MinPartyDist(pw), 4f) * 0.3f + UnityEngine.Random.value * 0.2f;
                if (MinPartyDist(pw) < 2.5f) score -= 10f;
                if (score > bestScore) { bestScore = score; best = pw; }
            }
            return best;
        }

        /// <summary>所有玩家（我＋隊友）的中心</summary>
        Vector3 PartyCenter()
        {
            var c = Me.Feet; int n = 1;
            if (battle != null) foreach (var a in battle.allies) { c += a.Feet; n++; }
            return c / n;
        }

        /// <summary>點 p 離最近的玩家多遠</summary>
        float MinPartyDist(Vector3 p)
        {
            var pm = Me ?? battle_MeForSpawn;
            if (pm == null) return 99f;
            float d = Battle.FlatDistance(p, pm.Feet);
            if (battle != null) foreach (var a in battle.allies) d = Mathf.Min(d, Battle.FlatDistance(p, a.Feet));
            return d;
        }

        Fighter battle_MeForSpawn;   // 開打前 battle 還沒建好：出生點用的「我」
        /// <summary>Boss 開場位置：場地邊緣外 1～2m、我面前那一側（淡入後走進來）</summary>
        Vector3 BossStartPoint(Fighter me)
        {
            var p = OutsideEdgePoint(true);
            return new Vector3(p.x, BossRig.Height * DevSeed.BossScale, p.z);
        }

        void OnBossEnrage()
        {
            if (bossRig) bossRig.SetEnraged(true);
            BossRoar();
            Say($"🔥 最終階段！{En.name}狂暴了！出招變快！", 3f);
        }

        // ---- Boss 第二階段：怒吼、召喚援軍、張開護盾（援軍全倒才破）
        bool bossPhase2Shown, bossShellShown; float bossRoarStrikeAt = -1f;
        void OnBossPhase2()
        {
            bossPhase2Shown = true;
            BossRoar();
            bool shell = bossAi != null ? bossAi.Shell : bossShellShown;
            Say(shell ? $"⚠ 第二階段！{En.name}召喚援軍、張開護盾（傷害 −60%）：先打倒小怪！" : $"⚠ 第二階段！{En.name}學會了震地波（環到腳邊時跳起來）", 3.5f);
        }
        void OnBossShellBroken()
        {
            bossShellShown = false;
            Sfx.Play("shatter", 1f); Sfx.Play("boom", 0.5f, 1.4f); Haptics.Play(Haptics.Kind.Success); Kick(10f, 0f);
            Say($"💥 護盾破了！全力攻擊{En.name}！", 2.5f);
        }
        /// <summary>換階段的怒吼：舉臂預備 → 1.5 秒後放下（Boss 硬直期間）</summary>
        void BossRoar()
        {
            Sfx.Play("roar"); Haptics.Play(Haptics.Kind.Heavy); Kick(18f, 0f);
            if (bossRig)
            {
                var sum = En.loadout.Find(s => s.self == SelfKind.Summon);
                string pose = sum != null ? sum.id : battle.Theme == 1 ? "p_summon" : battle.Theme == 2 ? "s_summon" : "b_summon";
                bossRig.Windup(pose, 0.5f); bossWindup = null; bossRoarStrikeAt = Time.time + BossAI.PhaseStagger; bossRoarPose = pose;
            }
        }
        string bossRoarPose;

        /// <summary>主機：每 0.1 秒送 Boss 的位置、血量、蓄力、狂暴、目標給隊友</summary>
        void SendBossState()
        {
            if (!coop || !NetIsHost || battle == null || Time.time < nextBossState) return;
            nextBossState = Time.time + 0.1f;
            var b = battle.enemy;
            int e = (bossAi != null && bossAi.Enraged ? 1 : 0) | (bossAi != null && bossAi.Phase >= 2 ? 2 : 0) | (bossAi != null && bossAi.Shell ? 4 : 0);   // 1 狂暴、2 第二階段、4 護盾
            NetSend?.Invoke(new Msg { t = "boss", id = TargetCode(b.target), p = b.head, d = b.forward, hp = Mathf.CeilToInt(b.hp), dmg = b.maxHp, k = b.charging != null ? b.charging.id : "", s = battle.ChargeProgress(b), e = e, pts = b.charging != null && (b.charging.id == "b_leap" || b.charging.atTarget) ? new[] { b.aimPoint } : null,
                ks = endless ? new[] { battle.wave.ToString(), battle.WaveRemaining.ToString(), battle.kills.ToString(), battle.bossKills.ToString(), battle.xp.ToString(), battle.waveTotal.ToString(), battle.stageCleared ? "1" : "0" } : null });
            // 小怪：位置與「編號,血量,最大血量,預備中」
            var ms = battle.minions;
            var pts = new Vector3[ms.Count]; var ks = new string[ms.Count];
            for (int i = 0; i < ms.Count; i++) { pts[i] = ms[i].head; ks[i] = $"{ms[i].minionId},{Mathf.CeilToInt(ms[i].hp)},{ms[i].maxHp},{(ms[i].windupUntil > 0f ? 1 : 0)},{(ms[i].variant > 0 ? ms[i].variant * 1000 + ms[i].minionKind : ms[i].minionKind)},{TargetCode(ms[i].target)},{ms[i].alt.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}" + EliteWire(ms[i]); }
            NetSend?.Invoke(new Msg { t = "mins", pts = pts, ks = ks });
            SendNpcState();   // 副本的劇情人物
        }

        /// <summary>合作模式的網路訊息</summary>
        void OnNetCoop(Msg m)
        {
            var ally = battle.AllyByPid(m.pid);   // 送這則訊息的隊友
            if (OnDungeonMsg(m)) return;          // 副本地圖：下一站、寶箱、抉擇、人物、對話（SoloBattle.DungeonMap.cs）
            if (OnFriendMsg(m)) return;           // 友方人物、治療、障壁（SoloBattle.Friends.cs）
            if (EnemySkillMessage(m)) return;     // 敵人招式的預警（SoloBattle.EnemySkills.cs）
            switch (m.t)
            {
                case "lane":
                    // 主機的藤蔓／衝刺路線（只顯示）
                    if (!NetIsHost && m.pts != null && m.pts.Length >= 2) battle.AddRemoteLane(m.k, m.pts[0], m.pts[1], m.rad, m.s);
                    break;
                case "taunt":
                    // 隊友嘲諷：主機把 Boss 的仇恨拉到他身上
                    if (NetIsHost && ally != null && Skills.All.TryGetValue(m.k ?? "", out var tsk)) battle.Taunt(ally, tsk.buffAmount);
                    break;
                case "pet":
                    battle.AddRemotePet(RId(m.pid, m.id), m.k, ally, m.p, m.s);
                    break;
                case "petgone":
                    battle.RemoveRemotePet(RId(m.pid, m.id));
                    break;
                case "oath":
                    // 我是聖騎士：隊友受到的傷害有一部分轉到我身上
                    battle.TakeShared(m.dmg, Me.Chest);
                    NetSend?.Invoke(new Msg { t = "hp2", hp = Mathf.CeilToInt(Me.hp) });
                    break;
                case "tbuff":
                    // 隊友（牧師）的治療／淨化／守護／祈禱也作用在我身上
                    if (Skills.All.TryGetValue(m.k, out var tb))
                    {
                        if (m.ok) { tb = tb.Clone(); tb.buffDur = m.s; tb.buffAmount = m.dmg; tb.buffReduce = m.rad; tb.heal = m.hp; }   // 施放者技能樹強化後的數值
                        bool wasDown = !Me.Alive;
                        battle.ApplyTeamBuff(tb, ally != null ? ally.name : "隊友", ally);
                        if (wasDown && Me.Alive) { Say($"✨ {(ally != null ? ally.name : "隊友")}的復活術！你站起來了", 3f); Sfx.Play("heal"); Haptics.Play(Haptics.Kind.Success); }
                        // 主機：隊友（牧師）的治療算仇恨（補到的人數 × 治療量）
                        if (NetIsHost && ally != null && tb.heal > 0) { int n = 1; foreach (var a in battle.AllPlayers) if (a.Alive && a != ally) n++; battle.AddThreat(ally, tb.heal * n); }
                        NetSend?.Invoke(new Msg { t = "hp2", hp = Mathf.CeilToInt(Me.hp) });
                    }
                    break;
                case "act":
                    // 隊友放招或揮武器：他的 3D 角色做出同樣的動作，手上爆光
                    PeerAct(m.pid, m.k, m.ok, m.d, m.rad > 0.5f);
                    break;
                case "cast2":
                    // 隊友（或主機的 Boss）的法術：只顯示
                    if (Skills.All.TryGetValue(m.k, out var cs))
                    {
                        float elapsed = (float)((SharedClock?.Invoke() ?? m.t0) - m.t0);
                        var from = m.e == 1 ? m.p : PeerCastFrom(m.pid, m.p);   // 隊友的法術：從他 3D 角色的手上飛出
                        battle.AddRemoteProjectile(RId(m.pid, m.id), cs, from, m.d, Mathf.Clamp(elapsed, 0f, 1f), m.ok, m.rad, m.s, m.e == 1 ? battle.enemy : ally);
                    }
                    break;
                case "hit2":
                    if (!Skills.All.TryGetValue(m.k, out var hs)) break;
                    {
                        bool isTrap = m.id < 0;
                        int rid = RId(m.pid, isTrap ? -m.id : m.id);
                        if (m.pid != 0)
                        {
                            // 隊友打到 Boss：主機扣血；其他隊友只把那發的畫面移除
                            if (isTrap) battle.RemoveRemoteTrap(rid); else battle.RemoveRemoteProjectile(rid);
                            if (NetIsHost)
                            {
                                battle.ApplyHitOnEnemy(hs, m.dmg, m.p, isTrap, ally);
                                battle.ApplyProcs(battle.enemy, m.e, m.p);
                            }
                        }
                        else if (!NetIsHost)
                        {
                            // 主機判定 Boss 打到我（我已經斬開的那發不算）
                            if (!isTrap && battle.WasSliced(rid)) break;
                            battle.RemoveRemoteProjectile(rid);
                            battle.ApplyRemoteHit(hs, m.dmg, m.p, isTrap);
                            NetSend?.Invoke(new Msg { t = "hp2", hp = Mathf.CeilToInt(Me.hp) });
                        }
                    }
                    break;
                case "burn2":
                    if (NetIsHost) battle.ApplyBurnOnEnemy(m.dmg, m.p, ally);
                    break;
                case "hp2":
                    if (ally != null) ally.hp = m.hp;
                    break;
                case "trap2":
                    if (Skills.All.TryGetValue(m.k, out var ts)) battle.AddRemoteTrap(RId(m.pid, m.id), ts, m.p, m.s);
                    break;
                case "trapgone":
                    battle.RemoveRemoteTrap(RId(m.pid, m.id));
                    break;
                case "dispel":
                    // 隊友的抗拒法環：主機打斷 Boss 的蓄力（Boss 在圈內時）
                    SpellFx.DispelRing(WorldFrame.FromWorld(m.p), m.rad, Skills.All["dispel"].color);
                    Sfx.Play("block", 0.8f, 0.7f);
                    if (NetIsHost) battle.DispelAt(battle.enemy, m.p, m.rad);
                    break;
                case "state":
                    // 隊友的狀態：血量、蹲下／閃避（主機判定 Boss 打不打得到他）
                    if (ally == null) break;
                    ally.hp = m.hp;
                    ally.crouching = (m.e & 16) != 0;
                    if ((m.e & 32) != 0) ally.dodgeUntil = battle.now + 0.15f;
                    ally.armorUntil = (m.e & 64) != 0 ? battle.now + 0.4f : 0f;
                    // 隊友角色的姿勢：蓄力中（蓄力進度）、格擋／護盾中＝防禦架勢
                    peerCharge[m.pid] = string.IsNullOrEmpty(m.k) ? 0f : Mathf.Max(0.01f, m.s);
                    peerGuard[m.pid] = (m.e & 3) != 0;
                    break;
                case "boss":
                    if (NetIsHost) break;
                    {
                        var b = battle.enemy;
                        b.head = m.p; b.forward = m.d;
                        if (m.pts != null && m.pts.Length > 0) b.aimPoint = m.pts[0];   // 熔岩躍擊的落點
                        b.hp = m.hp; if (m.dmg > 0) b.maxHp = m.dmg;
                        if (m.ks != null && m.ks.Length >= 4)
                        {
                            // 無盡模式：波次、這波剩幾隻、擊倒數（清完一波自己回 10% 血；打倒 Boss 回 30%）
                            int.TryParse(m.ks[0], out var wv);
                            int.TryParse(m.ks[3], out var bk);
                            if (Me.Alive && bk > battle.bossKills) Me.hp = Mathf.Min(Me.maxHp, Me.hp + Me.maxHp * 0.3f);   // 打倒 Boss 回 30%（清完一波不再回血）
                            battle.wave = wv; battle.bossKills = bk;
                            int.TryParse(m.ks[1], out clientWaveRemaining);
                            if (m.ks.Length >= 6) int.TryParse(m.ks[5], out battle.waveTotal);
                            if (m.ks.Length >= 7 && m.ks[6] == "1") battle.stageCleared = true;   // 副本：主機通關
                            int.TryParse(m.ks[2], out battle.kills);
                            if (m.ks.Length >= 5) int.TryParse(m.ks[4], out battle.xp);   // 隊友共用經驗值
                        }
                        if (battle.endless)
                        {
                            // 隊友端：依波次主題換 Boss 名稱（熔岩巨像／腐化樹王）
                            var bcls = Skills.Classes[battle.CarpetBoss ? Carpet.BossClass : battle.castleSprites ? "boss_castle" : Battle.BossClassOf(battle.Theme)];   // 月影古堡：魔劍士惡靈
                            if (b.cls != bcls) { b.cls = bcls; b.name = bcls.name; if (bcls.id == "boss_castle") b.bodyRadius = 0.35f; }
                        }
                        if (!string.IsNullOrEmpty(m.k) && Skills.All.TryGetValue(m.k, out var bs))
                        {
                            if (b.charging != bs) b.charging = bs;
                            b.chargeScale = (m.e & 1) != 0 ? 0.7f : 1f;
                            b.chargeStart = battle.now - m.s * bs.charge * b.chargeScale;
                        }
                        else b.charging = null;
                        b.target = FromTargetCode(m.id);
                        if ((m.e & 2) != 0 && !bossPhase2Shown) { bossShellShown = (m.e & 4) != 0; OnBossPhase2(); }
                        if ((m.e & 4) != 0) bossShellShown = true;
                        else if (bossShellShown) OnBossShellBroken();
                        if ((m.e & 1) != 0 && bossRig && !bossEnragedShown) { bossEnragedShown = true; OnBossEnrage(); }
                        if (!bossSeen) { bossSeen = true; lastEnemyFeet = b.Feet; if (bossRig && !endless) { bossRig.SetVisible(true); SpawnFade.Play(bossRig.gameObject); } }
                    }
                    break;
                case "mhit":
                    // 隊友打到小怪（主機扣血）
                    if (NetIsHost)
                    {
                        battle.ApplyHitOnMinion(m.id, m.dmg, Skills.All.TryGetValue(m.k ?? "", out var mk) ? mk : null);
                        var mm = battle.MinionById(m.id); if (mm != null) battle.ApplyProcs(mm, m.e, mm.Chest);   // 隊友升級的附加效果
                    }
                    break;
                case "bover":
                    // 隊友端：房主那邊戰鬥結束了 → 我這邊也結束（通關／失敗跟房主一樣），場上的小怪全部清掉
                    if (NetIsHost || battle == null || phase != Phase.Fighting) break;
                    if (m.ok) battle.stageCleared = true; else battle.FailStage(InGallery && !string.IsNullOrEmpty(m.k) ? m.k : m.e == 1 ? "任務失敗" : "全員倒下");
                    foreach (var mf in battle.minions) mf.hp = 0f;
                    break;
                case "mins":
                    if (NetIsHost || m.ks == null || m.pts == null) break;
                    {
                        // 隊友端：更新小怪代理（新的就生出來，沒有的就移除）
                        var seen = new HashSet<int>();
                        for (int i = 0; i < m.ks.Length && i < m.pts.Length; i++)
                        {
                            var parts = m.ks[i].Split(',');
                            if (parts.Length < 4 || !int.TryParse(parts[0], out var mid)) continue;
                            seen.Add(mid);
                            int mkind = parts.Length >= 5 && int.TryParse(parts[4], out var mk2) ? mk2 : 0;
                            int mvar = mkind >= 1000 ? mkind / 1000 : 0; mkind %= 1000;   // 變種怪：種類欄＝變種 id×1000＋原本的種類
                            if (battle.captured.Contains(mid)) continue;   // 我剛收服的（主機還沒拿掉）
                            var mf = battle.minions.Find(x => x.minionId == mid) ?? battle.SpawnMinion(new Vector3(m.pts[i].x, 0f, m.pts[i].z), mid, mkind);
                            mf.forward = Fighter.Flat(m.pts[i] - mf.head) != Vector3.zero ? Fighter.Flat(m.pts[i] - mf.head) : mf.forward;
                            mf.head = m.pts[i];
                            if (mvar > 0) battle.ApplyVariant(mf, mvar);
                            if (float.TryParse(parts[1], out var mhp)) mf.hp = mhp;
                            if (int.TryParse(parts[2], out var mmax)) mf.maxHp = mmax;
                            mf.windupUntil = parts[3] == "1" ? battle.now + 1f : 0f;
                            if (parts.Length >= 6 && int.TryParse(parts[5], out var tcode)) mf.target = FromTargetCode(tcode);
                            if (parts.Length >= 7 && float.TryParse(parts[6], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var malt)) mf.alt = malt;   // 飛行／浮空高度
                            ReadEliteWire(mf, parts);
                        }
                        foreach (var mf in battle.minions) if (!seen.Contains(mf.minionId) && mf.Alive)
                        {
                            mf.hp = 0f;
                            if (battle.TreasureFled(mf)) { OnBattleEvent("treasurefled", mf.Chest, new Color(1f, 0.85f, 0.3f), "寶箱怪逃走了……"); continue; }   // 寶箱怪時間到逃走：沒有獎勵
                            if (!mf.summoned) battle.killLog.Add("m" + Battle.LogKind(mf));   // 召喚物：不掉寶
                        }   // 隊友端：主機那邊打倒了（記下種類：掉材料用）
                    }
                    break;
                case "haz":
                    if (!NetIsHost) OnHazardMsg(m);   // 主機放的陷阱／落石
                    break;
                case "hazclr":
                    if (!NetIsHost) battle.ClearRemoteHazards();
                    break;
                case "bfx":
                    // 主機的 Boss 出手：播動作與特效
                    if (bossRig) bossRig.Attack(m.k);
                    if (bossSprite) bossSprite.Attack(m.k);
                    if (m.k == "b_slam") BossSlamFx(m.p);
                    Sfx.Play(m.k == "b_slam" ? "boom" : "cast_mage", m.k == "b_slam" ? 1f : 0.6f, 0.6f);
                    break;
            }
        }
        bool bossEnragedShown;

        /// <summary>藤蔓：長出藤蔓模型；衝刺路線：地上一條紅線（衝刺開始才畫，畫到衝刺結束）</summary>
        void ShowLane(Battle.Lane ln)
        {
            float life = Mathf.Max(0.1f, ln.until - battle.now);
            if (ln.kind == "vine")
            {
                PlantFx.Vine(WorldFrame.FromWorld(ln.a), WorldFrame.FromWorld(ln.b), ln.grow, life);
                Sfx.Play("trap", 0.6f, 0.7f);
                return;
            }
            var go = Prim(PrimitiveType.Cube, new Color(1f, 0.15f, 0.15f, 0.45f), true);
            var a = ln.a; a.y = 0.02f; var b = ln.b; b.y = 0.02f; var d = b - a; float len = Mathf.Max(0.1f, d.magnitude);
            go.transform.position = WorldFrame.FromWorld((a + b) / 2f);
            go.transform.rotation = WorldFrame.RotFromWorld(Quaternion.LookRotation(d / len, Vector3.up));
            go.transform.localScale = new Vector3(Mathf.Max(0.3f, ln.width * 2f), 0.004f, len);
            laneGo[ln] = go;
            if (Battle.FlatDistance(ln.a, Me.Feet) < 7f) Sfx.Play("warn", 0.5f, 0.9f);
        }

        /// <summary>
        /// 同一主題的場景變化 0～2（使用者要求：同一關多幾個不同場景）：
        ///   故事：x-1、x-2＝0，x-3、x-4＝1，x-5、x-6＝2；副本：地點 id 的雜湊；無盡：每 3 波換一次
        /// </summary>
        int SceneVariant
        {
            get
            {
                if (pendingStage != null)
                {
                    var parts = (pendingStage.id ?? "").Split('-');   // 「章-關」：第 1、2 關＝0，3、4 關＝1，5、6 關＝2
                    return parts.Length == 2 && int.TryParse(parts[1], out var no) ? Mathf.Clamp((no - 1) / 2, 0, 2) : 0;
                }
                if (drun != null && drun.node != null) return ((drun.node.id ?? "").GetHashCode() & 0x7fffffff) % 3;
                return battle != null ? ((battle.wave - 1) / 3) % 3 : 0;
            }
        }

        /// <summary>場景：無盡模式第 1～10 波是熔岩火山（地板＋遠方背景＋火星）</summary>
        void UpdateScene()
        {
            // 主題：第 1～10 波熔岩火山、11～20 波森林、21～30 波海上礁石，之後輪流
            int theme = endless && battle.wave >= 1 ? battle.Theme : -1;   // 副本的房間可以指定主題
            int roleTheme = theme;   // 2D 角色的輪廓光照主題
            if (exploreRun != null) theme = -1;   // 大地圖（副本、探索）有自己的地形和天空：不顯示 10m×10m 場地的主題場景（使用者回報破圖：紅天空、暗色大平板疊在地圖上）
            if (SkyStationNow >= 0) theme = -1;   // 天穹飛毯：不顯示主題場景（CarpetScene 取代）
            var poly = area.Polygon;
            float fy = poly.Count > 0 ? poly[0].y : area.FloorY;
            // 前三個場景在一開始（第 1 波倒數時）就全部建好：貼圖產生要花一點時間，避免換主題時卡頓
            // 角鬥場、黃土山道：用到才建（第 4、5 章的關卡一開始就是它們）
            bool early = theme >= 0 && theme <= 2;
            if (early && volcano == null) volcano = VolcanoScene.Create(poly, fy);
            if (early && forest == null) forest = ForestScene.Create(poly, fy);
            if (early && sea == null) sea = SeaScene.Create(poly, fy);
            if (theme == Battle.ArenaTheme && arenaScene == null) arenaScene = ArenaScene.Create(poly, fy);
            if (theme == Battle.CanyonTheme && canyon == null) canyon = CanyonScene.Create(poly, fy);
            int sv = SceneVariant;   // 同一主題的場景變化（Codex 做美術）
            if (volcano) volcano.SetVariant(sv); if (forest) forest.SetVariant(sv); if (sea) sea.SetVariant(sv);
            if (arenaScene) arenaScene.SetVariant(sv); if (canyon) canyon.SetVariant(sv);
            SpriteEnemyView.SetTheme(roleTheme);   // 2D 角色的輪廓光、遠處的空氣色跟著場景主題
            if (volcano) volcano.SetVisible(theme == 0);
            if (forest) forest.SetVisible(theme == 1);
            if (sea) sea.SetVisible(theme == 2);
            if (arenaScene) arenaScene.SetVisible(theme == Battle.ArenaTheme);
            if (canyon) canyon.SetVisible(theme == Battle.CanyonTheme);
        }

        /// <summary>寶箱怪的外觀：小怪骨架藏起來（動作、受擊、倒下照用），換上副本寶箱的模型（小一號）</summary>
        static void DressTreasure(MinionRig rig)
        {
            foreach (var r in rig.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            var chest = HazardArt.RoomProp("ev_chest_mimic", Color.white);
            chest.transform.SetParent(rig.transform, false);
            chest.transform.localScale = Vector3.one * 0.75f;
        }

        /// <summary>小怪的外觀：新的就生出來、跟著位置走、預備動作／出手／被打／倒下</summary>
        void UpdateMinionVisuals(float dt)
        {
            if (battle == null) return;
            var live = new HashSet<Fighter>();
            foreach (var m in battle.minions)
            {
                if (!m.Alive) continue;
                live.Add(m);
                if (!minionGo.TryGetValue(m, out var rig) || !rig)
                {
                    var model = DollEnemyFor(m,battle.Theme);
                    if(model!=null)
                    {
                        // The view owns its joints. Avoid generating a second, hidden minion.
                        rig=new GameObject("Actor "+model.sheet).AddComponent<MinionRig>();
                        BlobShadow.Attach(rig.transform,.32f,.26f);
                        DressSprite(m,rig,model);
                    }
                    else
                    {
                        rig=MinionRig.Create();
                        rig.SetVariant(m.minionKind);
                        rig.SetDress(battle.Theme);
                        if (m.treasure) DressTreasure(rig);
                        else if (MonsterVariants.IsSky(m.variant)) DressSky(m,rig);
                        else if (HasVariantArt(m.variant)) DressVariant(m,rig);
                        else if (m.variant>0 && MonsterVariants.Get(m.variant)!=null) MinionLook.Apply(rig,MonsterVariants.Get(m.variant));
                    }
                    if (m.isElite && !EliteCatalog.IsElite(m.minionKind)) rig.transform.localScale = Vector3.one * 1.5f;   // 無盡塔的精銳：大一號
                    minionGo[m] = rig; minionLastHp[m] = m.hp;
                    rig.transform.position = WorldFrame.FromWorld(m.Feet + Vector3.up * m.alt);
                    if(model==null)SpawnFade.Play(rig.gameObject);   // 淡入出現
                }
                // 食人花埋在地下：模型藏起來，地上只有一小圈葉子
                if (rig.gameObject.activeSelf == m.hidden) rig.gameObject.SetActive(!m.hidden);
                if (m.hidden)
                {
                    if (!leafRings.TryGetValue(m, out var lr) || !lr)
                    {
                        lr = Prim(PrimitiveType.Cylinder, new Color(0.35f, 0.7f, 0.25f, 0.55f), true);
                        lr.transform.localScale = new Vector3(0.9f, 0.01f, 0.9f);
                        leafRings[m] = lr;
                    }
                    lr.transform.position = WorldFrame.FromWorld(new Vector3(m.Feet.x, 0.015f, m.Feet.z));   // 跟著（被拉回場內時葉子圈一起過去）
                }
                else if (leafRings.TryGetValue(m, out var lr0)) { if (lr0) Destroy(lr0); leafRings.Remove(m); }
                var oldPos = rig.transform.position;
                var newPos = WorldFrame.FromWorld(m.Feet + Vector3.up * m.alt);   // 飛在空中／浮著／跳起來的高度
                var f = WorldFrame.DirFromWorld(m.forward); f.y = 0f;
                rig.transform.SetPositionAndRotation(newPos, f.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(f.normalized, Vector3.up) : rig.transform.rotation);
                UpdateEliteVisual(m, rig);   // 菁英怪的出招預警（2D 圖的菁英一樣要畫）
                if (m.treasure) { var cp = rig.GetComponentInChildren<RoomPropArt>(); if (cp) cp.Tick(m.hp, m.maxHp, false, Time.time); }   // 寶箱怪：被打中會晃
                rig.SetEating(m.lureUntil > 0f || (m.exMon != null && !m.exAware && (m.exForage || m.exIdleKind == 4)));   // 吃誘餌中、探索的怪在覓食／打盹：低頭（MinionRig.Pets.cs）
                bool jumped = (newPos - oldPos).magnitude > 2f;   // 虛空術士瞬移（隊友端也看得到）：兩邊都冒出傳送光
                if (jumped) { MinionRig.SpawnFx(oldPos); MinionRig.SpawnFx(newPos); Sfx.Play("dodge", 0.5f, 0.6f); }
                rig.MoveSpeed = jumped ? 0f : Mathf.Lerp(rig.MoveSpeed, (newPos - oldPos).magnitude / dt, 0.25f);
                var skyBody = SkyBody(m);
                if (skyBody)
                {
                    skyBody.MoveSpeed = rig.MoveSpeed;
                    skyBody.transform.position = SkyFeetOnCloth(newPos);   // 使用者回報：腳沉到飛毯下 → 貼著會晃動、會被踩凹的布面
                }
                TickVariantBody(m, rig);
                if (m.variant > 0) { var look = rig.GetComponent<MinionLook>(); if (look) look.Sneak = Battle.AssassinSneaking(m, Me) || (m.variant == 112 && Me != null && Battle.FlatDistance(m.Feet, Me.Feet) > 3f); }   // 刺客繞路中、霧行者離遠了：只看得到眼睛
                bool winding = m.windupUntil > 0f;
                if (winding && !minionWinding.Contains(m))
                {
                    if (battle.remoteEnemy && m.assassin && m.target == Me) OnBattleEvent("assassinwarn", Me.Feet, new Color(0.9f, 0.2f, 0.35f), "1");   // 合作（隊友）：刺客要從背後砍我
                    bool esw = m.variant <= 0 && battle.EsCasting(m);   // 一般小怪、菁英的第二招（預警由 EnemySkillFx 畫）
                    if (esw) esWinding.Add(m); else esWinding.Remove(m);
                    minionWinding.Add(m); rig.Windup(esw ? Mathf.Max(0.3f, m.windupUntil - battle.now) : EliteCatalog.IsElite(m.minionKind) && battle.EliteView(m) != null ? battle.EliteView(m).duration : battle.WindupOf(m.minionKind));
                    if (skyBody) skyBody.Windup(battle.WindupOf(m.minionKind));
                    VariantWindupStart(m, m.windupUntil - battle.now);
                    if (battle.remoteEnemy && Battle.IsSpecial(m.minionKind) && !esw)   // 合作（隊友）：稀有怪預備大招 → 一樣跳出「跳起來／蹲下」
                        OnBattleEvent("specialwarn", m.Feet, Skills.All[Battle.SpecialSkillId(m.minionKind)].color, Battle.SpecialNeedsJump(m.minionKind) ? "⬆ 跳起來！（或離遠一點）" : "⬇ 蹲下！（或離遠一點）");
                }   // 預備時間＝這種小怪真正的預備時間（出手時剛好擺到位）
                else if (!winding && minionWinding.Contains(m))
                {
                    bool wasEs = esWinding.Remove(m);
                    minionWinding.Remove(m); rig.Attack(); if (skyBody) skyBody.Attack(); VariantWindupEnd(m);
                    // 特殊敵人的橫掃：胸口高度的弧光（Codex 的特效；震環在 UpdateQuakeVisuals 接）
                    if (m.Alive && Battle.IsSpecial(m.minionKind) && !Battle.SpecialNeedsJump(m.minionKind) && !wasEs)
                        MinionRig.SweepArcFx(WorldFrame.FromWorld(new Vector3(m.Feet.x, 0f, m.Feet.z)), WorldFrame.DirFromWorld(m.lockFwd != Vector3.zero ? m.lockFwd : m.forward),
                            Battle.SpecialRadius(m.minionKind), Battle.SpecialArcHalf(m.minionKind) * 2f, 1.2f, m.minionKind == 20 ? new Color(0.35f, 0.9f, 1f, 0.7f) : new Color(1f, 0.68f, 0.28f, 0.7f));
                }
                // 近身重擊預備中：地上的紅色受擊範圍（越接近出手越亮；走出紅圈就打不到）
                if (winding && Battle.HasMeleeWarnDisc(m.minionKind) && m.Alive && !Battle.HasEnemySkills(m.variant) && !esWinding.Contains(m))
                {
                    if (!minionWarn.TryGetValue(m, out var wg) || !wg) { wg = Prim(PrimitiveType.Quad, new Color(1f, 0.1f, 0.05f, 0.3f), true); wg.GetComponent<MeshFilter>().sharedMesh = FanMesh(Battle.WarnArcHalf(m.minionKind)); minionWarn[m] = wg; }   // 前方扇形（特殊敵人：半圓／整圈）
                    float rr = Battle.MeleeStrikeRadius(m.minionKind), wu = battle.WindupOf(m.minionKind);
                    float pr = Mathf.Clamp01(1f - (m.windupUntil - battle.now) / Mathf.Max(0.1f, wu)), pk = 0.5f + 0.5f * Mathf.Sin(Time.time * (6f + 12f * pr));
                    wg.SetActive(true);
                    wg.transform.position = WorldFrame.FromWorld(new Vector3(m.Feet.x, 0.02f, m.Feet.z));
                    var fdir = WorldFrame.DirFromWorld(m.lockFwd != Vector3.zero ? m.lockFwd : m.forward); fdir.y = 0f;
                    if (fdir.sqrMagnitude > 1e-6f) wg.transform.rotation = Quaternion.LookRotation(fdir.normalized, Vector3.up);
                    wg.transform.localScale = new Vector3(rr, 1f, rr);
                    wg.GetComponent<Renderer>().material.color = new Color(1f, 0.12f, 0.05f, (0.18f + 0.35f * pr) * (0.6f + 0.4f * pk));
                }
                else if (minionWarn.TryGetValue(m, out var wg0) && wg0) wg0.SetActive(false);
                if (minionLastHp.TryGetValue(m, out var lh) && m.hp < lh - 0.01f)
                {
                    rig.PlayHit(); if (skyBody) skyBody.PlayHit(); VariantHit(m);
                    // 每掉 1/3 血：受擊硬直動作（往後仰、退一步；這次攻擊被取消）。用血量判斷，隊友的手機也看得到
                    if (m.Alive && Battle.StaggerTierOf(m.hp, m.maxHp) > Battle.StaggerTierOf(lh, m.maxHp))
                    {
                        // Codex 的各模型專屬受擊動作（小怪、支援／人形／稀有、天空敵人）；StaggerJolt 留給沒有專屬動作的模型
                        var dollView=SpriteBody(m); if(dollView)dollView.Stagger(Battle.StaggerTime);
                        rig.PlayStagger(Battle.StaggerTime); if (skyBody) skyBody.PlayStagger(Battle.StaggerTime);
                        var vb = VariantBody(m); if (vb) vb.PlayStagger(Battle.StaggerTime);
                        floaters.Add(new Floater { posMap = m.Chest + Vector3.up * 0.3f, text = "受擊！", color = new Color(1f, 0.85f, 0.45f), born = Time.time });
                        Sfx.Play("hit", 0.8f, 0.7f);
                    }
                }
                minionLastHp[m] = m.hp;
            }
            foreach (var kv in new List<KeyValuePair<Fighter, MinionRig>>(minionGo))
                if (!live.Contains(kv.Key))
                {
                    if (kv.Value) { kv.Value.SetDead(true); Destroy(kv.Value.gameObject, 1.2f); }
                    if (skyBodies.TryGetValue(kv.Key, out var deadSky)) { if (deadSky) deadSky.SetDead(true); skyBodies.Remove(kv.Key); }
                    VariantDead(kv.Key);
                    minionGo.Remove(kv.Key); minionLastHp.Remove(kv.Key); minionWinding.Remove(kv.Key); esWinding.Remove(kv.Key);
                    if (minionWarn.TryGetValue(kv.Key, out var wgo)) { if (wgo) Destroy(wgo); minionWarn.Remove(kv.Key); }
                    if (aimLines.TryGetValue(kv.Key, out var dl)) { if (dl) Destroy(dl); aimLines.Remove(kv.Key); }
                    if (leafRings.TryGetValue(kv.Key, out var lr1)) { if (lr1) Destroy(lr1); leafRings.Remove(kv.Key); }
                }
            UpdateWarnRings();
            UpdateEnemyCueViews();   // 敵人招式的預警（SoloBattle.EnemySkills.cs）
        }
        readonly Dictionary<Fighter, GameObject> leafRings = new Dictionary<Fighter, GameObject>();

        /// <summary>地上的紅圈預警（跳躍魚的落點水花、海鳥俯衝的影子、水母放電）：到時間就消失</summary>
        class WarnRing { public GameObject go; public float until, born; }
        readonly List<WarnRing> warnRings = new List<WarnRing>();
        void AddWarnRing(Vector3 atW, float radius, float seconds, Color c)
        {
            var go = Prim(PrimitiveType.Cylinder, c, true);
            go.transform.localScale = new Vector3(radius * 2f, 0.01f, radius * 2f);
            go.transform.position = WorldFrame.FromWorld(new Vector3(atW.x, 0.02f, atW.z));
            warnRings.Add(new WarnRing { go = go, until = Time.time + seconds, born = Time.time });
        }
        void UpdateWarnRings()
        {
            for (int i = warnRings.Count - 1; i >= 0; i--)
            {
                var w = warnRings[i];
                if (!w.go || Time.time >= w.until) { if (w.go) Destroy(w.go); warnRings.RemoveAt(i); continue; }
                float pr = Mathf.Clamp01((Time.time - w.born) / Mathf.Max(0.1f, w.until - w.born));
                var mat = w.go.GetComponent<Renderer>().material; var c = mat.color; c.a = (0.2f + 0.4f * pr) * (0.7f + 0.3f * Mathf.Sin(Time.time * (6f + 10f * pr))); mat.color = c;
            }
        }
        void ClearWarnRings() { foreach (var w in warnRings) if (w.go) Destroy(w.go); warnRings.Clear(); foreach (var lr in leafRings.Values) if (lr) Destroy(lr); leafRings.Clear(); }

        /// <summary>地裂重擊的特效：地面衝擊波、爆炸聲、離得近就震動</summary>
        void BossSlamFx(Vector3 feetW)
        {
            bool forestBoss = battle.Theme == 1;
            BossRig.SlamShockwave(WorldFrame.FromWorld(feetW), Skills.All[forestBoss ? "p_stomp" : "b_slam"].areaRadius, forestBoss ? new Color(0.45f, 0.75f, 0.2f) : new Color(1f, 0.35f, 0.1f));
            float d = Battle.FlatDistance(feetW, Me.Feet);
            if (d < 6f) { Haptics.Play(Haptics.Kind.Heavy); Kick(Mathf.Lerp(24f, 8f, d / 6f), 0f); }
        }

        /// <summary>戰鬥結束時顯示一次結果（合作模式：Boss 倒下＝勝利；兩人都倒下＝失敗）</summary>
        void ShowResult()
        {
            if (resultShown || Watching) return;   // 觀眾：結算看房主送來的 wover，不拿獎勵
            resultShown = true;
            GUIUtility.hotControl = 0;   // 戰鬥最後一刻手指還按在技能卡上：放掉，結算按鈕才點得到
            infoSkill = null;
            if (endless && battle != null) TrackProgress();   // 先算這一刻的擊倒（打倒最後的 Boss／小怪的同一幀就結算了，掉落要在發獎勵前擲）
            if (endless && battle != null && PetsAllowed) { FlushPetXp(); RollFoodDrops(); }   // 寵物：經驗存檔、通關掉飼料
            SaveExercise();
            if (endless && IsJobTrial)
            {
                // 初心者轉職試煉・實戰：三波都打倒＝通過（給一點經驗，經驗卡在 10 級也沒關係）
                if (battle.stageCleared)
                {
                    string loot = GrantLoot("轉職試煉・實戰通過", false);
                    JobTrialPassed(1);
                    Sfx.Play("win"); Haptics.Play(Haptics.Kind.Success);
                    Say("🎉 轉職試煉全部通過！回職業工會正式轉職" + (loot.Length > 0 ? "\n" + loot : ""), 99f);
                }
                else { LoseLoot(); Say("💀 試煉沒有通過…休息一下再來挑戰（可以重複挑戰）", 99f); Sfx.Play("lose"); Haptics.Play(Haptics.Kind.Warning); }
                return;
            }
            if (endless && IsTrial)
            {
                // 轉職試煉：通過 → 可以在職業工會選進階職業
                var st = storyStage;
                if (battle.stageCleared)
                {
                    string loot = GrantLoot("轉職試煉通過", false);
                    int tUps = 0;
                    if (prof != null) { prof.trialPassed = true; tUps = prof.AddXp(st.xp); Progress.SaveChar(prof); }
                    BuildVictory("轉職試煉通過", "trial_" + myClass, 240f, st.xp, tUps, "回職業工會選擇進階職業");
                    Say($"🏆 通過轉職試煉！回職業工會選擇進階職業" + (loot.Length > 0 ? "\n" + loot : ""), 99f);
                    Sfx.Play("win"); Haptics.Play(Haptics.Kind.Success);
                    ShowDialogue(st.after, null);
                }
                else { LoseLoot(); Say("💀 試煉失敗…準備好再來挑戰（可以直接再挑戰，不用再付報名費）", 99f); Sfx.Play("lose"); Haptics.Play(Haptics.Kind.Warning); }
                return;
            }
            if (endless && exploreRun != null && !exploreRun.IsDungeon) { ExploreResult(); return; }   // 故事探索（SoloBattle.Explore.cs）
            if (endless && dungeon != null && dungeon.story == null)
            {
                // 副本：通關 → 每個房間保底一件稀有以上、最後的首領保底一件史詩套裝（物品等級＝副本等級）
                var d = dungeon;
                if (!battle.stageCleared && d.IsChapter) { ChapterDied(); return; }   // 第一大關倒下：損失經驗、下次從入口重來（SoloBattle.Chapter.cs）
                if (battle.stageCleared)
                {
                    if (d.IsChapter) ChapterWon();
                    bool first = !Dungeons.IsCleared(d.id);
                    Dungeons.MarkCleared(d.id);
                    // 走過的戰鬥地點（寶箱不算）：每個保底一件
                    var fought = new List<DungeonRoom>();
                    if (exploreRun != null && exploreRun.IsDungeon) { foreach (var a in exploreRun.map.areas) if ((a.cleared || a.IsBoss && a.entered) && !a.IsChest) fought.Add(a.node); pendingGold += exploreRun.gold; for (int c = 0; c < exploreRun.chestsFound; c++) pendingItems.Add(ItemGen.Make(dropRng, d.level + battle.levelBoost, Mathf.Max(2, ItemGen.RollRarity(dropRng, 0f, 2)), myClass)); }   // 副本大地圖：清除過的戰鬥地點；走道的藏寶箱：金幣＋每個一件稀有以上
                    else if (drun != null) { foreach (var r in drun.path) if (!r.IsChest) fought.Add(r); } else fought.AddRange(d.rooms);
                    for (int i = 0; i < fought.Count; i++)
                    {
                        bool last = i == fought.Count - 1;
                        if(InGallery && last)continue;
                        ItemGen.SetTheme = d.ThemeOf(fought[i]);
                        pendingItems.Add(ItemGen.Make(dropRng, d.level + (InGallery ? 0 : battle.levelBoost), last ? 3 : Mathf.Max(2, ItemGen.RollRarity(dropRng, 0f, 2)), myClass));
                        // 人數加成：每個房間有（倍率−1）的機會多掉一件（稀有度照常擲，越稀有越難掉）
                        if (dropRng.NextDouble() < Dungeons.LootMul(coop ? 1 + PeerIds.Count : 1) - 1f)
                            pendingItems.Add(ItemGen.Make(dropRng, d.level + (InGallery?0:battle.levelBoost), ItemGen.RollRarity(dropRng, 0f, 0), myClass));
                    }
                    GalleryRewards();
                    float drmul = 1f + battle.levelBoost / (2f * LevelPerDifficulty);   // 普通 ×1.5、困難 ×2
                    pendingGold += Mathf.RoundToInt((InGallery ? 300 : 60) * d.level * drmul);
                    string loot = GrantLoot($"{d.name} 通關", false);
                    if(InGallery)loot=$"通關時間 {galleryClock.finishSeconds:0.0} 秒\n"+loot;
                    int xp = Mathf.RoundToInt(40 * d.level * drmul);
                    int ups = prof != null ? prof.AddXp(xp) : 0;
                    if (prof != null) Progress.SaveChar(prof);
                    int over = (prof != null ? prof.level : 1) - d.level;
                    BuildVictory($"{d.name} 通關", "dg_" + d.id, fought.Count * 75f, xp, ups, InGallery ? $"通關時間 {galleryClock.finishSeconds:0.0} 秒・最快 {TrapGallery.BestSeconds:0.0} 秒" : over >= 8 ? $"掉落的裝備是 Lv{d.level}，比你低 {over} 級" : first ? "首次通關！" : null);
                    Say($"🏰 {d.name} 通關！獲得經驗 {xp}" + (ups > 0 ? $"，升到 Lv{prof.level}！" : "") + (first ? "（首次通關）" : "")
                        + (loot.Length > 0 ? "\n" + loot : "") + (over >= 8 ? $"\n（掉落的裝備是 Lv{d.level}，比你低 {over} 級）" : ""), 99f);
                    Sfx.Play("win"); Haptics.Play(Haptics.Kind.Success);
                    if (!Story.IsSeen("dg!" + d.id)) { Story.MarkSeen("dg!" + d.id); var ev = StoryVideo.ForDungeonEnd(d.id); StoryVideo.Play(ev, () => ShowDialogue(ev != null && !d.IsChapter ? new List<StoryLine>() : d.after, null)); }   // 結局影片（有就播，播完不再跳同樣的對話）
                }
                else if (drun != null && drun.failed) { LoseLoot(); Say($"💀 {drun.failText}\n（保護目標倒下就算失敗：小怪會優先撲向他，記得幫他擋）", 99f); Sfx.Play("lose"); Haptics.Play(Haptics.Kind.Warning); }
                else { LoseLoot(); Say($"💀 {d.name} 失敗…副本的敵人跟著人數變多（最少以 2 人計算），等級再高一點或找夥伴一起來吧", 99f); Sfx.Play("lose"); Haptics.Play(Haptics.Kind.Warning); }
                return;
            }
            if (endless && storyStage != null && !towerRun)
            {
                // 故事關卡：通關 → 記錄、給經驗、結束對話；失敗 → 可以再挑戰
                var st = storyStage;
                if (battle.stageCleared)
                {
                    bool guest = StoryCoop && !NetIsHost;   // 故事合作的隊友：故事進度不變（只有房主推進）；經驗、金幣、戰利品照拿
                    bool first = !guest && !Story.IsCleared(st.id);
                    if (!guest) Story.MarkCleared(st.id, difficulty);   // 記下在哪個難度通關（簡單全破開普通、普通全破開困難）
                    float rmul = 1f + battle.levelBoost / (2f * LevelPerDifficulty);   // 普通 ×1.5、困難 ×2
                    int stXp = Mathf.RoundToInt(st.xp * rmul);
                    pendingGold += Mathf.RoundToInt(Economy.StageGold(st) * rmul * (1f + gambleBonus));   // 鬥場賭局：每張詛咒卡 +30%
                    string bonusNote = GrantStageBonus(st, rmul);   // 小目標達成：額外金幣＋試煉幣
                    bonusNote += GrantStageRating(st, rmul);        // 評等 S／A：額外獎勵（SoloBattle.StageRating.cs）
                    bonusNote += GrantStageMedals(st);              // 故事小關的地圖：三枚勳章（SoloBattle.StagePuzzles.cs）
                    string loot = GrantLoot($"{st.title} 通關", false) + bonusNote;
                    if (prof != null)
                    {
                        int ups = prof.AddXp(stXp);
                        int xb = prof.xp; ups += TopUpLevel(prof, StageLevelFloor(st.id)); stXp += prof.xp - xb;   // 初心者路線：1-1→7 級、1-2→9 級、1-3→10 級（SoloBattle.NoviceRoute.cs）
                        Progress.SaveChar(prof);
                        int nWaves = Mathf.Max(1, st.toWave - st.fromWave + 1);
                        BuildVictory($"{st.title} 完成", "st_" + st.id, st.toWave % 10 == 0 && nWaves == 1 ? 120f : 45f * nWaves, stXp, ups, first ? null : "再次通關");
                        Say($"🏆 {st.title} 完成！獲得經驗 {stXp}" + (ups > 0 ? $"，升到 Lv{prof.level}！" : "") + (first ? "" : "（再次通關）") + (loot.Length > 0 ? "\n" + loot : ""), 99f);
                    }
                    Sfx.Play("win"); Haptics.Play(Haptics.Kind.Success);
                    if (first && !NetMode) OnStoryFirstClear(st);   // 1-1：回村子學招式、點技能和能力值、出發 1-2；1-3：轉職（SoloBattle.Walkthrough.cs）
                    if (guest) { }   // 故事合作的隊友：不播結尾（故事進度是房主的）
                    else if (!Story.IsSeen(st.id + "!")) { Story.MarkSeen(st.id + "!"); StoryVideo.Play(StoryVideo.For(st.id, false), () => ShowDialogue(st.after, null)); }   // 結尾（影片＋對話）也只自動播一次
                }
                else { LoseLoot(); Say($"💀 {st.title} 失敗…" + StoryFailNote() + "再挑戰一次吧（戰利品沒拿到）", 99f); Sfx.Play("lose"); Haptics.Play(Haptics.Kind.Warning); }
                return;
            }
            if (endless && towerRun)
            {
                // 無盡塔：5 波打完＝挑戰成功（結算戰利品、記錄進度，之後回到塔外）；倒下＝這 5 波的戰利品沒了
                int to = towerFrom + TowerBlock - 1;
                int reached = battle.stageCleared ? to : battle.wave - 1;   // 打完的最高一波
                if (reached > PlayerPrefs.GetInt(CharacterSlots.Key("sd_tower_best"), 0)) PlayerPrefs.SetInt(CharacterSlots.Key("sd_tower_best"), reached);
                if (battle.stageCleared)
                {
                    TowerBlocks = Mathf.Max(TowerBlocks, to / TowerBlock);
                    pendingGold += 40 * to;
                    string loot = GrantLoot($"無盡塔 第 {towerFrom}～{to} 波", false);
                    int txp = 30 * to, tups = prof != null ? prof.AddXp(txp) : 0;
                    if (prof != null) Progress.SaveChar(prof);
                    BuildVictory($"🗼 挑戰成功！第 {towerFrom}～{to} 波", "tower_" + to, 60f * TowerBlock, txp, tups, $"下一次從第 {to + 1} 波開始");
                    Say($"🏆 挑戰成功！無盡塔第 {towerFrom}～{to} 波" + (loot.Length > 0 ? "\n" + loot : ""), 99f);
                    Sfx.Play("win"); Haptics.Play(Haptics.Kind.Success);
                }
                else { LoseLoot(); Say($"💀 在第 {battle.wave} 波倒下…這 5 波的戰利品沒拿到（進度停在第 {towerFrom - 1} 波）", 99f); Sfx.Play("lose"); Haptics.Play(Haptics.Kind.Warning); }
                return;
            }
            if (endless)
            {
                // 無盡模式：結算（波次、擊倒數、存活時間），記錄最佳；倒下時這一波還沒過關的戰利品沒了
                if (pendingItems.Count > 0 || pendingGold > 0) { pendingItems.Clear(); pendingGold = 0; }
                int score = battle.wave * 100 + battle.bossKills * 500 + battle.kills * 10;
                int best = PlayerPrefs.GetInt(CharacterSlots.Key("sd_endless_best"), 0);
                bool record = score > best;
                if (record) PlayerPrefs.SetInt(CharacterSlots.Key("sd_endless_best"), score);
                int sec = Mathf.FloorToInt(battle.now);
                Say($"♾ 遊戲結束：撐到第 {battle.wave} 波・擊倒小怪 {battle.kills}、Boss {battle.bossKills}・存活 {sec / 60}:{sec % 60:00}・分數 {score}" + (record ? "　🎉 新紀錄！" : $"（最佳 {best}）"), 99f);
                Sfx.Play(record ? "win" : "lose"); Haptics.Play(Haptics.Kind.Warning);
                return;
            }
            bool win = !En.Alive; int bossXp = 0, bossUps = 0;
            Say(win ? (bossMode ? $"🏆 討伐成功！{En.name}倒下了" : "🏆 勝利！") : (coop ? "💀 全滅…" : "💀 敗北…"), 99f);
            if (win && bossMode)
            {
                GrantWorldBossReward();   // 世界 Boss：史詩以上＋試煉幣
                // Boss 模式：打贏保底一件稀有以上的裝備（物品等級跟著角色等級）＋金幣
                if (prof == null) prof = Progress.Char(myClass);
                TryDrop(true); pendingGold += Economy.BossGold(10);
                GrantLoot("討伐成功", false);
                bossXp = 25 * prof.level; bossUps = prof.AddXp(bossXp);   // 經驗也算進故事模式的角色
                Progress.SaveChar(prof);
            }
            if (win && !dummyMode) BuildVictory(bossMode ? $"討伐成功！{En.name}倒下了" : NetMode ? "對戰勝利！" : $"擊敗{En.name}！",
                bossMode ? $"boss_{difficulty}{(coop ? "_coop" : "")}" : NetMode ? "pvp" : $"ai_{enemyClassUsed}_{difficulty}", bossMode ? 150f : 60f, win && bossMode ? bossXp : 0, win && bossMode ? bossUps : 0);
            Sfx.Play(win ? "win" : "lose");
            Haptics.Play(win ? Haptics.Kind.Success : Haptics.Kind.Warning);
        }

        /// <summary>GameRoot 轉來的對戰訊息</summary>
        public void OnNet(Msg m)
        {
            if (Watching) { OnNetWatch(m); return; }   // 觀戰端（SoloBattle.Watch.cs）
            if (m.pid == 0) { lastHostMsgAt = Time.time; if (phase == Phase.Fighting && !InIntro) hostHeard = true; }   // 房主還在（CheckHostAlive）
            if (OnNetStoryCoop(m)) return;              // 故事合作：開打、每秒傷害、擲骰（SoloBattle.StoryCoop.cs）
            switch (m.t)
            {
                case "mode":
                    bool wasStory = netStory && netStoryId == m.k && m.e == 4;
                    coop = remoteCoop = m.e >= 1; netEndless = remoteEndless = m.e == 2; netDungeon = m.e == 3; netStory = m.e == 4;
                    if (!wasStory) localReady = false;
                    if (netDungeon && Dungeons.Get(m.k) != null) netDungeonId = m.k;
                    if (netStory) { if (Story.Find(m.k ?? "") != null) netStoryId = m.k; difficulty = Mathf.Clamp(m.hp, 0, 2); if (wasStory) return; Say($"房主選了：📖 故事 {netStoryId}（{DiffNames[difficulty]}）", 2.5f); return; }
                    Say(m.e == 3 ? $"對方選了：🏰 副本「{Dungeons.Get(netDungeonId)?.name}」" : m.e == 2 ? "對方選了：♾ 無盡（合作）" : coop ? "對方選了：🤝 合作打 Boss" : "對方選了：⚔ 對戰", 2.5f);
                    return;
                case "dstart":
                    // 房主按了「開始副本」：大家一起開打（難度跟房主）
                    if (NetIsHost) return;
                    if (Dungeons.Get(m.k) != null) netDungeonId = m.k;
                    difficulty = Mathf.Clamp(m.e, 0, 2);
                    localReady = remoteReady = false;
                    foreach (var pi0 in peerInfo.Values) pi0.ready = false;
                    coop = true; netDungeon = true; netEndless = false;
                    StartDungeonRun(Dungeons.Get(netDungeonId), true);
                    return;
                case "ready":
                    remoteClass = m.k; remoteLoadout = m.ks; remoteReady = true; remoteCoop = m.e >= 1; remoteEndless = m.e == 2;
                    if (!peerInfo.TryGetValue(m.pid, out var rpi)) peerInfo[m.pid] = rpi = new PeerInfo();
                    rpi.cls = m.k; rpi.loadout = m.ks; rpi.ready = true; rpi.mode = m.e; rpi.adv = string.IsNullOrEmpty(m.a) ? null : m.a; rpi.gear = m.g; rpi.maxHp = m.hp; rpi.acc = m.s;   // s：對手的命中率
                    if (phase != Phase.Fighting) Say(PeerIds.Count > 1 ? $"{PeerName(m.pid)}已準備好（{ReadyCount()}/{PeerIds.Count}）" : "對手已準備好", 2f);
                    TryStartNet();
                    return;
            }
            if (battle == null || !NetMode) return;
            if (!coop)
                switch (m.t)
                {
                    case "clash": battle.ApplyRemoteClash(m.id, m.e); return;          // 斬擊被我的法術突破
                    case "cls": battle.ApplyRemoteClashStart(m.id, m.e, m.s); return;  // 法術角力開始（房主）
                    case "clss": battle.ApplyRemoteClashState(m.s); return;
                    case "cle": battle.ApplyRemoteClashEnd(m.e); return;
                    case "clp": battle.RemoteClashPulse(m.e); return;                  // 對手推了一下（e：飛進去的法術攻擊力，0＝手勢）
                    case "chip": battle.ApplyRemoteChip(m.id, m.e); return;            // 對手的小法球削了我的法術
                }
            if (m.t == "slice")
            {
                // 劍士斬開了法術。合作：id＝發射者 pid 空間的編號；是我的就移除我自己的那發，否則移除遠端的那發
                if (coop) { if (m.id / IdSpace == MyPid) battle.ApplyRemoteSlice(m.id % IdSpace, true); else battle.ApplyRemoteSlice(m.id, false); }
                else battle.ApplyRemoteSlice(m.id, m.ok);
                return;
            }
            if (coop) { OnNetCoop(m); return; }
            switch (m.t)
            {
                case "act": PeerAct(m.pid, m.k, m.ok, m.d, m.rad > 0.5f); break;   // 對手的 3D 角色做出放招／揮武器動作
                case "cast2":
                    if (Skills.All.TryGetValue(m.k, out var cs))
                    {
                        float elapsed = (float)((SharedClock?.Invoke() ?? m.t0) - m.t0);
                        battle.AddRemoteProjectile(m.id, cs, PeerCastFrom(m.pid, m.p), m.d, Mathf.Clamp(elapsed, 0f, 1f), m.ok, m.rad, m.s);
                    }
                    break;
                case "hit2":
                    if (Skills.All.TryGetValue(m.k, out var hs))
                    {
                        bool isTrap = m.id < 0;
                        if (!isTrap && battle.WasSliced(m.id)) break;   // 我已經斬開的那發不算
                        if (isTrap) battle.RemoveRemoteTrap(-m.id); else battle.RemoveRemoteProjectile(m.id);
                        bool countered = battle.ApplyRemoteHit(hs, m.dmg, m.p, isTrap);
                        if (!countered) battle.ApplyProcs(Me, m.e, m.p);   // 對手的箭附加的出血／中毒／沉默
                        NetSend?.Invoke(new Msg { t = "hp2", hp = Mathf.CeilToInt(Me.hp), ok = countered });
                    }
                    break;
                case "pet":
                    battle.AddRemotePet(m.id, m.k, En, m.p, m.s);
                    break;
                case "petgone":
                    battle.RemoveRemotePet(m.id);
                    break;
                case "burn2":
                    // 對手的火海燒到我
                    battle.ApplyRemoteBurn(m.dmg, m.p);
                    NetSend?.Invoke(new Msg { t = "hp2", hp = Mathf.CeilToInt(Me.hp) });
                    break;
                case "hp2":
                    En.hp = m.hp;
                    if (m.ok) Say("對手反擊！法術被打回來了", 2f);
                    break;
                case "trap2":
                    if (Skills.All.TryGetValue(m.k, out var ts)) battle.AddRemoteTrap(m.id, ts, m.p, m.s);
                    break;
                case "trapgone":
                    battle.RemoveRemoteTrap(m.id);
                    break;
                case "shotwarn":
                    // 對手遠程普攻的瞄準預警線
                    if (m.pts != null && m.pts.Length >= 2 && En != null) ShowShotLine(En, m.pts[0], m.pts[1]);
                    break;
                case "slash":
                    // 對手（劍士、刺客）的刀線：預警＝紅線，出手＝白光（傷害由對手那邊判定）
                    if (m.pts != null && m.pts.Length >= 3 && En != null)
                    {
                        if (m.ok) En.windupUntil = battle.now + m.s;
                        ShowSlashLine(En, m.pts[0], m.pts[1], m.pts[2], m.ok);
                    }
                    break;
                case "dispel":
                    // 對手的抗拒法環：我站在圈內就被打斷
                    SpellFx.DispelRing(WorldFrame.FromWorld(m.p), m.rad, Skills.All["dispel"].color);
                    Sfx.Play("block", 0.8f, 0.7f);
                    battle.DispelAt(Me, m.p, m.rad);
                    break;
                case "state":
                    // 對手的詠唱、狀態（顯示用）
                    En.hp = m.hp;
                    if (!string.IsNullOrEmpty(m.k) && Skills.All.TryGetValue(m.k, out var chs))
                    {
                        if (En.charging != chs) En.charging = chs;
                        En.chargeStart = battle.now - m.s * chs.charge;
                    }
                    else En.charging = null;
                    float hold = battle.now + 0.4f;
                    En.blockUntil = (m.e & 1) != 0 ? hold : 0f;
                    En.shieldUntil = (m.e & 2) != 0 ? hold : 0f;
                    En.counterUntil = (m.e & 4) != 0 ? hold : 0f;
                    // 對手伏擊中（顯示警告用；出手由對手判定）
                    if ((m.e & 8) != 0)
                    {
                        if (En.armed == null) En.armed = En.loadout.Find(x => x.releaseNear) ?? Skills.All["backstab"];
                        En.armedUntil = hold;
                    }
                    else En.armed = null;
                    // 對手蹲下／側跨閃避（我判定命中時要算進去）
                    En.crouching = (m.e & 16) != 0;
                    remoteSeesMe = (m.e & 128) != 0; remoteSeenAt = Time.time;
                    En.armorUntil = (m.e & 64) != 0 ? hold : 0f;
                    if ((m.e & 32) != 0) En.dodgeUntil = battle.now + 0.15f;
                    break;
            }
        }

        string PeerName(int pid) => pid == 0 ? "房主" : $"隊友{pid}";
        int ReadyCount() { int n = 0; foreach (var pid in PeerIds) if (peerInfo.TryGetValue(pid, out var pi) && pi.ready) n++; return n; }

        void SendState()
        {
            if (!NetMode || battle == null || Time.time < nextState) return;
            nextState = Time.time + 0.1f;
            var me = Me; float now = battle.now;
            int e = (me.blockUntil > now ? 1 : 0) | (me.shieldUntil > now ? 2 : 0) | (me.counterUntil > now ? 4 : 0) | (me.armed != null ? 8 : 0)
                | (me.crouching ? 16 : 0) | (me.dodgeUntil > now ? 32 : 0) | (me.armorUntil > now ? 64 : 0)
                | (enemyOnScreen ? 128 : 0);   // 我的鏡頭拍到對手（對手的刺殺流派用：被看見就不算躲開）
            NetSend?.Invoke(new Msg { t = "state", k = me.charging != null ? me.charging.id : "", s = battle.ChargeProgress(me), hp = Mathf.CeilToInt(me.hp), e = e });
        }
        public void Hide() { EndBattle(); phase = Phase.Hidden; }

        /// <summary>設定選單的「回首頁」：關掉戰鬥、故事地圖、城鎮、對話、整備、所有視窗</summary>
        public void ResetToHome()
        {
            if (Watching) StopWatch();
            StoryVideo.Stop();
            Hide();
            storyMapOpen = false; charOpen = false; infoSkill = null; prepGo = null;
            dlg = null; dlgDone = null;
            if (townWalk.Active) townWalk.Leave();
            NetMode = false; RemotePlay = false; coop = false; localReady = false;
            PeerIds.Clear(); NetPeers.Clear(); peerInfo.Clear();
        }

        // ================================================================ 開戰
        void StartBattle()
        {
            if (enemyClass == "story")
            {
                // 故事模式：在結算畫面按「再挑戰」＝重打這一關；否則打開故事地圖
                if (phase == Phase.Over && storyStage != null) StartStageBattle();
                else EnterStory();   // 進村子（第一次玩：先序章＋教學）
                return;
            }
            storyStage = null;
            if (enemyClass == "boss" || enemyClass == "endless") { StartBossBattle(false, enemyClass == "endless"); return; }
            if (enemyClass == "daily") { StartDaily((DailyChallenge.Kind)Mathf.Clamp(dailyPick, 0, DailyChallenge.KindCount - 1)); return; }
            if (enemyClass == "tutorial") { StartTutorial(); return; }
            if (enemyClass == "dungeon") { SaveChoices(); storyMapOpen = true; world.OpenTown(world.town); world.screen = WorldUI.Screen.Dungeon; return; }   // 打開副本清單
            if (!NetMode && entry == Entry.Practice && !PracticeEnemy(enemyClass)) enemyClass = "random";
            if (GateArea(StartBattle)) return;   // 練習對戰：先重新放置場地
            SaveChoices();
            EndBattle();
            enemyClassUsed = enemyClass == "random" ? Skills.ClassOrder[UnityEngine.Random.Range(0, Skills.ClassOrder.Length)] : enemyClass;
            var ec = Skills.Classes.TryGetValue(enemyClassUsed, out var found) ? found : DummyClass;
            // 敵人隨機帶 3 個技能（至少 2 個攻擊）
            var attacks = new List<string>(); var guards = new List<string>();
            foreach (var id in ec.skills) (Skills.All[id].type == SkillType.Self ? guards : attacks).Add(id);
            Shuffle(attacks); Shuffle(guards);
            var enemySkills = new List<string>(attacks.GetRange(0, Mathf.Min(2, attacks.Count)));
            var rest = new List<string>(attacks.GetRange(enemySkills.Count, attacks.Count - enemySkills.Count)); rest.AddRange(guards); Shuffle(rest);
            if (rest.Count > 0) enemySkills.Add(rest[0]);

            EnsureLoadout();
            var me = new Fighter("我", Skills.Classes[myClass], myLoadout, true);
            ApplyProfile(me);   // 故事模式的角色
            dummyMode = enemyClass == "dummy";
            dummyDamage = 0f; dummyHits = 0;
            var en = dummyMode
                ? new Fighter("木頭人", DummyClass, new List<string>(), false)
                : new Fighter($"電腦{ec.name}", ec, enemySkills, false);
            // 敵人出生點：電腦對手從場地邊緣外 1～2m（我面前那一側）淡入出現再走進來；木頭人在場地內 3m
            float reach = area.ReachInside(area.Origin.forward, 0.6f);
            en.head = new Vector3(0f, 1.6f, Mathf.Clamp(reach, 0f, 3f));
            SyncPlayer(me);
            battle_MeForSpawn = me;
            if (!dummyMode) { var sp = OutsideEdgePoint(true); en.head = new Vector3(sp.x, 1.6f, sp.z); }
            battle = new Battle(me, en);
            battle.OnEvent += OnBattleEvent; battle.OnSlashLine += ShowSlashLine; battle.OnShotWarn += ShowShotLine;
            ai = dummyMode ? null : new EnemyAI(battle, en, p => area.Inside(WorldFrame.FromWorld(p)), p => area.DistanceToEdge(WorldFrame.FromWorld(p)), Environment.TickCount);
            ai?.SetDifficulty(difficulty);
            me.damageTakenMul = DamageTakenFor(difficulty);
            if (!dummyMode) ScaleToLevel(en, Progress.Char(myClass).level);   // 電腦對手跟著我的等級變強

            enemyRig = CharacterRig.Create(ec.id);
            if (!dummyMode) SpawnFade.Play(enemyRig.gameObject);   // 電腦對手從場地外淡入出現
            lastEnemyFeet = en.Feet; lastEnemyHp = en.hp; enemyDeadShown = false;
            enemyShield = Prim(PrimitiveType.Sphere, new Color(0.4f, 0.7f, 1f, 0.25f));
            phase = Phase.Fighting;
            Say(dummyMode ? "🪵 木頭人練習：唸技能名稱詠唱，再做放招動作" : $"⚔ 對手：{en.name}（{string.Join("・", enemySkills.ConvertAll(id => Skills.All[id].name))}）", 4f);
        }

        /// <summary>木頭人：不會動、不會攻擊；血量很多，打不死</summary>
        static readonly ClassDef DummyClass = new ClassDef
        {
            id = "dummy", name = "木頭人", color = new Color(0.72f, 0.52f, 0.3f), maxHp = 99999, maxMp = 0, mpRegen = 0,
            skills = new string[0], defaultLoadout = new string[0], desc = "練習用，不會攻擊",
        };

        void EndBattle()
        {
            ResetDash();   // 衝刺過：世界移回原位（要在清場景、還原場地之前）
            ClearExplore();
            ClearGallery();
            ClearSky();   // 天穹飛毯（SoloBattle.Carpet.cs）
            ClearEnemyCueViews(); ClearVariantBodies();
            outroUntil = -1f; introUntil = -1f; btStage = 0; potStage = 0;
            ClearDaily(); ClearClassTrial(); ClearTutorial(); RestoreArea(); ClearSwipeTrail(); ClearSwordSage(); ClearGuardFx();
            ResetCarryLeft();   // 下一場能用的道具＝整備時決定帶的數量
            FlushPetXp();
            victory = null; hitsTaken = 0; lootLog.Clear(); lootGoldLog = 0; ResetExercise();
            if (prof != null) Progress.SaveChar(prof);
            charOpen = false;
            ClearArena();
            foreach (var go in projGo.Values) if (go) Destroy(go);
            foreach (var go in trapGo.Values) if (go) Destroy(go);
            foreach (var go in burnGo.Values) if (go) Destroy(go);
            foreach (var rig in petGo.Values) if (rig) Destroy(rig.gameObject);
            foreach (var ar in allyRigs.Values) if (ar) Destroy(ar.gameObject);
            allyRigs.Clear(); allyLastFeet.Clear(); allyArtGear.Clear(); allyArtDeparted.Clear();
            ClearNpcRigs(); drun = null; chest = null;   // 副本地圖的劇情人物、寶箱
            ClearBarrierViews();
            petGo.Clear();petVisualNext.Clear();
            foreach (var go in landGo.Values) if (go) Destroy(go);
            landGo.Clear();
            if (warnLine) Destroy(warnLine);
            if (slamGo) Destroy(slamGo);
            ClearTravel();   // 副本的通道與運鏡（SoloBattle.DungeonTravel.cs）
            ClearRoomEventViews();
            ClearWeatherArt(); ClearSwordShieldVisuals(); ClearNewSkillFx();
            ClearWarnRings();
            if (volcano) Destroy(volcano.gameObject);
            if (forest) Destroy(forest.gameObject);
            if (sea) Destroy(sea.gameObject);
            if (arenaScene) Destroy(arenaScene.gameObject);
            if (canyon) Destroy(canyon.gameObject);
            ClearHazardViews();
            foreach (var go in projLine.Values) if (go) Destroy(go);
            projLine.Clear();
            foreach (var go in laneGo.Values) if (go) Destroy(go);
            laneGo.Clear();
            if (bossRig) Destroy(bossRig.gameObject);
            if (bossSpriteRoot) Destroy(bossSpriteRoot); bossSpriteRoot = null; bossSprite = null;
            if (slamFanGo) Destroy(slamFanGo); slamFanGo = null;
            ClearWorldBoss();
            foreach (var mr in minionGo.Values) if (mr) Destroy(mr.gameObject);
            minionGo.Clear(); minionLastHp.Clear(); minionWinding.Clear(); esWinding.Clear();
            foreach (var wg in minionWarn.Values) if (wg) Destroy(wg);
            minionWarn.Clear();
            foreach (var al in aimLines.Values) if (al) Destroy(al);
            aimLines.Clear();
            bossRig = null; bossAi = null; bossMode = false; bossWindup = null; resultShown = false; bossSeen = false; bossPhase2Shown = false; bossShellShown = false; bossRoarStrikeAt = -1f;
            standY = -1f; moveHist.Clear(); ResetCalibration();
            projGo.Clear(); trapGo.Clear(); burnGo.Clear(); floaters.Clear();
            if (enemyShield) Destroy(enemyShield);
            if (enemyRig) Destroy(enemyRig.gameObject);
            if (remoteAnchor) Destroy(remoteAnchor.gameObject);
            if (myChargeFx) myChargeFx.Stop();
            if (enemyChargeFx) enemyChargeFx.Stop();
            myChargeFx = enemyChargeFx = null; myFxSkill = enemyFxSkill = null;
            battle = null; ai = null;
        }

        static void Shuffle<T>(List<T> l) { for (int i = l.Count - 1; i > 0; i--) { int j = UnityEngine.Random.Range(0, i + 1); (l[i], l[j]) = (l[j], l[i]); } }

        // ================================================================ 每幀
        float nextHeartbeat;
        // 戰鬥開始／結束：停幾秒、畫面中央用文字說明（不要突然開打、突然結算）
        float introUntil = -1f, outroUntil = -1f; Phase lastPhase = Phase.Hidden; bool outroWin;
        public const float IntroTime = 2.6f, OutroTime = 2.5f;
        bool InIntro => phase == Phase.Fighting && Time.time < introUntil;

        void Update()
        {
            Diag.Mark = "戰鬥:開頭";   // 卡住紀錄器（Diag.cs）：卡住時記下跑到哪一段
            if (Time.frameCount % 30 == 0) Diag.Context = $"{phase} 關卡={(storyStage != null ? storyStage.id : dungeon != null ? dungeon.id : "-")} 準備步驟={readyStep} 地圖={(exploreRun != null)} 第三人稱={ThirdPerson}";
            UpdateWeatherArt();
            GalleryTick();
            if (battle != null) battle.noNaturalRegen = dungeon != null || storyStage != null || exploreRun != null || NetMode && (netDungeon || netStory);   // 副本、故事（含故事探索）：不會自然回血（隊友端也一樣）；無盡模式照舊
            if (Watching) { UpdateWatchBattle(); return; }   // 觀戰：只跑顯示
            if (phase == Phase.Fighting && lastPhase != Phase.Fighting && !NetMode) { introUntil = Time.time + IntroTime; BeginReadyCheck(); }   // 先做戰鬥準備（身高校正），完成才倒數開打
            if (phase != Phase.Fighting) readyStep = -1;
            if (phase == Phase.Over && lastPhase == Phase.Fighting && !Watching) Music.Jingle(Me != null && Me.Alive ? "victory" : "defeat");   // 結算：勝利／失敗短曲（下載好才播）
            lastPhase = phase;
            UpdateMic();
            UpdateTownWalk();
            if (phase != Phase.Fighting && phase != Phase.Over) return;
            if (battle == null) return;
            Diag.Mark = "戰鬥:玩家位置";
            SyncPlayer(Me);
            Diag.Mark = "戰鬥:主角模型";
            try { UpdateSelfRig(); } catch (System.Exception e) { Debug.LogException(e); }   // 第三人稱：主角的 3D 角色（SoloBattle.ThirdPerson.cs）；出錯也不能擋住後面的戰鬥準備（使用者回報校正頁卡住）
            TrackMyHits();   // 故事評等：被打中幾次（SoloBattle.StageRating.cs）
            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            if (Time.time < hitStopUntil) dt = 0f;   // 命中停頓
            if (endless) TrackProgress();
            UpdatePets();   // 寵物出戰、倒下提示（SoloBattle.Pets.cs）
            if (scrollRequested) { DoReturnScroll(); return; }
            if (endless && charOpen && !coop) dt = 0f;   // 單人無盡：角色畫面開著時暫停
            hitFlash = Mathf.Max(0f, hitFlash - Time.deltaTime * 2.5f);
            shake = Mathf.Max(0f, shake - Time.deltaTime * Mathf.Max(40f, shake * 8f));
            // 血量低（25% 以下）：心跳聲
            if (phase == Phase.Fighting && Me.Alive && Me.hp < Me.maxHp * 0.25f && Time.time >= nextHeartbeat) { Sfx.Play("heartbeat", 0.9f); nextHeartbeat = Time.time + (Me.hp < Me.maxHp * 0.12f ? 0.7f : 1f); }
            // 蓄滿：叮一聲＋輕震動
            bool full = Me.charging != null && battle.ChargeProgress(Me) >= 1f;
            if (full && !chargeWasFull && Me.charging.charge > 0f) { Sfx.Play("charged", 0.8f); Haptics.Play(Haptics.Kind.Light); }
            chargeWasFull = full;
            frozen = phase == Phase.Fighting && (!Tracking.Ok || VoiceCalib.Open && !NetMode);   // 戰鬥中開語音校正：單人時暫停（連線不能停，照常進行）
            Diag.Mark = "戰鬥:場景";
            UpdateScene();
            if (NetMode) SyncRemote();
            UpdateLock();
            Diag.Mark = "戰鬥:準備步驟";
            UpdateReadyCheck();
            Diag.Mark = "戰鬥:準備之後";   // 戰鬥準備：站直 → 蹲下 → 站起來（SoloBattle.ReadyCheck.cs）
            UpdateStoryCoop();    // 故事合作：房主廣播模式、高度以房主為準、每秒傷害／治療、擲骰（SoloBattle.StoryCoop.cs）
            CheckHostAlive();
            UpdateBuffPotions();   // 強化藥劑：開打開始算、時間到扣掉（SoloBattle.Potions.cs）
            if (InIntro) { Diag.Mark = "戰鬥:開場畫面更新"; UpdateVisuals(); return; }   // 開場：先停幾秒（敵人不動、不能出手）
            if ((bossIntroArea != null || gambleOpen) && phase == Phase.Fighting) { UpdateVisuals(); return; }   // 鬥場賭局選卡中也暫停   // 副本首領房的開場劇情：戰鬥暫停（SoloBattle.DungeonExplore.cs）
            if (scrollAsk && phase == Phase.Fighting && !NetMode) { UpdateVisuals(); return; }   // 回城捲軸的確認視窗：戰鬥暫停
            if (phase == Phase.Fighting && (!frozen || NetMode))   // 雙人：追蹤中斷不暫停（只是暫時不能施法）
            {
                if (ai != null) ai.Update(dt);
                else if (bossAi != null) { if (!PotLessonFreeze && !battle.Gallery && !battle.CarpetBoss) bossAi.Update(dt); }   // 使用者回報「空艇打到還會自己血回滿」：以前飛艇／千機迴廊會掉到下面木頭人的分支（血量過半就補滿）   // 天穹飛毯的飛艇：Combat.Carpet.cs 自己控制   // 喝藥水教學中 Boss 也暫停
                else if (worldAi != null) worldAi.Update(dt);   // 世界 Boss（SoloBattle.WorldBoss.cs）
                else if (!NetMode) en_FaceMe();
                Diag.Mark = "戰鬥:戰鬥邏輯";
                battle.Update(dt);
                Diag.Mark = "戰鬥:戰鬥邏輯之後";
                UpdateSwordSage(dt);   // 劍仙：御劍術連射、劍來的長劍（SoloBattle.SwordSage.cs）
                UpdateGuardFx();       // 格擋、反擊、護盾中：眼前的防禦光盾（SoloBattle.GuardFx.cs）
                UpdateExercise(dt);   // 運動紀錄：蹲、跳、閃避、移動距離
                if (daily != null && UpdateDaily()) { UpdateVisuals(); return; }   // 每日挑戰：時間到（或心用完）→ 結算
                if (classTrial != null && UpdateClassTrial()) { UpdateVisuals(); return; }   // 轉職的專業試煉（SoloBattle.ClassTrial.cs）
                if (tutorial && UpdateTutorial()) { UpdateVisuals(); return; }      // 教學關：最後一步完成 → 結算
                UpdateBattleTut();   // 1-1／1-2 的戰鬥教學（SoloBattle.BattleTutorial.cs）
                UpdatePotionLesson();   // 1-2：喝藥水教學（SoloBattle.PotionLesson.cs）
                if (!frozen) HandleInput();
                Diag.Mark = "戰鬥:衝刺";
                UpdateDash(dt); CheckRealRoom();
                Diag.Mark = "戰鬥:地圖探索";
                UpdateExplore(dt);
                Diag.Mark = "戰鬥:地圖探索之後";   // 故事探索：迷宮、NPC、任務（SoloBattle.Explore.cs）   // 衝刺：按住畫面中間（只有單人故事模式，SoloBattle.Dash.cs）
                UpdateCoatGesture();  // 法師的魔力盾：說完「魔力盾 開／關」比 3
                UpdateCastGuide();   // 放招的分步驟提示（SoloBattle.CastGuide.cs）
                SendState();
                SendBossState();
                SendFriends();
                if (battle.Over)
                {
                    // 結束：停幾秒顯示「戰鬥結束」再結算（連線時照舊馬上結算，免得兩邊不同步）
                    if (NetMode)
                    {
                        // 合作的主機：明確告訴隊友「打完了」（Boss 狀態每 0.1 秒才送一次，最後那一包常常來不及送，隊友會卡在場上、小怪停在原地）
                        if (coop && NetIsHost) NetSend?.Invoke(new Msg { t = "bover", ok = battle.stageCleared, e = battle.stageFailed ? 1 : 0 });
                        phase = Phase.Over; ShowResult();
                    }
                    else if (outroUntil < 0f) { outroUntil = Time.time + OutroTime; outroWin = Me.Alive; Sfx.Play(outroWin ? "charged" : "fail", 0.8f); }
                    else if (Time.time >= outroUntil) { outroUntil = -1f; phase = Phase.Over; ShowResult(); }
                }
            }
            UpdateVisuals();
        }

        // 雙人：對手位置（GameRoot 提供：鏡頭偵測＋對手回報）；手機拿在身體前方 → 往後退一點才是身體
        void SyncRemote()
        {
            if (coop && battle.allies.Count > 0)
            {
                // 合作：其他玩家是隊友（位置由各自的手機回報；Boss 的位置由主機送來）
                foreach (var a in battle.allies)
                    if (NetPeers.TryGetValue(a.pid, out var pp)) { a.head = pp.head; var f = Fighter.Flat(pp.fwd); if (f != Vector3.zero) a.forward = f; }
                return;
            }
            if (!NetHasTarget) return;
            var fwd = Fighter.Flat(NetEnemyFwdW);
            En.head = NetEnemyHeadW - fwd * 0.12f;
            var toMe = Fighter.Flat(Me.head - En.head);
            En.forward = fwd != Vector3.zero ? fwd : (toMe != Vector3.zero ? toMe : Vector3.forward);
            if (remoteAnchor) remoteAnchor.SetPositionAndRotation(WorldFrame.FromWorld(En.Feet), WorldFrame.RotFromWorld(Quaternion.LookRotation(En.forward, Vector3.up)));
        }

        // 木頭人永遠面向玩家
        void en_FaceMe()
        {
            if (Combo) return;   // 綜合挑戰的木頭人：自己跑（UpdateCombo），也打得死
            var d = Fighter.Flat(Me.head - En.head);
            if (d.sqrMagnitude > 1e-4f) En.forward = d.normalized;
            if (En.hp < En.maxHp * 0.5f) En.hp = En.maxHp;   // 打不死：血量過半就補滿
        }

        // 玩家的位置＝手機位置（換成場地座標）；追蹤中斷時位置不可信 → 停在最後的正確位置
        void SyncPlayer(Fighter me)
        {
            if (!Tracking.Ok) return;
            me.head = WorldFrame.ToWorld(cam.transform.position);
            me.forward = WorldFrame.DirToWorld(cam.transform.forward);
            if (me == Me) { try { ApplyThirdPerson(me); } catch (System.Exception e) { Debug.LogException(e); } }   // 第三人稱：角色在手機前方（SoloBattle.ThirdPerson.cs）
            UpdateBodyDodge(me);
        }

        /// <summary>
        /// 身體閃避：手機比站立高度低 32cm 以上＝蹲下（躲得過橫向攻擊）；
        /// 0.35 秒內水平移動 55cm 以上＝快速側跨（沒有無敵時間，只用來觸發遊俠的翻滾射擊；1.8 秒才能再算一次）。
        /// </summary>
        void UpdateBodyDodge(Fighter me)
        {
            if (battle == null) return;
            float dt = Mathf.Max(1e-3f, Time.deltaTime), y = me.head.y;
            if (standY < 0f) standY = y;
            // 站起來時基準很快跟上；蹲著時基準慢慢往下飄（蹲太久就不算閃避了）
            standY = y > standY ? Mathf.Lerp(standY, y, 1f - Mathf.Exp(-dt * 4f)) : Mathf.Lerp(standY, y, 1f - Mathf.Exp(-dt * 0.1f));
            bool was = me.crouching;
            if (UpdateCalibration(y)) { me.crouching = false; return; }
            me.crouching = standY - y > CrouchDropNow;
            if (me.crouching && !was) Haptics.Play(Haptics.Kind.Light);

            float now = battle.now;
            UpdateJump(me, y, dt);
            moveHist.Enqueue(new KeyValuePair<float, Vector3>(now, PhysFeet(me)));   // 扣掉衝刺（SoloBattle.Dash.cs）：衝刺不算側跨
            while (moveHist.Count > 0 && now - moveHist.Peek().Key > SidestepWindow) moveHist.Dequeue();
            if (moveHist.Count > 2 && now >= nextDodgeOk && Battle.FlatDistance(moveHist.Peek().Value, PhysFeet(me)) > SidestepDist)
            {
                me.dodgeUntil = now + DodgeTime; nextDodgeOk = now + DodgeCooldown;
                floaters.Add(new Floater { text = "💨 閃避", color = new Color(0.6f, 0.9f, 1f), born = Time.time, screen = true });
                Sfx.Play("dodge", 0.7f);
                moveHist.Clear();
            }
        }

        bool InTapZone(Vector2 guiPos) => guiPos.y > Screen.height * 0.2f && guiPos.y < Screen.height * 0.74f;

        void HandleInput()
        {
            if (PotLessonFreeze)
            {
                // 喝藥水教學：只能喝藥水（🤙），其他動作（普攻、放招）都不算
                if (Hand != null)
                {
                    if (Hand.ConsumeSelect(out var potShape)) ItemByGesture(potShape);
                    Hand.ConsumeSwipe(); Hand.ConsumeMove(); Hand.ConsumeRelease();
                }
                if (Me != null) Me.charging = null;
                return;
            }
            if (Me != null) Me.palmVisible = Hand == null || Hand.HandVisible;   // 刺客伏擊技能：手掌在鏡頭前才蓄力
            if (Me != null && battle != null) Me.seenByFoe = SeenByFoe();       // 刺殺流派：有沒有被敵人看見
            if (Hand == null) return;
            bool drawingRune = Me.charging != null && HandGesture.ReleaseOf(Me.charging) == HandGesture.Style.Rune;
            // 符文畫好＝詠唱完成（蓄力直接滿）
            if (drawingRune && Hand.RuneReady && battle.ChargeProgress(Me) < 1f)
            {
                Me.chargeStart = battle.now - Me.charging.charge;
                Say($"✨ {RuneRecognizer.RuneName(RuneRecognizer.RuneOf(Me.charging.id))}符文完成！把準星對準目標，食指往前指發射", 1.5f);
            }
            // 獵人：握拳的手拉出畫面外＝拉滿弓＝蓄力完成
            if (Me.charging != null && HandGesture.ReleaseOf(Me.charging) == HandGesture.Style.Bow && Hand.BowDrawn && battle.ChargeProgress(Me) < 1f)
            {
                Me.chargeStart = battle.now - Me.charging.charge;
                Say("🏹 拉滿弓！把準星對準目標，手回到畫面張開放箭", 1.5f);
            }
            // 選技能只能用唸的：每次放技能前都要先唸出技能名稱（手勢只負責放招）
            if (Hand.ConsumeSelect(out var selShape)) ItemByGesture(selShape);   // 🤙＝喝藥水（選技能還是只能用唸的）
            // 放招動作依詠唱中的技能（陷阱往下壓、治癒收回、格擋舉盾…；其餘依職業）；沒在詠唱就不偵測
            if (battle != null && battle.playerSpellHold == null) battle.playerSpellHold = SpellHoldNow;   // 斬擊對撞：維持手勢＝撐住
            { bool hold = SpellHoldNow(); if (hold && !clashPrevHold && battle != null) battle.ClashPulse(); clashPrevHold = hold; }   // 法術角力：每做一次手勢（手舉到鏡頭前／點一下）＝推一下
            Hand.ReleaseStyle = Me.charging != null ? HandGesture.ReleaseOf(Me.charging) : HandGesture.Style.None;
            Hand.RuneName = Me.charging != null && Hand.ReleaseStyle == HandGesture.Style.Rune ? RuneRecognizer.RuneOf(Me.charging.id) : null;
            Hand.RequiredNumber = Me.charging != null ? HandGesture.NumberOf(Me.charging.id) : 0;
            // 法師（唸咒語）：咒語唸完之前手勢不放招；唸完後比 5 放招（比著 5 等蓄滿也會自動放）
            if (Hand.ReleaseStyle == HandGesture.Style.Chant)
            {
                Hand.ReleaseStyle = ChantDone ? HandGesture.Style.Number : HandGesture.Style.None;
                Hand.RequiredNumber = ChantDone ? 5 : 0;
            }
            // 忍者：手印（依序比出數字）
            var seal = Me.charging != null ? Advanced.SealOf(Me.charging.id) : null;
            if (Me.charging != sealFor) { sealFor = Me.charging; sealStep = 0; }
            if (seal != null) { Hand.ReleaseStyle = HandGesture.Style.Number; Hand.RequiredNumber = seal[Mathf.Min(sealStep, seal.Length - 1)]; }
            // 普通攻擊（集氣制）：畫面上的手掌集氣完成後做出手動作才出手——
            //   劍士／初心者手掌劃一下、刺客手往前突刺、法師比 1 往前一點、獵人握拳再張開（放箭）、牧師比 2 往上一舉
            var basic = Me.basic ?? Skills.BasicOf(myClass);   // 技能樹強化後的普攻
            Hand.BasicSwipe = Skills.IsSwipeBasic(basic) && Me.charging == null;
            // 初心者：要明確地快速劃一下（畫面短邊 25%、0.35 秒內）才算，手晃或手機移動不會自己打出去
            bool stickBasic = basic != null && basic.id == "na_stick";
            Hand.SwipeNeed = stickBasic ? 0.25f : HandGesture.ChopDistance; Hand.SwipeWindow = stickBasic ? 0.35f : 0.5f;
            bool swiped = Hand.ConsumeSwipe();
            Hand.BasicMove = Me.charging != null || basic == null ? HandGesture.Move.None : basic.id switch
            {
                "na_dagger" => HandGesture.Move.Thrust, "na_kunai" => HandGesture.Move.Thrust, "na_mage" => HandGesture.Move.Poke, "na_arrow" => HandGesture.Move.Bow, "na_holy" => HandGesture.Move.Raise, _ => HandGesture.Move.None,
            };
            bool moved = Hand.ConsumeMove();
            UpdateSwipeTrail(Hand.BasicSwipe && Hand.HandVisible && phase == Phase.Fighting && Hand.Current != HandGesture.Shape.Fist && Hand.Current != HandGesture.Shape.None);   // 手劃過的殘影（SoloBattle.SwipeTrail.cs）
            if (basic != null && Me.charging == null && !frozen && phase == Phase.Fighting && Hand.HandVisible)
            {
                bool pose = basic.id switch
                {
                    "na_pebble" => Hand.Current == HandGesture.Shape.Open,   // 初心者：比 5 丟小石子
                    "na_mage" => Hand.Current == HandGesture.Shape.One,      // 法師：比 1 就射奧術飛彈（比著不放＝照集氣連射）
                    _ => false,
                };
                Me.cooldownUntil.TryGetValue(basic.id, out var cdBefore);
                bool acted = (Skills.IsSwipeBasic(basic) && swiped) || (Hand.BasicMove != HandGesture.Move.None && moved);
                if (acted) lastBasicAt = Time.time;   // 做了普攻動作：接下來一下子不會被當成衝刺（SoloBattle.Dash.cs）
                if (BasicBlockedByDash) { pose = false; acted = false; }   // 衝刺中、剛停下：握拳／手掌不當普攻
                if (pose || acted) DoBasic(basic);
                if (acted && Skills.IsChargedBasic(basic) && Me.cooldownUntil.TryGetValue(basic.id, out var bcd) && bcd == cdBefore && bcd > battle.now + 0.05f)
                    floaters.Add(new Floater { text = $"⏳ 集氣中：{ChargeReadyHint(basic)}（還要 {bcd - battle.now:0.0} 秒）", color = new Color(0.8f, 0.8f, 0.85f), born = Time.time, screen = true });   // 還在冷卻：告訴玩家為什麼沒反應
            }
            // 手勢放招：往放招動作的瞄準點放
            if (Hand.ConsumeRelease())
            {
                if (frozen) { Say("AR 追蹤中斷，暫時不能施法", 1.5f); return; }
                if (seal != null && sealStep < seal.Length - 1)
                {
                    sealStep++;
                    Say($"🥷 手印 {sealStep}/{seal.Length}：接著比 {seal[sealStep]}", 1.2f);
                    Haptics.Play(Haptics.Kind.Light); Sfx.Play("select", 0.5f, 1.2f + 0.15f * sealStep);
                    return;
                }
                if (Me.charging == null) Say("🎤 先唸出技能名稱才能放招", 1.5f);
                else if (drawingRune) ReleaseAt(ScreenCenter, true);   // 符文畫好＋食指往前指
                else if (battle.ChargeProgress(Me) < 1f) { if (Hand.ReleaseStyle != HandGesture.Style.Number) Say("蓄力還沒完成", 1f); }   // 法師比著數字等蓄滿就會自動放
                else ReleaseAt(ScreenCenter, true);   // 瞄準一律用畫面中央的準星（手只負責觸發）
            }
        }

        // ---- 刺殺流派：我有沒有被敵人看見
        bool remoteSeesMe = true; float remoteSeenAt = -99f;
        public const float FoeFovDeg = 55f, FoeSightRange = 12f;   // 電腦／Boss／小怪的視野：正前方左右 55°、12m 內
        bool SeenByFoe()
        {
            // 雙人對戰：對手的手機鏡頭有沒有拍到我（每 0.1 秒同步；斷線太久就當作看得到）
            if (NetMode && !coop) return Time.time - remoteSeenAt > 1.5f || remoteSeesMe;
            bool Sees(Fighter f)
            {
                if (f == null || !f.Alive) return false;
                var to = Me.head - f.head; to.y = 0f;
                if (to.magnitude > FoeSightRange) return false;
                var fw = Fighter.Flat(f.forward);
                return fw == Vector3.zero || Vector3.Angle(fw, to) <= FoeFovDeg;
            }
            if (!battle.remoteEnemy && Sees(battle.enemy)) return true;
            foreach (var m in battle.minions) if (Sees(m)) return true;
            return false;
        }

        static Vector2 ScreenCenter => new Vector2(Screen.width / 2f, Screen.height * (1f - AimYFrac));   // 第三人稱：準心在畫面偏上（SoloBattle.ThirdPerson.cs）
        SkillDef sealFor; int sealStep;   // 忍者的手印：正在比第幾個

        /// <summary>人在場地外：只能移動，不能攻擊、詠唱、放招（回到場地內才可以）</summary>
        /// 高度異常（在場地地板底下或飛在空中）也算在場地外。
        bool OutOfArea => area != null && area.state == PlayArea.State.Done && !InTown && (area.HeightBad || area.Outside(cam.transform.position));
        float outWarnAt = -9f;
        /// <summary>場地外：提示一下（1.5 秒內不重複）並回傳 true＝不能出手</summary>
        bool BlockedOutside()
        {
            if (!OutOfArea) return false;
            if (Time.time - outWarnAt > 1.5f) { outWarnAt = Time.time; Say(area.HeightBad ? "⚠ 位置異常不能攻擊或放技能：先回到平地" : "⚠ 在場地外不能攻擊或放技能：先回到場地內", 1.5f); Sfx.Play("fail", 0.5f); }
            return true;
        }

        /// <summary>
        /// 法術從手射出、飛向準星：起點＝畫面上手掌的位置往前 0.35m（手不在畫面＝手機前下方）；
        /// 終點＝準星 12° 內最近的敵人胸口，沒有就沿準星方向到敵人的距離；準心先碰到地板就是地板那一點（往地上、往天空都照準心）。回傳飛行方向（場地座標）。
        /// </summary>
        Vector3 AimFromHand(Ray ray, out Vector3 castAt)
        {
            var camW = WorldFrame.ToWorld(ray.origin);
            var d = WorldFrame.DirToWorld(ray.direction).normalized;
            castAt = Hand != null && Hand.HandVisible
                ? WorldFrame.ToWorld(cam.ScreenPointToRay(Hand.Palm).GetPoint(0.35f))
                : WorldFrame.ToWorld(cam.transform.position + cam.transform.forward * 0.3f - cam.transform.up * 0.15f);
            Vector3 best = default; float bestAng = AimAssistDeg;
            void Try(Fighter f) { if (f == null || !f.Alive || f.isAlly) return; float a = Vector3.Angle(d, f.Chest - camW); if (a < bestAng) { bestAng = a; best = f.Chest; } }
            if (battle != null) { Try(battle.enemy); foreach (var m in battle.minions) Try(m); }
            Vector3 target;
            if (bestAng < AimAssistDeg) target = best;
            else
            {
                // 使用者要求：技能朝準心的方向放（準心往地上就打地上、往天空就打天空），不再固定高度往前
                float dist = En != null && En.Alive ? Mathf.Clamp(Battle.FlatDistance(camW, En.Feet), 3f, 12f) : 8f;
                if (d.y < -0.01f) dist = Mathf.Min(dist, -camW.y / d.y);   // 準心先碰到地板：就打到地板那一點
                target = camW + d * dist;
            }
            if (tpAimNow && Me != null)
            {
                // 第三人稱（使用者要求）：準心瞄哪邊，法球就從角色往那個方向射——方向＝準心的方向（跟攝影機高度、地板無關）；
                // 準心正對著某個敵人（12° 內）才直接射向那個敵人
                var flat = Fighter.Flat(d); if (flat.sqrMagnitude < 1e-4f) flat = Fighter.Flat(Me.forward);
                flat.Normalize();
                castAt = Me.Feet + Vector3.up * 1.45f * HeroScale + flat * 0.65f * HeroScale;
                heroAimDir = flat;
                if (bestAng < AimAssistDeg) { var toE = best - castAt; heroAimDir = Fighter.Flat(toE).sqrMagnitude > 1e-4f ? Fighter.Flat(toE).normalized : flat; return toE.normalized; }
                // 鏡頭在角色後上方往下看：準心的「往下」只是為了看到角色，法球照準心的水平方向平飛（使用者回報看到攻擊動作但看不到法球：往下射一出手就打到地上）；
                // 準心往天空抬才往上飛（打飛行的敵人）
                return d.y > 0.05f ? (flat * Mathf.Sqrt(1f - d.y * d.y) + Vector3.up * d.y).normalized : flat;
            }
            var dir = target - castAt;
            return dir.sqrMagnitude > 1e-6f ? dir.normalized : d;
        }
        const float AimAssistDeg = 12f;

        /// <summary>普通攻擊：朝畫面中央的準星（近身＝砍身邊的敵人）</summary>
        void DoBasic(SkillDef s)
        {
            if (BlockedOutside()) return;
            var ray = cam.ScreenPointToRay(ScreenCenter);
            var o = WorldFrame.ToWorld(ray.origin);
            var d = WorldFrame.DirToWorld(ray.direction);
            var floor = d.y < -0.01f ? o + d * (-o.y / d.y) : Me.Feet + Fighter.Flat(d) * 15f;
            // 劍士：刀線＝手掌在畫面上劃過的起點→終點
            Vector3 from = default, to = default;
            if (Skills.IsSwipeBasic(s))
            {
                from = WorldFrame.DirToWorld(cam.ScreenPointToRay(Hand.SwipeFrom).direction);
                to = WorldFrame.DirToWorld(cam.ScreenPointToRay(Hand.SwipeTo).direction);
            }
            Vector3 castAt = default;
            if (!Skills.IsMeleeBasic(s)) { d = AimFromHand(ray, out castAt); Me.castFrom = castAt; Me.hasCastFrom = true; }   // 遠程普攻：從手射出、飛向準星對準的地方
            if (!battle.BasicAttack(Me, s, d, floor, enemyOnScreen, from, to)) { Me.hasCastFrom = false; return; }
            if (Skills.IsSwipeBasic(s)) StartHeldSwing(Hand.SwipeFrom, Hand.SwipeTo);   // 劍仙的劍來：手上的長劍跟著揮一個扇形
            HeroAttackAnim(true);   // 第三人稱：主角的普攻動作（SoloBattle.ThirdPerson.cs）
            TriggerBasicFx(s);   // 出手的畫面光影（各職業顏色、動作）
            // 隊友畫面上的我：揮武器／出手（揮砍類送手劃過的方向：rad＝1 由左往右＝反手）
            NetSend?.Invoke(new Msg { t = "act", k = s.id, ok = true, d = d, rad = Skills.IsSwipeBasic(s) && Hand.SwipeTo.x > Hand.SwipeFrom.x ? 1f : 0f });
            if (!Skills.IsMeleeBasic(s))
                SpellFx.CastBurst(myClass==Skills.Novice?SpellFx.NoviceStyle(s.id):myClass, s.color, WorldFrame.FromWorld(castAt), WorldFrame.DirFromWorld(d), 0.6f);   // 手上的出手爆光（以前 0.2 太小）
        }

        void ReleaseAt(Vector2 sp, bool byGesture)
        {
            if (Me.charging == null) { Say("🎤 先唸出技能名稱才能放招", 1.5f); return; }
            if (BlockedOutside()) return;

            // 點擊方向（場地座標）與地板交點（陷阱用）
            var ray = cam.ScreenPointToRay(sp);
            var o = WorldFrame.ToWorld(ray.origin);
            var d = WorldFrame.DirToWorld(ray.direction);
            // 準星朝上（指不到地面）時，取準星方向的遠處（隕石用）
            var floor = d.y < -0.01f ? o + d * (-o.y / d.y) : Me.Feet + Fighter.Flat(d) * 15f;
            // 沒鎖定敵人也能放招：一律朝準星方向（打不打得到看瞄準）
            var visualSkill=Me.charging; // Presentation snapshot: TryRelease clears charging.
            // 法球：從畫面上手的位置射出，飛向準星對準的敵人（沒對準敵人＝準星方向，地上、天空都照準心）
            var aim = AimFromHand(ray, out var castAt);
            Me.castFrom = castAt; Me.hasCastFrom = true;
            bool released = battle.TryRelease(Me, aim, floor, out var why, enemyOnScreen);
            Me.hasCastFrom = false;
            if (!released) Say(why, 1.5f);
            else
            {
                if (byGesture) Say("🖐️ 放招！", 0.8f);
                HeroAttackAnim(false);   // 第三人稱：主角轉向準心、用法杖放招（SoloBattle.ThirdPerson.cs）
                NetSend?.Invoke(new Msg { t = "act", k = visualSkill.id, ok = false, d = aim });   // 隊友畫面上的我：放招動作
                // 放招光效：在手機前方爆開，朝法術飛行方向
                SpellFx.CastBurst(myClass==Skills.Novice?SpellFx.NoviceStyle(visualSkill.id):myClass=="swordsman"?SpellFx.SwordStyle(visualSkill.id):myClass, myClass==Skills.Novice?visualSkill.color:Me.charging != null ? Me.charging.color : Skills.Classes[myClass].color,
                    WorldFrame.FromWorld(castAt), WorldFrame.DirFromWorld(aim), 0.35f);
            }
        }

        // ================================================================ 語音
        bool VoiceReady => myLoadout.TrueForAll(id => voice.Ready(id));

        void UpdateMic()
        {
            // 手機內建語音辨識：戰鬥中語音開啟就聽，唸技能名稱即詠唱（不能和下面的錄音比對同時用麥克風）
            // 城鎮裡走動時也開著：聽「你好」之類的招呼語
            bool calib = VoiceCalib.Listening && UseSpeech;   // 語音校正中（⚙ 設定；戰鬥中也可以）
            bool town = TownWalking && UseSpeech && !calib;
            bool wantSpeech = UseSpeech && (voiceOn && phase == Phase.Fighting || town || calib) && recordingSkill == null;
            if (calib != speechCalib && speech.Running) speech.Stop();   // 換成校正／換回來：重新開（候選名稱不同）
            speechCalib = calib;
            bool chant = classTrial == "mage" && phase == Phase.Fighting;   // 念咒訓練：不聽技能，只提示咒文字庫
            if (wantSpeech && (!speech.Running || town != speechTown || chant != speechChant))
            {
                speech.Candidates = calib ? VoiceCalib.Candidates : town || chant ? NoSkills : SpeechCandidates;
                speech.ExtraHints = town ? Greeting.Words : chant ? ChantWords : myClass == "mage" ? CoatWords : null;
                speechTown = town; speechChant = chant;
                if (!speech.Running) speech.Start();
            }
            else if (!wantSpeech && speech != null && speech.Running) speech.Stop();
            speech?.Tick();
            HandGesture.MageChant = UseSpeech;   // 法師：有語音辨識就唸咒語放招，沒有就比數字
            UpdateChant();

            // 錄樣本中、或（不支援內建辨識時）戰鬥中語音開啟且咒語都錄好了，才開麥克風做錄音比對
            bool want = recordingSkill != null || (!UseSpeech && voiceOn && phase == Phase.Fighting && VoiceReady);
            if (want && !mic.Running)
            {
                if (mic.Start()) mic.Spotter.OnUtterance += OnUtterance;
                else { Say(mic.Error, 2f); recordingSkill = null; }
            }
            else if (!want && mic.Running) mic.Stop();
            mic.Tick();
        }

        /// <summary>語音辨識要聽的：技能名稱（＋咒語）；大魔導士多聽增幅咒</summary>
        List<string> SpeechCandidates
        {
            get
            {
                var l = new List<string>(myLoadout);
                if (Me != null && Me.adv == "archmage") l.Add("amp");
                return l;
            }
        }

        // 法師：唸技能名稱 → 唸咒語（chantPending＝咒語已唸完的技能）→ 手在畫面比 5 放招
        SkillDef chantPending;
        bool ChantDone => chantPending != null && Me != null && Me.charging != null && Me.charging.id == chantPending.id;

        void UpdateChant()
        {
            if (chantPending == null) return;
            if (phase != Phase.Fighting || battle == null || Me == null || Me.charging == null || Me.charging.id != chantPending.id) { chantPending = null; if (Me != null) Me.ampNext = false; }
        }

        void OnChant(string skillId)
        {
            if (phase != Phase.Fighting || battle == null || !Skills.All.TryGetValue(skillId, out var skill)) return;
            heard = $"🎤 {skill.chant}"; heardUntil = Time.time + 1.5f;
            if (skillId == "amp")
            {
                // 大魔導士的增幅咒：唸完技能咒語之後再唸 → 這一招傷害 +50%
                if (!ChantDone) { Say("✨ 增幅咒要在唸完技能咒語之後唸", 1.5f); return; }
                Me.ampNext = true;
                Sfx.Play("charged", 0.8f, 1.3f); Haptics.Play(Haptics.Kind.Medium);
                Say("🔮 增幅！這一招傷害 +50%，手在畫面比 5 放招", 1.5f);
                return;
            }
            if (Me.charging == null || Me.charging.id != skillId)
            {
                Say(Me.charging == null ? $"🎤 先唸技能名稱「{skill.name}」，再唸咒語" : $"現在詠唱的是「{Me.charging.name}」，咒語是「{Me.charging.chant}」", 1.5f);
                return;
            }
            if (frozen) { Say("AR 追蹤中斷，暫時不能施法", 1.5f); return; }
            Haptics.Play(Haptics.Kind.Light);
            chantPending = Me.charging;
            Sfx.Play("select");
            Say($"✨ {skill.chant}！手在畫面比 5（五指張開）放招", 1.5f);
        }

        void OnSpeechSkill(string id)
        {
            if (VoiceCalib.Open) { if (!id.StartsWith(SpeechInput.ChantPrefix)) VoiceCalib.Recognized(id); return; }   // 語音校正的「試試看」
            if (id.StartsWith(SpeechInput.ChantPrefix)) { OnChant(id.Substring(SpeechInput.ChantPrefix.Length)); return; }
            if (phase != Phase.Fighting || battle == null || frozen || !Skills.All.TryGetValue(id, out var skill)) return;
            if (PotLessonFreeze) { Say("🧪 先喝藥水！說「喝藥水」或比 🤙", 1.5f); return; }
            if (scrollAsk) return;   // 回城確認中：暫停
            if (Time.time - coatHeardAt < 1.5f && skill.self == SelfKind.ManaShield) return;   // 剛說「魔力盾 開／關」：不要當成大魔導士的「魔力護盾」
            if (Me != null && Me.manaCoat) { Say("🛡 魔力盾開著只能用奧術飛彈（比 1）。說「魔力盾 關」再比 3 就能關掉", 2.5f); return; }
            heard = $"🎤 {skill.name}"; heardUntil = Time.time + 1.5f;
            if (Me.charging == skill) return;
            if (BlockedOutside()) return;
            if (!battle.TryChant(Me, skill, out var why)) Say(why, 1.5f);
            else { Sfx.Play("select"); Haptics.Play(Haptics.Kind.Light); }
        }

        void OnUtterance(float[][] seq, float peak)
        {
            if (recordingSkill != null)
            {
                voice.AddSample(recordingSkill, seq, peak);
                int n = voice.Count(recordingSkill);
                Say($"🎤 {Skills.All[recordingSkill].name}：樣本 {n}/2" + (n >= 2 ? " ✔" : "，再唸一次"), 2f);
                if (n >= 2) { voice.Save(); recordingSkill = null; }
                return;
            }
            if (phase != Phase.Fighting || battle == null || frozen) return;
            var r = voice.Classify(seq, peak, myLoadout);
            if (r.id == null) { heard = $"🎤 {r.reason}"; heardUntil = Time.time + 1.5f; return; }
            var skill = Skills.All[r.id];
            heard = $"🎤 {skill.name}"; heardUntil = Time.time + 1.5f;
            if (BlockedOutside()) return;
            if (!battle.TryChant(Me, skill, out var why)) Say(why, 1.5f);
            else { Sfx.Play("select"); Haptics.Play(Haptics.Kind.Light); }
        }

        /// <summary>敵人有沒有出現在我的畫面中（頭、胸、腳任一處），並算出鎖定框</summary>
        void UpdateLock()
        {
            enemyOnScreen = false;
            var en = En;
            if (en == null || !en.Alive || !Tracking.Ok) return;
            if (NetMode && !coop)
            {
                // 雙人：鏡頭真的看到對手才算鎖定（GameRoot 的人體偵測）
                enemyOnScreen = NetLock; enemyRect = NetLockRect;
                enemyScreenSide = Vector3.Dot(WorldFrame.FromWorld(en.Chest) - cam.transform.position, cam.transform.right);
                return;
            }
            var pts = new[] { en.head + Vector3.up * 0.15f, en.Chest, en.Feet };
            float xMin = float.MaxValue, xMax = float.MinValue, yMin = float.MaxValue, yMax = float.MinValue;
            int inView = 0;
            foreach (var pm in pts)
            {
                var p = WorldFrame.FromWorld(pm);
                var v = cam.WorldToViewportPoint(p);
                if (v.z < 0.2f) continue;
                if (v.x >= 0f && v.x <= 1f && v.y >= 0f && v.y <= 1f) inView++;
                var sp = cam.WorldToScreenPoint(p);
                xMin = Mathf.Min(xMin, sp.x); xMax = Mathf.Max(xMax, sp.x);
                yMin = Mathf.Min(yMin, sp.y); yMax = Mathf.Max(yMax, sp.y);
            }
            enemyOnScreen = inView > 0;
            // 不在畫面中：敵人在我的左邊還是右邊
            var toEn = WorldFrame.FromWorld(en.Chest) - cam.transform.position;
            enemyScreenSide = Vector3.Dot(toEn, cam.transform.right);
            if (enemyOnScreen)
            {
                float depth = Mathf.Max(0.3f, Vector3.Dot(toEn, cam.transform.forward));
                float halfW = Mathf.Min(en.bodyRadius, Battle.BossModelRadius) / depth * Screen.height / (2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
                float cx = (xMin + xMax) * 0.5f;
                enemyRect = Rect.MinMaxRect(cx - halfW, Screen.height - yMax, cx + halfW, Screen.height - yMin);
            }
        }

        void OnBattleEvent(string kind, Vector3 at, Color c, string text)
        {
            if (kind == "exemote") { if (!string.IsNullOrEmpty(text)) floaters.Add(new Floater { posMap = at, text = text, color = c, born = Time.time }); return; }   // 探索的怪自言自語、聊天、打盹
            if (kind == "evspeak") { Tts.Warmup(); Tts.Speak(text); return; }
            StagePuzzleCast(kind);   // 故事小關的地圖：點火把、敲裂牆（SoloBattle.StagePuzzles.cs）
            if (LabBattleEvent(kind, at)) return;   // 節拍、砲台（SoloBattle.MoreEvents.cs）   // 聲控小遊戲：電腦唸題目（Tts.cs）
            if (OnRoomEventFx(kind, at, c, text)) return;   // 副本特殊地點（SoloBattle.RoomEvents.cs）
            if (kind == "petcaught") PetArtFx.Capture(WorldFrame.FromWorld(at), true);   // 收服成功：繩結收合＋爪印（PetArtFx.cs）
            else if (kind == "lurefail" && text != null && text.Contains("掙脫")) PetArtFx.Capture(WorldFrame.FromWorld(new Vector3(at.x, 0f, at.z)), false);   // 收服失敗：繩結鬆開
            switch (kind)
            {
                case "hit": case "trap": case "mitigate": case "effect": case "counter": case "buff": case "heal": case "trapSet": case "slice": case "clash": case "clashbreak": case "clashpush":
                    if (!string.IsNullOrEmpty(text)) floaters.Add(new Floater { posMap = at, text = text, color = c, born = Time.time });
                    if (battle.HazardHit) break;   // 陷阱打到小怪：只顯示數字（音效在 hazard 事件），不當成我的命中
                    if (kind == "hit" || kind == "trap")
                    {
                        // 命中特效：依打中的技能挑職業（普攻、召喚物也算；不認得就用自己的職業），傷害越高越大
                        var hs = battle.HitSkill;
                        if(hs!=null&&hs.groundZone)SpellFx.HolyNeedle(WorldFrame.FromWorld(at));
                        NewSkillHitFx(hs, at);   // Codex 的新技能命中特效（SoloBattle.NewSkillFx.cs）
                        string fxCls = SpellFx.HitClassOf(hs) ?? (kind == "trap" ? "archer" : myClass);
                        lastHitCls = fxCls;
                        float hd = DmgOf(text); if (hd <= 0f && hs != null) hd = hs.damage;
                        bool stick = hs != null && (hs.id == "na_stick" || hs.id == "nv_swing");   // 初心者的木棍：命中特效放大、跳「砰！」（傷害小，原本看不太出來）
                        SpellFx.Hit(fxCls, hs != null ? hs.color : c, WorldFrame.FromWorld(at), (0.8f + hd / 60f) * (stick ? 1.7f : 1f), battle.HitCrit);
                        if (stick) { floaters.Add(new Floater { posMap = at + Vector3.up * 0.35f, text = "砰！", color = new Color(1f, 0.8f, 0.4f), born = Time.time }); Kick(8f, 0.06f); }
                    }
                    // 音效＋震動：打中敵人（傷害越高越重）、格擋、回復、增益、陷阱
                    switch (kind)
                    {
                        case "hit": case "trap":
                        {
                            float d = DmgOf(text);
                            float hv = Mathf.Clamp(0.55f + d / 60f, 0.55f, 1f);
                            Sfx.Play(kind == "trap" ? "trap" : "hit", hv * 0.6f, d >= 40f ? 0.8f : 1f);
                            if (kind == "hit") Sfx.Play("hit_" + (lastHitCls ?? myClass), hv);   // 各職業的命中聲
                            if (kind == "trap") Sfx.Play("hit", 0.7f);
                            Haptics.Play(d >= 30f ? Haptics.Kind.Medium : Haptics.Kind.Light);
                            bool heavy = d >= 30f || battle.HitCrit;   // 重擊、爆擊：畫面晃更大、停頓更久
                            Kick(heavy ? 11f : 6f, heavy ? 0.1f : 0.05f);
                            break;
                        }
                        case "slice": Burst(at, c); Sfx.Play("block", 1f, 1.3f); Sfx.Play("cast_swordsman", 0.6f); Haptics.Play(Haptics.Kind.Medium); Kick(4f, 0.04f); break;
                        case "clash": Burst(at, c); Burst(at, Color.white); Sfx.Play("boom", 1f, 1.2f); Haptics.Play(Haptics.Kind.Heavy); Kick(8f, 0.06f); break;   // 法術對撞
                        case "clashbreak": Burst(at, c); Sfx.Play("fail", 0.6f, 1.3f); break;
                        case "clashpush": Burst(at, c); Sfx.Play("block", 0.5f, 1.6f); Haptics.Play(Haptics.Kind.Light); break;
                        case "mitigate": case "counter": if(kind=="mitigate"&&(text??"").Contains("障壁抵擋"))BarrierHitArt(at); Sfx.Play("block"); Haptics.Play(Haptics.Kind.Medium); Kick(5f, 0.05f); if (Me != null && Vector3.Distance(at, Me.Chest) < 0.8f) guardFlashAt = Time.time; break;   // 擋下：眼前的光盾亮一下
                        case "heal": Sfx.Play("heal"); break;
                        case "buff": Sfx.Play("cast_priest", 0.6f); break;
                        case "trapSet": Sfx.Play("trap", 0.5f); break;
                    }
                    break;
                case "stab":
                    ShowStabFlash(at, c);   // 刺客突刺：眼前往前刺出一道紅光（SoloBattle.SwipeTrail.cs）
                    break;
                case "whiff":
                    floaters.Add(new Floater { posMap = at, text = "💨 " + text, color = new Color(0.8f, 0.8f, 0.85f), born = Time.time });
                    Sfx.Play("dodge", 0.4f, 1.3f);
                    break;
                case "hazard":
                    // 陷阱打到人：打到我＝大震動；打到小怪＝金屬聲
                    if (!string.IsNullOrEmpty(text)) { floaters.Add(new Floater { posMap = at, text = text, color = c, born = Time.time }); Haptics.Play(Haptics.Kind.Heavy); Kick(10f, 0f); }
                    Sfx.Play("block", 0.5f, 0.7f);
                    break;
                case "rockland":
                {
                    HazardArt.RockImpact(WorldFrame.FromWorld(at), Battle.RockRadius);
                    float rd = Battle.FlatDistance(at, Me.Feet);
                    Sfx.Play("boom", Mathf.Clamp01(1.2f - rd / 10f) * 0.8f, 1.3f);
                    if (rd < 4f) { Haptics.Play(Haptics.Kind.Medium); Kick(8f, 0f); }
                    break;
                }
                case "minionland":
                    BossRig.SlamShockwave(WorldFrame.FromWorld(at), 0.8f, c);
                    Sfx.Play("dodge", 0.5f, 0.7f);
                    break;
                case "cast":
                {
                    if (bossMode && Vector3.Distance(at, Me.head) >= 0.8f)
                    {
                        // Boss 出手：出招動作；合作主機告訴隊友播動作／特效
                        if (bossRig && bossWindup != null) bossRig.Attack(bossWindup);
                        if (bossSprite && bossWindup != null) bossSprite.Attack(bossWindup);
                        if (coop && NetIsHost) NetSend?.Invoke(new Msg { t = "bfx", k = bossWindup ?? "", p = En.Feet });
                        if (bossWindup != "b_slam") Sfx.Play("cast_mage", 0.6f, 0.6f);
                        break;
                    }
                    // 放招：自己的放招聲比較大；對手的小一點（聽得出來敵人出手了）
                    bool mine = Vector3.Distance(at, Me.head) < 0.8f;
                    Sfx.Cast(mine ? myClass : enemyClassUsed, mine ? 1f : 0.55f);
                    if (mine) Haptics.Play(Haptics.Kind.Medium);
                    break;
                }
                case "hurt":
                    // 被打中：震動＋整個畫面閃紅＋扣血（血量已在 Battle 裡扣掉）
                    hitsTaken++;   // 勝利結算的評價用
                    floaters.Add(new Floater { text = text, color = new Color(1f, 0.3f, 0.3f), born = Time.time, screen = true });
                    hitFlash = 1f;
                    {
                        float d = DmgOf(text);
                        Sfx.Play("hurt", Mathf.Clamp(0.6f + d / 50f, 0.6f, 1f));
                        Haptics.Play(Haptics.Kind.Heavy);
                        Kick(d >= 30f ? 22f : 12f, d >= 30f ? 0.12f : 0.05f);
                    }
                    break;
                case "armed":
                    floaters.Add(new Floater { posMap = at, text = text, color = c, born = Time.time, screen = at == Me.Chest });
                    if (at == Me.Chest) { SpellFx.CastBurst(myClass, c, cam.transform.position + cam.transform.forward * 0.5f - cam.transform.up * 0.08f, cam.transform.forward, 0.35f); Sfx.Cast(myClass); Haptics.Play(Haptics.Kind.Medium); }
                    break;
                case "backstabknife":
                    // 刺殺的染血飛刀出現（被刺的人正面 1.5m）：提示、出手聲；刺的是我＝敵人刺客撲上來
                    floaters.Add(new Floater { posMap = at, text = text, color = c, born = Time.time });
                    Sfx.Play("blade_warn", 0.9f, 1.3f);
                    if (Battle.FlatDistance(at, Me.Chest) < Battle.BackstabKnifeDist + 0.3f && enemyRig && !bossMode) enemyRig.PlayAttack("lunge", 0.05f);
                    break;
                case "ambush":
                    // 伏擊出手：在被刺的人身上爆開
                    floaters.Add(new Floater { posMap = at, text = text, color = c, born = Time.time });
                    SpellFx.Impact("assassin", c, WorldFrame.FromWorld(at), 1.2f);
                    if((text??"").Contains("影分身"))FlashShadowNear(at);
                    Sfx.Play("hit", 1f, 1.2f); Kick(8f, 0.08f);
                    if (at == Me.Chest && enemyRig && !bossMode) enemyRig.PlayAttack("lunge", 0.05f);   // 敵人刺客撲上來
                    break;
                case "armedExpire":
                    if (at == Me.Chest) Say(text + "（5 秒內沒靠近）", 1.5f);
                    break;
                case "burnzone":
                    SpellFx.Impact("mage", c, WorldFrame.FromWorld(at), 2.5f);   // 隕石落地爆炸
                    Sfx.Play("boom", Mathf.Clamp01(1.2f - Battle.FlatDistance(at, Me.Feet) / 15f));
                    if (Battle.FlatDistance(at, Me.Feet) < 4f) { Haptics.Play(Haptics.Kind.Heavy); Kick(16f, 0f); }
                    break;
                case "burn":
                {
                    bool meBurn = Battle.FlatDistance(at, Me.Feet) < 0.5f || at == Me.Chest;
                    floaters.Add(new Floater { posMap = at + Vector3.up * 1.2f, text = "灼燒 " + text, color = new Color(1f, 0.55f, 0.2f), born = Time.time, screen = meBurn });
                    if (meBurn) { hitFlash = Mathf.Max(hitFlash, 0.45f); Haptics.Play(Haptics.Kind.Medium); Kick(4f, 0f); }
                    if (meBurn || Vector3.Distance(at, Me.Chest) < 8f) Sfx.Play("burn", meBurn ? 0.8f : 0.4f);
                    break;
                }
                case "dot":
                    bool onMe = at == Me.Chest;
                    floaters.Add(new Floater { posMap = at, text = "毒 " + text, color = Color.green, born = Time.time, screen = onMe });
                    if (onMe) hitFlash = Mathf.Max(hitFlash, 0.4f);   // 中毒扣血：淡一點的紅
                    Sfx.Play("poison", onMe ? 0.6f : 0.3f);
                    break;
                case "miss":
                    if (Vector3.Distance(at, Me.Chest) < 6f) Sfx.Play("fizz", 0.35f);   // 法術飛超過射程淡出
                    break;
                case "crit":
                    floaters.Add(new Floater { posMap = at + Vector3.up * 0.3f, text = "💥 " + text, color = new Color(1f, 0.85f, 0.3f), born = Time.time });
                    Sfx.Play("crit", 0.9f);
                    break;
                case "evade":
                {
                    bool meEvade = Vector3.Distance(at, Me.Chest) < 0.6f;
                    floaters.Add(new Floater { posMap = at + Vector3.up * 0.4f, text = (meEvade ? "✨ " : "") + text, color = meEvade ? new Color(0.5f, 1f, 1f) : new Color(1f, 0.8f, 0.4f), born = Time.time, screen = meEvade });
                    if (meEvade) { Sfx.Play("dodge"); Haptics.Play(Haptics.Kind.Success); exDodges++; }
                    break;
                }
                case "timeout":
                    if (at == Me.Chest) Say("詠唱逾時", 1.5f);
                    break;
                case "fail":
                    // 刺殺準備：移動太遠失敗／被打斷
                    if (at == Me.Chest) { Say(text, 2f); Sfx.Play("block", 0.6f, 0.6f); Haptics.Play(Haptics.Kind.Warning); }
                    else floaters.Add(new Floater { posMap = at + Vector3.up * 0.3f, text = text, color = new Color(0.8f, 0.8f, 0.85f), born = Time.time });
                    break;
                case "win": case "lose": ShowResult(); break;
                case "down":
                    // 合作：我倒下了，隊友還活著
                    Say("💀 你倒下了！等隊友打倒 Boss…", 99f); Sfx.Play("lose", 0.6f); Haptics.Play(Haptics.Kind.Warning);
                    break;
                case "allyhit":
                    floaters.Add(new Floater { posMap = at + Vector3.up * 0.3f, text = "隊友受傷", color = new Color(1f, 0.5f, 0.4f), born = Time.time });
                    Sfx.Play("hit", 0.4f, 0.7f);
                    break;
                case "slam":
                    BossSlamFx(at);
                    break;
                case "roots":
                {
                    // 打在目標位置的範圍攻擊：樹根爆發／觸手重擊／漩渦
                    var rs = Skills.All.TryGetValue(text ?? "", out var rsk) ? rsk : Skills.All["p_roots"];
                    if (rs.id == "s_tentacle") BossRig.TentacleSlam(WorldFrame.FromWorld(at), rs.areaRadius);
                    else if (rs.id == "s_whirl") BossRig.Whirlpool(WorldFrame.FromWorld(at), rs.areaRadius, 1.5f);
                    else BossRig.RootEruption(WorldFrame.FromWorld(at), rs.areaRadius);
                    float dd = Battle.FlatDistance(at, Me.Feet);
                    Sfx.Play("boom", Mathf.Clamp01(1f - dd / 12f), 0.8f);
                    if (dd < 4f) { Haptics.Play(Haptics.Kind.Heavy); Kick(10f, 0f); }
                    break;
                }
                case "poisonsplash":
                    PlantFx.PoisonSplash(WorldFrame.FromWorld(at), Battle.PoolRadius);
                    Sfx.Play("hit", 0.4f, 1.5f);
                    break;
                case "inksplat":
                    SeaFx.InkSplat(WorldFrame.FromWorld(at), Skills.All["s_ink"].radius);
                    Sfx.Play("hit", 0.5f, 0.7f);
                    break;
                case "shock":
                    SeaFx.Shock(WorldFrame.FromWorld(at), Skills.All["m_shock"].areaRadius);
                    Sfx.Play("cast_mage", 0.5f, 1.6f);
                    if (Battle.FlatDistance(at, Me.Feet) < 2.5f) Haptics.Play(Haptics.Kind.Medium);
                    break;
                case "splash":
                    SeaFx.Splash(WorldFrame.FromWorld(at), 1f);
                    Sfx.Play("dodge", 0.5f, 0.5f);
                    break;
                case "sporeburst":
                    PlantFx.SporeBurst(WorldFrame.FromWorld(at), Skills.All["m_spore"].areaRadius);
                    Sfx.Play("boom", 0.35f, 1.8f);
                    break;
                case "sporeheal":
                    PlantFx.SporeBurst(WorldFrame.FromWorld(at), Battle.SporeHealRadius);
                    Sfx.Play("heal", 0.4f, 1.3f);
                    if (!string.IsNullOrEmpty(text)) floaters.Add(new Floater { posMap = at + Vector3.up * 1.2f, text = text, color = new Color(0.75f, 0.5f, 1f), born = Time.time });
                    break;
                case "leafring": break;   // 埋著的食人花：葉子圈在 UpdateMinionVisuals 畫
                case "emerge":
                    if (battle.Theme == 1) MinionRig.SpawnFxPlant(WorldFrame.FromWorld(at)); else MinionRig.SpawnFx(WorldFrame.FromWorld(at));
                    Sfx.Play("roar", 0.5f, 1.6f); Haptics.Play(Haptics.Kind.Medium);
                    if (!string.IsNullOrEmpty(text)) floaters.Add(new Floater { posMap = at + Vector3.up * 1.2f, text = text, color = c, born = Time.time });
                    break;
                case "puffwarn":
                    Sfx.Play("warn", 0.7f, 0.8f); Haptics.Play(Haptics.Kind.Medium);
                    if (!string.IsNullOrEmpty(text)) { floaters.Add(new Floater { posMap = at + Vector3.up * 1.2f, text = text, color = c, born = Time.time }); Say("🐡 " + text, 1.5f); }
                    AddWarnRing(at, Battle.PufferRadius, Battle.PufferFuse, new Color(1f, 0.45f, 0.1f, 0.3f));
                    break;
                case "landwarn":
                {
                    // text＝秒數（或 秒數|半徑）：跳躍魚落點的水花／水母放電的紅圈
                    float secs = 0.8f, rad = 0.7f;
                    if (!string.IsNullOrEmpty(text)) { var parts = text.Split('|'); float.TryParse(parts[0], out secs); if (parts.Length > 1) float.TryParse(parts[1], out rad); }
                    AddWarnRing(at, rad, secs, new Color(1f, 0.15f, 0.1f, 0.3f));
                    if (rad < 1f) SeaFx.Splash(WorldFrame.FromWorld(at), 0.5f);
                    break;
                }
                case "birdcry":
                {
                    float secs = 0.8f; if (!string.IsNullOrEmpty(text)) float.TryParse(text, out secs);
                    Sfx.Play("warn", 0.9f, 1.8f); Haptics.Play(Haptics.Kind.Light);
                    AddWarnRing(at, 0.8f, secs, new Color(0.1f, 0.1f, 0.15f, 0.35f));   // 影子
                    Say("🐦 海鳥叫了——蹲下！", 1.2f);
                    break;
                }
                case "poolstep": case "vinehit":
                    if (!string.IsNullOrEmpty(text)) floaters.Add(new Floater { posMap = at + Vector3.up * 0.5f, text = text, color = c, born = Time.time });
                    break;
                case "summon":
                    Sfx.Play("roar", 0.8f, 1.2f);
                    if (!string.IsNullOrEmpty(text)) Say("🔥 " + text + "（小怪會追著你抓，先清掉牠們！）", 3f);
                    break;
                case "minionspawn":
                    if (battle.Theme == 1) MinionRig.SpawnFxPlant(WorldFrame.FromWorld(at));
                    else if (battle.Theme == 2) MinionRig.SpawnFxSea(WorldFrame.FromWorld(at));
                    else MinionRig.SpawnFx(WorldFrame.FromWorld(at));
                    Sfx.Play("boom", 0.4f, 1.6f);
                    break;
                case "assassin":
                case "weathermonster":
                    Say(text, 3f);
                    floaters.Add(new Floater { posMap = at + Vector3.up * 1.4f, text = kind == "assassin" ? "🗡" : "⚡", color = c, born = Time.time });
                    Sfx.Play(kind == "assassin" ? "dodge" : "warn", 0.6f, kind == "assassin" ? 0.6f : 1.1f);
                    break;
                case "humanflee":   // 人形敵人沒血跑去回血（Combat.Variants.cs）
                    if (!string.IsNullOrEmpty(text)) Say("🏃 " + text, 2.5f);
                    floaters.Add(new Floater { posMap = at + Vector3.up * 0.6f, text = "🧪", color = c, born = Time.time });
                    break;
                case "assassinwarn":
                    if (text != "1") break;   // 只提醒被盯上的人
                    Say("⚠ 背後！刺客要突襲了——轉身或閃開！", 1.2f);
                    floaters.Add(new Floater { text = "⚠ 背後！", color = c, born = Time.time, screen = true });
                    Sfx.Play("warn", 1f, 0.7f); Haptics.Play(Haptics.Kind.Heavy);
                    break;
                case "summoner":
                    floaters.Add(new Floater { posMap = at + Vector3.up * 1.4f, text = "🔮 召喚師", color = c, born = Time.time });
                    break;
                case "summoncast":
                    floaters.Add(new Floater { posMap = at + Vector3.up * 1.6f, text = "🔮 召喚中…", color = c, born = Time.time });
                    if (Time.time > healSayUntil) { Say(text, 1.8f); healSayUntil = Time.time + 6f; }
                    Sfx.Play("charged", 0.45f, 0.8f);
                    break;
                case "summonpop":
                    EnemySupportFx.Summon(WorldFrame.FromWorld(at)); Sfx.Play("summon", 0.5f, 1.2f);   // 召喚陣、砂塵（EnemySupportFx）
                    if (coop && NetIsHost) NetSend?.Invoke(new Msg { t = "esf", k = "summon|0|0|0", p = at });
                    break;
                case "esfx":   // 補師、輔助型的效果：治療綠光、泡泡護盾、加速、戰旗（SoloBattle.VariantArt.cs）
                    OnSupportFx(text, true);
                    break;
                case "healer":
                    floaters.Add(new Floater { posMap = at + Vector3.up * 1.4f, text = "⚕ 補師", color = c, born = Time.time });
                    break;
                case "healcast":
                    floaters.Add(new Floater { posMap = at + Vector3.up * 1.6f, text = "⚕ 治療中…", color = c, born = Time.time });
                    if (Time.time > healSayUntil) { Say(text, 1.8f); healSayUntil = Time.time + 6f; }   // 大字提示不要一直洗版
                    Sfx.Play("charged", 0.4f, 1.4f);
                    break;
                case "enemyheal":
                    floaters.Add(new Floater { posMap = at + Vector3.up * 0.4f, text = text != null && text.StartsWith("+") ? "💚 補血 " + text : text, color = c, born = Time.time });   // 敵方補血：寫清楚是補血
                    MinionRig.SpawnFx(WorldFrame.FromWorld(at)); Sfx.Play("heal", 0.45f, 0.9f);
                    break;
                case "healbreak":
                    floaters.Add(new Floater { posMap = at + Vector3.up * 0.9f, text = text, color = c, born = Time.time });
                    Sfx.Play("block", 0.5f, 1.4f);
                    break;
                case "treasure":
                    Say(text, 3f);
                    floaters.Add(new Floater { posMap = at + Vector3.up * 1.2f, text = "💰 寶箱怪！", color = c, born = Time.time });
                    Sfx.Play("coin", 0.8f, 0.8f); Haptics.Play(Haptics.Kind.Medium);
                    break;
                case "treasureleave":
                    Say(text, 1.5f);
                    floaters.Add(new Floater { posMap = at + Vector3.up * 0.9f, text = "要逃了！", color = c, born = Time.time });
                    break;
                case "treasurefled":
                    Say(text, 2f);
                    floaters.Add(new Floater { posMap = at + Vector3.up * 0.9f, text = "逃走了…", color = c, born = Time.time });
                    Sfx.Play("dodge", 0.6f, 1.4f);
                    break;
                case "miniondie":
                    floaters.Add(new Floater { posMap = at + Vector3.up * 0.9f, text = "擊倒小怪", color = new Color(1f, 0.7f, 0.3f), born = Time.time });
                    Sfx.Play("poof", 0.8f); Sfx.Play("enemy_down", 0.45f, 1.5f);
                    break;
                case "specialwarn":
                    // 特殊敵人預備大招：大字提示要跳還是要蹲
                    Say(text, 1.6f);
                    floaters.Add(new Floater { posMap = at + Vector3.up * 2.2f, text = text, color = c, born = Time.time });
                    Sfx.Play("warn", 0.8f, 0.9f); Haptics.Play(Haptics.Kind.Medium);
                    break;
                case "minionwindup":
                    if (Battle.FlatDistance(at, Me.Feet) < 2f) { Sfx.Play("warn", 0.4f, 1.3f); Haptics.Play(Haptics.Kind.Light); }
                    break;
                case "minionattack":
                {
                    var atk = battle.minions.Find(mm => Battle.FlatDistance(mm.Feet, at) < 0.05f);
                    if (atk != null && Battle.IsRangedMinion(atk.minionKind)) Sfx.Play("shot", 0.6f, 0.9f + 0.05f * (atk.minionKind % 5));   // 遠程小怪：射擊聲
                    else Sfx.Play("cast_assassin", 0.5f, 0.8f);
                }
                    break;
                case "minionexplode":
                {
                    // 自爆小鬼爆炸
                    BossRig.SlamShockwave(WorldFrame.FromWorld(at), Skills.All["m_bomb"].areaRadius, c);
                    float dd = Battle.FlatDistance(at, Me.Feet);
                    Sfx.Play("boom", Mathf.Clamp01(1f - dd / 10f), 1.2f);
                    if (dd < 3f) { Haptics.Play(Haptics.Kind.Heavy); Kick(12f, 0f); }
                    break;
                }
                case "bossarrive":
                    Say("🔥 " + text, 3.5f);
                    break;
                case "bossincoming":
                    Say("⚠ " + text, 2.5f);
                    Sfx.Play("roar", 0.7f); Haptics.Play(Haptics.Kind.Heavy); Kick(14f, 0f);
                    break;
                case "quake":
                    Sfx.Play("boom", 0.9f); Haptics.Play(Haptics.Kind.Medium); Kick(8f, 0f);
                    // 震地波（熔岩震波／樹根波／潮汐環）不會發 cast 事件：在這裡讓 Boss 出手，不然會一直卡在預備姿勢
                    if (bossMode && (!coop || NetIsHost) && bossRig && bossWindup != null && Battle.IsQuake(Skills.All.TryGetValue(bossWindup, out var qs) ? qs : null))
                    {
                        bossRig.Attack(bossWindup);
                        if (coop && NetIsHost) NetSend?.Invoke(new Msg { t = "bfx", k = bossWindup, p = En.Feet });
                    }
                    break;
                case "round":
                    Say("⚔ " + text, 2f);
                    Sfx.Play("horn", 0.5f, 1.2f);
                    break;
                case "wavestart":
                    Say("♾ " + text, 2.5f);
                    Sfx.Play("horn", 0.8f, text != null && text.Contains("Boss") ? 0.75f : 1f);
                    break;
                case "wavecleared":
                    Say("✨ " + text + " 回復 10% 血量", 2.5f);
                    Sfx.Play("heal", 0.8f); Haptics.Play(Haptics.Kind.Success);
                    break;
                case "bossdown":
                    Say("🏆 " + text + "（回復 30% 血量）", 3.5f);
                    Sfx.Play("win", 0.8f); Haptics.Play(Haptics.Kind.Success);
                    break;
                case "dispel":
                    // 抗拒法環：地上的法陣＋衝擊波
                    SpellFx.DispelRing(WorldFrame.FromWorld(at), Skills.All["dispel"].areaRadius, c);
                    Sfx.Play("cast_mage", 0.9f, 0.7f); Sfx.Play("block", 0.6f, 0.8f);
                    Haptics.Play(Haptics.Kind.Medium); Kick(6f, 0f);
                    break;
                case "aoe":
                {
                    // Presentation only: skill-specific shapes use the existing event center and radius.
                    float rad = Skills.All.TryGetValue(text ?? "", out var asd) ? asd.areaRadius : 1.5f;
                    if (!NewSkillAreaFx(text, at, rad, true)) AdvancedFx.Area(text, WorldFrame.FromWorld(at), rad, c);   // 新技能：Codex 的專屬範圍特效
                    Sfx.Play(text == "frostfield" ? "cast_mage" : text == "detonate" ? "boom" : "cast_swordsman", 0.8f, 0.8f);
                    Haptics.Play(Haptics.Kind.Medium); Kick(6f, 0.04f);
                    break;
                }
                case "aoetick":   // 範圍攻擊的第二段起、毒爆：只播範圍特效
                    NewSkillAreaFx(text, at, Skills.All.TryGetValue(text ?? "", out var tsd) && tsd.areaRadius > 0f ? tsd.areaRadius : 1.2f, false);
                    break;
                case "holyzone":
                    SpellFx.HolyLanding(WorldFrame.FromWorld(at),text=="heavenpunish");   // 光柱落地
                    Sfx.Play("boom", Mathf.Clamp01(1f - Battle.FlatDistance(at, Me.Feet) / 15f), 1.4f);
                    if (text == "heavenpunish") Kick(10f, 0.05f);
                    break;
                case "barrier":
                    SpellFx.Impact("priest", c, WorldFrame.FromWorld(at + Vector3.up * 0.5f), 1.8f);
                    Sfx.Play("heal", 0.8f, 0.8f);
                    if (!string.IsNullOrEmpty(text)) Say("🛡 " + text, 2f);
                    break;
                case "barrierbreak":
                    BarrierBreakArt(at);
                    Sfx.Play("fail", 0.6f, 1.4f);
                    break;
                case "fogzone":
                    AdvancedFx.FogCast(WorldFrame.FromWorld(at));
                    Sfx.Play("cast_assassin", 0.7f, 0.7f);
                    break;
                case "petspawn":
                    AdvancedFx.Summon(text, WorldFrame.FromWorld(at), c);
                    Sfx.Play("summon", 0.7f, text == "golem" ? 0.6f : 1.3f);
                    break;
                case "petgone":
                    AdvancedFx.Dismiss(text, WorldFrame.FromWorld(at));
                    break;
                case "basicmelee":
                    // 近身揮砍（普攻、斬擊）：往前的新月斬擊弧
                    {
                        bool mineSwing = Battle.FlatDistance(at, Me.Feet) < 0.7f;
                        var swingDir = mineSwing ? cam.transform.forward : WorldFrame.DirFromWorld(Fighter.Flat(Me.Chest - at));
                        bool noviceSwing = text == "nv_swing" || text == "na_stick";   // 初心者：木頭色的短弧線
                        string swingCls = noviceSwing ? "novice_swing" : text == "na_dagger" ? "assassin" : "swordsman";
                        if(noviceSwing&&!mineSwing&&enemyRig)enemyRig.PlayAttack("novice",0f);
                        SpellFx.CastBurst(swingCls, c, WorldFrame.FromWorld(at + Vector3.up * 1f), swingDir, text == "slash" ? 1.4f : 0.9f);
                    }
                    Sfx.Play("cast_swordsman", 0.45f, text == "na_dagger" ? 1.4f : 1.1f);
                    break;
                case "taunt":
                    Say("😤 " + text, 1.8f);
                    Sfx.Play("roar", 0.5f, 1.2f);
                    break;
                case "dispelled":
                {
                    bool meHit = Vector3.Distance(at, Me.Chest) < 0.6f;
                    floaters.Add(new Floater { posMap = at + Vector3.up * 0.4f, text = meHit ? "蓄力被打斷！" : "打斷！", color = c, born = Time.time, screen = meHit });
                    if (meHit) { Haptics.Play(Haptics.Kind.Warning); Sfx.Play("warn", 0.6f); }
                    break;
                }
            }
        }

        // ================================================================ 3D 顯示
        // 召喚物的外觀（獵鷹、火靈、石像、分身）
        readonly Dictionary<Pet, PetRig> petGo = new Dictionary<Pet, PetRig>();

        readonly Dictionary<Pet,float> petVisualNext=new Dictionary<Pet,float>();
        void UpdatePetViews()
        {
            var live = new HashSet<Pet>(battle.pets);
            foreach (var p in battle.pets)
            {
                if (!p.alive || p.kind == "tamed") continue;   // 收服的魔物：身體用小怪的模型畫（SoloBattle.DungeonMap.cs UpdateNpcRigs）
                if (!petGo.TryGetValue(p, out var rig) || rig == null)
                {
                    var ownerCol = p.owner != null && p.owner.cls != null ? p.owner.cls.color : Color.white;
                    rig = PetRig.Create(p.kind, ownerCol);
                    petGo[p] = rig;petVisualNext[p]=p.next;
                }
                if(petVisualNext.TryGetValue(p,out var previous)&&p.next>previous+.001f){rig.ActionPulse();petVisualNext[p]=p.next;}
                var forward = p.owner != null ? p.owner.forward : Vector3.forward;
                forward.y = 0f;
                var rotation = forward.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(forward.normalized, Vector3.up) : Quaternion.identity;
                rig.SetPose(WorldFrame.FromWorld(p.pos), WorldFrame.RotFromWorld(rotation),
                    Time.time + p.id * 0.37f, p.maxHp > 0f ? p.hp / p.maxHp : 1f);
            }
            foreach (var kv in new List<KeyValuePair<Pet, PetRig>>(petGo))
                if (!live.Contains(kv.Key) || !kv.Key.alive)
                {
                    if (kv.Value != null) Destroy(kv.Value.gameObject);
                    petGo.Remove(kv.Key);petVisualNext.Remove(kv.Key);
                }
        }

        void UpdateVisuals()
        {
            UpdateHazardViews();
            UpdatePetViews();
            UpdateQuakeVisuals();
            UpdatePickups();
            UpdateAllyRigs();
            UpdateNpcRigs();   // 副本的劇情人物
            UpdateBarrierViews();   // 主教的聖域障壁
            var en = En;
            var feetS = WorldFrame.FromWorld(en.Feet);
            UpdateChargeFx();
            // 敵人角色：腳的位置、面向、走路速度、詠唱、被打中、倒地
            var fwdS = WorldFrame.DirFromWorld(en.forward);
            float dt = Mathf.Max(1e-3f, Time.deltaTime);
            if (enemyRig)
            {
                enemyRig.SetPose(feetS, fwdS);
                enemyRig.MoveSpeed = Mathf.Lerp(enemyRig.MoveSpeed, Fighter.Flat(en.Feet - lastEnemyFeet).magnitude / dt, 0.2f);
                enemyRig.Charge = en.charging != null ? Mathf.Max(0.01f, battle.ChargeProgress(en)) : 0f;
                if (RemotePlay && NetMode && !coop && PeerIds.Count > 0) DriveFromPeer(enemyRig, PeerIds[0]);   // 遠端對手：照他的手機動
            }
            if (worldArt) UpdateWorldArt(en, feetS, fwdS, dt);   // 世界 Boss 的外觀（SoloBattle.WorldBoss.cs）
            if (bossRig)
            {
                // Boss：位置、面向、走路；開始蓄力＝預備動作（時間＝蓄力時間）
                var rot = fwdS.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(new Vector3(fwdS.x, 0f, fwdS.z).normalized, Vector3.up) : bossRig.transform.rotation;
                bossRig.transform.SetPositionAndRotation(feetS, rot);
                bossRig.MoveSpeed = Mathf.Lerp(bossRig.MoveSpeed, Fighter.Flat(en.Feet - lastEnemyFeet).magnitude / dt, 0.2f);
                if (en.cls != null && en.cls.id == "boss_castle")
                {
                    if (!bossSpriteRoot) { bossSpriteRoot = new GameObject("Castle boss puppet"); bossSprite = SpriteEnemyView.Create(SpriteMonsters.CastleBoss, bossSpriteRoot.transform); }
                    bossRig.transform.localScale = Vector3.zero;   // 3D 巨像藏起來（SetVisible 會把零件重新打開，所以用縮放）
                    bossSpriteRoot.transform.SetPositionAndRotation(feetS, rot);
                    bossSprite.MoveSpeed = bossRig.MoveSpeed;
                    bossSprite.Aura = en.Alive && en.teamHasteUntil > battle.now ? new Color(1f, 0.08f, 0.04f, 1f) : Color.clear;   // 攻擊加速中：身上冒紅光
                    bool showB = !en.Alive || bossSeen || bossAliveShown;
                    if (bossSpriteRoot.activeSelf != showB) bossSpriteRoot.SetActive(showB);
                }
                string cid = en.charging != null ? en.charging.id : null;
                if (cid != null && cid != bossChargingId)
                {
                    bossWindup = cid;
                    bossRig.Windup(cid, Mathf.Max(0.3f, en.charging.charge * en.chargeScale * (1f - battle.ChargeProgress(en))));
                    if (bossSprite) bossSprite.Windup(Mathf.Max(0.3f, battle.ChargeTime(en, en.charging) * (1f - battle.ChargeProgress(en))), cid);
                    if (cid == "b_rain") Sfx.Play("roar", 0.7f);
                }
                bossChargingId = cid;
                if (en.hp < lastBossHp - 0.01f) { bossRig.PlayHit(); if (bossSprite) bossSprite.PlayHit(); }
                lastBossHp = en.hp;
                if (!endless && !en.Alive && !enemyDeadShown) bossRig.SetDead(true);
                if (bossSprite) bossSprite.SetDead(!en.Alive);
                if (endless)
                {
                    // 無盡模式：Boss 出現（從地底冒出）／倒下（崩塌，3 秒後隱藏）
                    if (en.Alive && !bossAliveShown && bossRig.Theme != battle.Theme)
                    {
                        // 換主題的 Boss（熔岩巨像 ↔ 腐化樹王）：重建外觀
                        Destroy(bossRig.gameObject);
                        bossRig = BossRig.Create(battle.Theme); ApplyBossRigScale(battle.Theme);
                        bossRig.transform.SetPositionAndRotation(feetS, rot);
                    }
                    if (en.Alive && !bossAliveShown)
                    {
                        bossAliveShown = true; bossHideAt = -1f; bossEnragedShown = false; bossPhase2Shown = false; bossShellShown = false;
                        bossRig.SetDead(false); bossRig.SetEnraged(false); bossRig.SetVisible(true);
                        bossRig.transform.position = feetS;
                        SpawnFade.Play(bossRig.gameObject);   // 淡入出現
                        if (battle.Theme == 1) BossRig.RootEruption(feetS, 2.5f);
                        else if (battle.Theme == 2) SeaFx.Splash(feetS, 3f);
                        else BossRig.SlamShockwave(feetS, 2.5f, new Color(1f, 0.35f, 0.1f));
                        Sfx.Play("roar"); Haptics.Play(Haptics.Kind.Heavy); Kick(14f, 0f);
                    }
                    else if (!en.Alive && bossAliveShown)
                    {
                        bossAliveShown = false; bossRig.SetDead(true); bossHideAt = Time.time + 3f;
                    }
                    if (bossHideAt > 0f && Time.time > bossHideAt) { bossRig.SetVisible(false); bossHideAt = -1f; }
                }
                // 地裂重擊蓄力中：Boss 周圍的紅圈（站在圈裡會被打）
                bool slamming = en.charging != null && en.charging.areaRadius > 0f && en.Alive;
                bool fan = slamming && en.charging.arcHalf > 0f;   // 魔劍士的斬擊：只打前方扇形 → 地上畫扇形
                if (fan)
                {
                    if (!slamFanGo) { slamFanGo = Prim(PrimitiveType.Quad, new Color(1f, 0.1f, 0.05f, 0.3f), true); }
                    slamFanGo.GetComponent<MeshFilter>().sharedMesh = FanMesh(en.charging.arcHalf);
                    float rr = en.charging.areaRadius + Fighter.BodyRadius;
                    slamFanGo.SetActive(true);
                    slamFanGo.transform.position = WorldFrame.FromWorld(new Vector3(en.Feet.x, 0.02f, en.Feet.z));
                    var ff = WorldFrame.DirFromWorld(en.forward); ff.y = 0f; if (ff.sqrMagnitude > 1e-6f) slamFanGo.transform.rotation = Quaternion.LookRotation(ff.normalized, Vector3.up);
                    slamFanGo.transform.localScale = new Vector3(rr, 1f, rr);
                    float pr = battle.ChargeProgress(en), k = 0.5f + 0.5f * Mathf.Sin(Time.time * (6f + 12f * pr));
                    slamFanGo.GetComponent<Renderer>().material.color = new Color(1f, 0.12f, 0.05f, (0.18f + 0.35f * pr) * (0.6f + 0.4f * k));
                    slamming = false;
                }
                else if (slamFanGo) slamFanGo.SetActive(false);
                if (slamming)
                {
                    if (!slamGo) slamGo = Prim(PrimitiveType.Cylinder, new Color(1f, 0.1f, 0.05f, 0.3f), true);
                    float rr = en.charging.areaRadius + Fighter.BodyRadius;
                    slamGo.SetActive(true);
                    var slamC = en.charging.id == "b_leap" || en.charging.atTarget ? en.aimPoint : en.Feet;   // 熔岩躍擊／樹根爆發：紅圈在落點
                    slamGo.transform.position = WorldFrame.FromWorld(new Vector3(slamC.x, 0.02f, slamC.z));
                    slamGo.transform.localScale = new Vector3(rr * 2f, 0.003f, rr * 2f);
                    float pr = battle.ChargeProgress(en), k = 0.5f + 0.5f * Mathf.Sin(Time.time * (6f + 12f * pr));
                    slamGo.GetComponent<Renderer>().material.color = new Color(1f, 0.12f, 0.05f, (0.15f + 0.3f * pr) * (0.6f + 0.4f * k));
                }
                else if (slamGo) slamGo.SetActive(false);
            }
            UpdateMinionVisuals(dt);
            lastEnemyFeet = en.Feet;
            if (en.hp < lastEnemyHp - 0.01f) { if (enemyRig) enemyRig.PlayHit(); if (dummyMode) { dummyDamage += lastEnemyHp - en.hp; dummyHits++; } }
            lastEnemyHp = en.hp;
            if (!en.Alive && !enemyDeadShown) { if (enemyRig) enemyRig.SetDead(true); enemyDeadShown = true; }
            bool guarded = en.blockUntil > battle.now || en.shieldUntil > battle.now || en.counterUntil > battle.now || en.armorUntil > battle.now;
            if (enemyRig) enemyRig.Guarding = guarded && en.Alive;
            bool bossShell = bossMode && en.Alive && (bossAi != null ? bossAi.Shell : bossShellShown);
            if (bossAi != null) bossShellShown = bossAi.Shell;
            if (bossRoarStrikeAt > 0f && Time.time >= bossRoarStrikeAt) { bossRoarStrikeAt = -1f; if (bossRig) bossRig.Attack(bossRoarPose); }
            enemyShield.SetActive((guarded && !NetMode || bossShell) && en.Alive);   // 雙人：對手是真人，不蓋護盾球（改用方框顏色表示）
            if (bossShell)
            {
                // Boss 第二階段的護盾：罩住整隻 Boss 的金色光球（輕輕脈動）
                float pz = 1f + 0.04f * Mathf.Sin(Time.time * 4f);
                enemyShield.transform.position = WorldFrame.FromWorld(new Vector3(en.head.x, en.head.y * 0.5f, en.head.z));
                enemyShield.transform.localScale = new Vector3(2.6f, 3.9f, 2.6f) * pz;
                enemyShield.GetComponent<Renderer>().material.color = new Color(1f, 0.82f, 0.35f, 0.18f + 0.06f * Mathf.Sin(Time.time * 4f));
            }
            else if (guarded)
            {
                enemyShield.transform.position = WorldFrame.FromWorld(en.Chest);
                enemyShield.transform.localScale = new Vector3(0.9f, 1.9f, 0.9f);
                var col = en.armorUntil > battle.now ? new Color(0.99f, 0.83f, 0.3f, 0.28f) : en.counterUntil > battle.now ? new Color(0.96f, 0.45f, 0.71f, 0.3f) : en.shieldUntil > battle.now ? new Color(0.6f, 0.65f, 0.7f, 0.3f) : new Color(0.38f, 0.65f, 0.98f, 0.3f);
                enemyShield.GetComponent<Renderer>().material.color = col;
            }


            // 法術：球體＋拖尾
            var alive = new HashSet<Projectile>(battle.projectiles);
            foreach (var p in battle.projectiles)
            {
                if (!projGo.TryGetValue(p, out var go))
                {
                    // 依技能的法術造型（箭、火球、冰錐、雷光、劍氣、飛刀…），已含光暈與拖尾
                    string fxCls = p.owner == En ? enemyClassUsed : (p.owner.isAlly ? p.owner.cls.id : myClass);
                    go = (p.skill.cls == "minion" || p.skill.cls == "boss" || (bossMode || daily != null) && (p.owner == En || p.owner.isMinion) ? BossRig.CreateProjectileVisual(p.skill.id) : null)   // Boss／小怪的招式一律用專屬外觀（教學木頭人的橫掃＝衝擊波，不是火球）
                         ?? SpellFx.CreateProjectileVisual(p.skill, fxCls);
                    projGo[p] = go;
                    if(p.skill.id=="pet_ice")foreach(var pair in petGo)if(pair.Key.kind=="ice"&&pair.Value&&Vector3.Distance(pair.Key.pos,p.pos)<.8f)pair.Value.ActionPulse();
                    if (p.owner == En && !bossMode)
                    {
                        if (enemyRig && !enemyRig.Attacking) enemyRig.PlayAttack(enemyClassUsed==Skills.Novice?(p.skill.id=="nv_swing"?"novice":"novice_throw"):AttackKindOf(enemyClassUsed), 0.08f);   // 敵人出招動作＋光效（普攻已經在預警時開始擺架勢）
                        SpellFx.CastBurst(enemyClassUsed==Skills.Novice?SpellFx.NoviceStyle(p.skill.id):enemyClassUsed=="swordsman"?SpellFx.SwordStyle(p.skill.id):enemyClassUsed, p.skill.color, WorldFrame.FromWorld(p.pos), WorldFrame.DirFromWorld(p.dir), 1f);
                        if (NetMode) Sfx.Cast(enemyClassUsed, 0.55f);   // 雙人：對手的法術不會經過 Battle 的 cast 事件
                    }
                }
                var dirS = WorldFrame.DirFromWorld(p.Heading);   // 弧線（風刃）朝著路徑的切線
                go.transform.SetPositionAndRotation(WorldFrame.FromWorld(p.pos), dirS.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(dirS, Vector3.up) : Quaternion.identity);
                go.transform.localScale = Vector3.one * p.FadeK;   // 飛超過射程：縮小淡出
                // 敵人的法術逼近時畫面邊框閃紅
                if ((p.owner == En || p.owner.isMinion) && Vector3.Distance(p.pos, Me.Chest) < 2.5f && Vector3.Dot(p.dir, Me.Chest - p.pos) > 0)
                {
                    // 法術逼近：警告音＋震動（同一波只響一次）
                    if (incomingFlash < 0.05f && Time.time - lastWarn > 0.8f) { lastWarn = Time.time; Sfx.Play("warn", 0.7f); Haptics.Play(Haptics.Kind.Warning); }
                    incomingFlash = Mathf.Max(incomingFlash, 0.6f);
                }
            }
            foreach (var kv in new List<KeyValuePair<Projectile, GameObject>>(projGo))
                if (!alive.Contains(kv.Key))
                {
                    // Boss 的落石落地：小型衝擊波＋悶響
                    if (kv.Key.skill.id == "b_rain" && kv.Key.pos.y < 0.6f)
                    {
                        BossRig.SlamShockwave(WorldFrame.FromWorld(new Vector3(kv.Key.pos.x, 0f, kv.Key.pos.z)), 0.9f, kv.Key.skill.color);
                        Sfx.Play("boom", Mathf.Clamp01(0.9f - Battle.FlatDistance(kv.Key.pos, Me.Feet) / 12f), 1.3f);
                    }
                    if (kv.Key.skill.id == "arcanewyrm") SpellFx.WyrmFade(kv.Value);   // 光龍：從頭到尾散成光粒（美術自己銷毀）
                    else Destroy(kv.Value, 0.25f);
                    projGo.Remove(kv.Key);
                }

            // 火海：地上的燃燒圓盤（閃爍）＋不時冒出火焰
            var liveBurns = new HashSet<BurnZone>(battle.burns);
            foreach (var z in battle.burns)
            {
                if (!burnGo.TryGetValue(z, out var go))
                {
                    if (z.skill != null && z.skill.self == SelfKind.Fog)
                        go = PoisonFogView.Create(z.radius);
                    else if (z.skill != null && z.skill.groundZone)
                        go = HolyZoneView(z);
                    else
                    {
                        go = Prim(PrimitiveType.Cylinder, new Color(1f, 0.35f, 0.05f, 0.45f), true);
                        go.transform.localScale = new Vector3(z.radius * 2f, 0.004f, z.radius * 2f);
                    }
                    burnGo[z] = go;
                }
                go.transform.position = WorldFrame.FromWorld(z.pos + Vector3.up * 0.015f);
                float left = Mathf.Clamp01((z.until - battle.now) / 2f);   // 最後 2 秒淡出
                float flick = 0.35f + 0.15f * Mathf.Sin(Time.time * 13f + z.pos.x * 7f) + 0.1f * Mathf.Sin(Time.time * 29f);
                if (z.skill != null && z.skill.self == SelfKind.Fog)
                {
                    // 影舞者的毒霧：綠色、慢慢翻騰
                    go.transform.rotation = WorldFrame.RotFromWorld(Quaternion.identity);
                    go.GetComponent<PoisonFogView>().SetFade(left);
                    continue;
                }
                if (z.skill != null && z.skill.groundZone) { TickHolyZone(z, go); continue; }   // 審判之地
                go.GetComponent<Renderer>().material.color = new Color(1f, 0.3f + 0.15f * flick, 0.05f, flick * left);
                if (UnityEngine.Random.value < Time.deltaTime * 2.2f)
                {
                    var r2 = UnityEngine.Random.insideUnitCircle * z.radius * 0.85f;
                    SpellFx.Impact("mage", new Color(1f, 0.45f, 0.1f), WorldFrame.FromWorld(z.pos + new Vector3(r2.x, 0.05f, r2.y)), 0.6f);
                }
            }
            foreach (var kv in new List<KeyValuePair<BurnZone, GameObject>>(burnGo))
                if (!liveBurns.Contains(kv.Key)) { Destroy(kv.Value); burnGo.Remove(kv.Key); }

            // 攻擊預警①：敵人的攻擊已經放出來（方向不會再變）→ 地上畫出它的飛行路線（紅線）
            {
                var liveLines = new HashSet<Projectile>();
                foreach (var p in battle.projectiles)
                {
                    bool hostile = p.owner == En || p.owner.isMinion || (p.remote && !p.owner.isAlly);
                    if (!p.alive || p.Fading || !hostile || p.lob || p.skill.fromAbove || p.Curved || p.skill.areaRadius > 0f) continue;
                    if (p.target != null && p.target != Me) continue;   // 合作：打隊友的不畫
                    liveLines.Add(p);
                    if (!projLine.TryGetValue(p, out var ln) || !ln) { ln = Prim(PrimitiveType.Cube, new Color(1f, 0.15f, 0.15f, 0.4f), true); projLine[p] = ln; }
                    var a = p.pos; a.y = 0.02f;
                    float left = Mathf.Max(0.1f, p.skill.rangeMax * p.rangeMul - p.traveled);
                    var d = Fighter.Flat(p.dir); if (d == Vector3.zero) d = Vector3.forward;
                    float len = left * Mathf.Max(0.2f, new Vector2(p.dir.x, p.dir.z).magnitude);
                    var b = a + d * len;
                    ln.transform.position = WorldFrame.FromWorld((a + b) / 2f);
                    ln.transform.rotation = WorldFrame.RotFromWorld(Quaternion.LookRotation(d, Vector3.up));
                    ln.transform.localScale = new Vector3(p.skill.duckable ? 0.6f : Mathf.Max(0.12f, p.skill.radius * 2f), 0.004f, len);
                    float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 14f);
                    ln.GetComponent<Renderer>().material.color = new Color(1f, p.skill.duckable ? 0.5f : 0.15f, 0.1f, 0.3f + 0.25f * pulse);
                }
                foreach (var kv in new List<KeyValuePair<Projectile, GameObject>>(projLine))
                    if (!liveLines.Contains(kv.Key)) { if (kv.Value) Destroy(kv.Value); projLine.Remove(kv.Key); }
                // 衝刺路線（荊棘衝鋒獸開始衝的那一刻才畫）
                foreach (var kv in new List<KeyValuePair<Battle.Lane, GameObject>>(laneGo))
                    if (!kv.Key.alive || battle.now > kv.Key.until) { if (kv.Value) Destroy(kv.Value); laneGo.Remove(kv.Key); }
            }
            // 攻擊預警②：隕石下落中 → 落點的紅圈（走出紅圈就閃得掉）
            var liveLand = new HashSet<Projectile>();
            foreach (var p in battle.projectiles)
            {
                // 從天而降（往下飛）或拋物線毒液彈（已經放出，落點固定）→ 落點紅圈
                if (!(p.lob || (p.skill.fromAbove && p.dir.y <= -0.5f))) continue;
                liveLand.Add(p);
                if (!landGo.TryGetValue(p, out var lg))
                {
                    lg = Prim(PrimitiveType.Cylinder, p.lob ? new Color(0.6f, 1f, 0.2f, 0.35f) : new Color(1f, 0.1f, 0.1f, 0.35f), true);
                    float lr = p.skill.id == "meteor" ? Battle.BurnRadius : p.skill.radius + Fighter.BodyRadius;
                    lg.transform.localScale = new Vector3(lr * 2f, 0.003f, lr * 2f);
                    landGo[p] = lg;
                }
                var lp = p.lob ? p.landAt : p.pos;
                lg.transform.position = WorldFrame.FromWorld(new Vector3(lp.x, 0.025f, lp.z));
                float k = 0.5f + 0.5f * Mathf.Sin(Time.time * 14f);
                lg.GetComponent<Renderer>().material.color = new Color(1f, 0.1f, 0.1f, 0.2f + 0.25f * k);
            }
            foreach (var kv in new List<KeyValuePair<Projectile, GameObject>>(landGo))
                if (!liveLand.Contains(kv.Key)) { Destroy(kv.Value); landGo.Remove(kv.Key); }

            // 陷阱：地板上的扁圓盤（生效前是灰色）
            var liveTraps = new HashSet<Trap>(battle.traps);
            foreach (var t in battle.traps)
            {
                if (!trapGo.TryGetValue(t, out var go))
                {
                    go = SpellFx.CreateTrapVisual(t.skill);   // Codex 的陷阱外觀（捕獸夾、連環陷阱、地雷）；不認得的回 null
                    if (go == null)
                    {
                        go = Prim(PrimitiveType.Cylinder, Color.gray, true);
                        go.transform.localScale = new Vector3(t.skill.radius * 2f, 0.005f, t.skill.radius * 2f);
                    }
                    trapGo[t] = go;
                }
                go.transform.position = WorldFrame.FromWorld(t.pos + Vector3.up * 0.01f);
                var tr0 = go.GetComponent<Renderer>();
                if (tr0 != null && go.GetComponent<TrapArtView>() == null) tr0.material.color = t.Armed(battle.now) ? WithAlpha(t.skill.color, 0.6f) : new Color(0.6f, 0.6f, 0.6f, 0.4f);
                else SpellFx.SetTrapArmed(go, t.Armed(battle.now));
            }
            foreach (var kv in new List<KeyValuePair<Trap, GameObject>>(trapGo))
                if (!liveTraps.Contains(kv.Key))
                {
                    var tk = kv.Key;
                    if (tk.skill.areaRadius > 0f && battle.now < tk.until)
                    {
                        // 地雷被踩到：大爆炸（範圍＝爆炸半徑）
                        SpellFx.MineBlast(WorldFrame.FromWorld(new Vector3(tk.pos.x, 0f, tk.pos.z)), tk.skill.areaRadius, tk.skill.color);
                        Sfx.Play("boom", Mathf.Clamp01(1.1f - Battle.FlatDistance(tk.pos, Me.Feet) / 12f), 0.9f); Haptics.Play(Haptics.Kind.Medium); Kick(8f, 0.04f);
                    }
                    else Burst(tk.pos, tk.skill.color);
                    Destroy(kv.Value); trapGo.Remove(kv.Key);
                }

            incomingFlash = Mathf.Max(0f, incomingFlash - Time.deltaTime * 2f);
        }

        /// <summary>詠唱光效：我的在手機前方（小），敵人的在角色手邊；換招或結束就收掉</summary>
        void UpdateChargeFx()
        {
            var mine = Me.charging;
            if (mine != myFxSkill)
            {
                if (myChargeFx) myChargeFx.Stop();
                myChargeFx = mine != null ? SpellFx.StartCharge(myClass, mine.color, cam.transform, new Vector3(0f, -0.15f, 0.45f), 0.35f) : null;
                myFxSkill = mine;
            }
            if (myChargeFx) myChargeFx.Progress = battle.ChargeProgress(Me);

            var theirs = En.Alive ? En.charging : null;
            if (theirs != enemyFxSkill)
            {
                if (enemyChargeFx) enemyChargeFx.Stop();
                var anchor = enemyRig ? enemyRig.transform : remoteAnchor;
                enemyChargeFx = theirs != null && anchor ? SpellFx.StartCharge(enemyClassUsed, theirs.color, anchor, new Vector3(0f, 1.2f, 0.4f), 1f) : null;
                enemyFxSkill = theirs;
            }
            if (enemyChargeFx) enemyChargeFx.Progress = battle.ChargeProgress(En);
        }

        void Burst(Vector3 posMap, Color c)
        {
            var go = Prim(PrimitiveType.Sphere, WithAlpha(c, 0.8f));
            go.transform.position = WorldFrame.FromWorld(posMap);
            StartCoroutine(BurstAnim(go, c));
        }

        System.Collections.IEnumerator BurstAnim(GameObject go, Color c)
        {
            var r = go.GetComponent<Renderer>();
            for (float t = 0; t < 0.35f && go; t += Time.deltaTime)
            {
                go.transform.localScale = Vector3.one * (0.1f + t * 2.2f);
                r.material.color = WithAlpha(c, 0.8f * (1f - t / 0.35f));
                yield return null;
            }
            if (go) Destroy(go);
        }

        /// <summary>預警用（紅線、紅圈、陷阱、火海、瞄準線）：不做深度測試、最後才畫 → 敵人靠近時不會被敵人模型擋住</summary>
        Material hintMat;
        Material HintMat()
        {
            if (hintMat) return hintMat;
            var sh = Shader.Find("UI/Default");
            if (sh != null)
            {
                hintMat = new Material(sh);
                hintMat.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
            }
            else hintMat = new Material(mat);
            hintMat.renderQueue = 3500;
            return hintMat;
        }

        GameObject Prim(PrimitiveType type, Color c, bool onTop = false)
        {
            var go = GameObject.CreatePrimitive(type);
            Destroy(go.GetComponent<Collider>());
            var r = go.GetComponent<Renderer>();
            r.material = onTop ? HintMat() : mat;
            r.material.color = c;
            return go;
        }

        static Color WithAlpha(Color c, float a) { c.a = a; return c; }

        /// <summary>Boss 外觀的大小：熔岩巨像（主題 0）是其他 Boss 的 2 倍（使用者要求）；判定半徑、身高跟著改</summary>
        public const float GolemScaleMul = 2f;
        static float BossVisScale(int theme) => DevSeed.BossScale * (theme == 0 ? GolemScaleMul : 1f);
        void ApplyBossRigScale(int theme)
        {
            float s = BossVisScale(theme);
            if (bossRig) bossRig.transform.localScale = Vector3.one * s;
            var b = battle != null ? battle.enemy : null;
            if (b != null && b.cls != null && b.cls.id == "boss")
            {
                b.bodyRadius = (Battle.BossModelRadius + Battle.BossBodyExtra) * s;
                b.head.y = BossRig.Height * s;
            }
        }
        void Say(string s, float secs) { message = s; messageUntil = Time.time + secs; }

        // ================================================================ 介面（GameRoot 在單人場地完成後呼叫）
        void Styles()
        {
            if (label != null) return;
            int fs = Mathf.RoundToInt(Screen.height / 46f);
            label = new GUIStyle(GUI.skin.label) { fontSize = fs, wordWrap = true }; label.normal.textColor = Color.white;
            small = new GUIStyle(label) { fontSize = Mathf.RoundToInt(fs * 0.8f) };
            button = new GUIStyle(GUI.skin.button) { fontSize = fs, wordWrap = true };
            big = new GUIStyle(label) { fontSize = fs * 2, alignment = TextAnchor.MiddleCenter };
            center = new GUIStyle(label) { alignment = TextAnchor.MiddleCenter };
        }

        public void DrawGUI()
        {
            Diag.Mark = "戰鬥:畫面";
            DrawGalleryHud();
            DrawSkyHud();   // 天穹飛毯
            DrawEnemySkillHud();   // 敵人招式：後方突襲、跳、蹲（SoloBattle.EnemySkills.cs）：跳／蹲／往哪邊閃（SoloBattle.Carpet.cs）
            Styles();
            TickWalk();   // 新手指引：這一步要按哪一顆按鈕（SoloBattle.Walkthrough.cs）
            if (!NetMode && phase != Phase.Fighting && !Story.DifficultyOpen(difficulty)) difficulty = Story.MaxOpenDifficulty;   // 還沒解鎖的難度不能用（以前預設普通的存檔：退回簡單）
            if (StoryVideo.Active) { StoryVideo.DrawGUI(); return; }   // 劇情影片（下載中、播放）蓋住整個畫面
            TipInput();   // 情境教學的提示卡：先吃掉落在卡片上的點擊（SoloBattle.Tips.cs）
            // 技能說明視窗只屬於打開它的那個畫面：換畫面（整備、角色、地圖、對話、開打／結算）或這個介面有一陣子沒畫（回到大廳、村子）就關掉，
            // 免得說明視窗殘留、蓋在其他視窗上
            string ctx = $"{phase}|{prepGo != null}|{charOpen}|{storyMapOpen}|{dlg != null}";
            if (ctx != infoCtx || Time.frameCount - infoFrame > 2) infoSkill = null;
            infoCtx = ctx; infoFrame = Time.frameCount;
            // 技能說明視窗開著：底下的畫面照畫但不能按（GUI.enabled=false），說明視窗畫在最上面
            bool infoOpen = infoSkill != null && Skills.All.ContainsKey(infoSkill);
            bool talking = dlg != null;
            if (infoOpen || charOpen || storyMapOpen || talking || prepGo != null) GUI.enabled = false;
            if (!(storyMapOpen && townWalk.Active)) DrawScreens();   // 3D 城鎮：不畫底下的選擇畫面（才看得到城鎮）
            GUI.enabled = true;
            if (talking) DrawDialogue();
            else if (charOpen) DrawCharacter();
            else if (prepGo != null) { if (infoOpen) GUI.enabled = false; DrawPrep(); GUI.enabled = true; if (infoOpen) DrawSkillInfo(); }   // 出發前的整備（技能說明疊在上面時，底下的整備畫面不能按——說明視窗的按鈕正好疊在「出發」上，以前點換技能會直接開打）
            else if (storyMapOpen) DrawStoryMap();
            else if (infoOpen) DrawSkillInfo();
            DrawGuide();   // 村莊新手導覽（SoloBattle.Guide.cs）
            DrawIntroOutro();   // 戰鬥開始／結束的文字
            DrawReadyCheck();   // 戰鬥準備的步驟卡
            GestureStatsPref.Draw();   // 📊 手勢速度（設定打開時）
            DrawQuestPanel();   // 右上角的任務面板（SoloBattle.NoviceRoute.cs）
            DrawTip();   // 情境教學：畫在最上面
        }

        // ---------------------------------------------------------------- 技能詳細說明（點技能卡打開）
        string infoSkill;          // 正在看說明的技能（null＝沒開）
        string infoCtx; int infoFrame;
        float hudStackBottom;   // 戰鬥畫面上方資訊（敵人卡、隊友、經驗條、角色按鈕、藥水列）的下緣   // 說明視窗是在哪個畫面打開的、上次畫介面的幀

        void DrawSkillInfo()
        {
            var s = phase != Phase.Setup || ProfileSetup ? (Progress.Char(myClass).ModdedSkill(infoSkill) ?? Skills.All[infoSkill]) : Skills.All[infoSkill];   // 無盡模式：顯示技能樹強化後的數值
            float W = Screen.width, H = Screen.height;
            var safe = Screen.safeArea;
            float topY = H - safe.yMax, botY = H - safe.y;
            int fs = UiKit.BaseFont, fsS = Mathf.RoundToInt(fs * 0.82f), fsL = Mathf.RoundToInt(fs * 1.3f);
            float pad = W * 0.04f, gap = pad * 0.5f;
            // 背景變暗；點視窗外面也會關掉
            GUI.color = new Color(0f, 0f, 0f, 0.6f); GUI.DrawTexture(new Rect(0, 0, W, H), Texture2D.whiteTexture); GUI.color = Color.white;
            var r = new Rect(pad, topY + pad, W - pad * 2, botY - topY - pad * 2);
            UiKit.Card(r, 0.94f, s.color, 0.9f);
            float isz = Mathf.Min(fs*4.5f,r.width*.27f);
            var ir = new Rect(r.x + gap * 1.5f, r.y + gap * 1.5f, isz, isz);
            UiKit.Badge(ir,SkillIcons.Get(s.id),s.color,2);
            float tx = ir.xMax + gap * 1.5f, tw = r.xMax - tx - gap * 1.5f;
            string clsName = Advanced.Get(s.adv)?.name ?? (Skills.Classes.TryGetValue(Skills.BasicClassOf(s) ?? s.cls, out var cd) ? cd.name : "");
            UiKit.Text(new Rect(tx, ir.y, tw, isz * 0.48f), s.name, fsL, Color.white, TextAnchor.MiddleLeft, true);
            UiKit.Text(new Rect(tx, ir.y + isz * 0.48f, tw, isz * 0.26f), $"{clsName}・{SkillInfo.TypeName(s)}", fsS, s.color, TextAnchor.MiddleLeft, true);
            UiKit.Text(new Rect(tx, ir.y + isz * 0.74f, tw, isz * 0.26f), SkillInfo.CostLine(s), fsS, new Color(0.75f, 0.85f, 1f));

            bool inSetup = phase == Phase.Setup;
            float bh = fs * 2.4f, by = r.yMax - gap * 1.5f - bh;
            var body = new Rect(r.x + gap * 1.5f, ir.yMax + gap, r.width - gap * 3, by - gap - (ir.yMax + gap));
            UiKit.Card(body,.72f,s.color,.4f);
            body = new Rect(body.x+gap,body.y+gap,body.width-gap*2,body.height-gap*2);
            UiKit.Text(body, SkillInfo.Detail(s), fsS, new Color(0.92f, 0.94f, 1f), TextAnchor.UpperLeft, false, 0.5f);

            if (inSetup && SetupSkills is var list && Array.IndexOf(list, s.id) >= 0)
            {
                bool on = myLoadout.Contains(s.id);
                float bw = (r.width - gap * 4) / 2f;
                bool full = BaseCount >= Mathf.Max(1, BaseNeed);
                if (UiKit.Button(new Rect(r.x + gap * 1.5f, by, bw, bh), on ? "移除這個技能" : full ? "換上這個技能" : "✔ 選這個技能", fs, !on, on ? new Color(1f, 0.5f, 0.45f) : s.color))
                {
                    if (on) myLoadout.Remove(s.id);
                    else PickSkill(s.id);
                    infoSkill = null;
                }
                if (UiKit.Button(new Rect(r.x + gap * 2.5f + bw, by, bw, bh), "關閉", fs)) infoSkill = null;
            }
            else if (UiKit.Button(new Rect(r.x + gap * 1.5f, by, r.width - gap * 3, bh), "關閉", fs)) infoSkill = null;
            // 點視窗外面：關閉
            var e = Event.current;
            if (e.type == EventType.MouseDown && !r.Contains(e.mousePosition)) { infoSkill = null; e.Use(); }
        }

        void DrawScreens()
        {
            if (phase == Phase.Setup) DrawSetup();
            else if (phase == Phase.Fighting || phase == Phase.Over)
            {
                // 畫面震動：整個介面跟著抖
                var keep = GUI.matrix;
                if (shake > 0.5f)
                {
                    float sx = (Mathf.PerlinNoise(Time.time * 40f, 0f) - 0.5f) * 2f * shake, sy = (Mathf.PerlinNoise(0f, Time.time * 40f) - 0.5f) * 2f * shake;
                    GUI.matrix = Matrix4x4.Translate(new Vector3(sx, sy, 0f)) * keep;
                }
                // 自己的手：骨架畫在最底層（場景背景會蓋住相機畫面裡真正的手）
                if (phase == Phase.Fighting && Hand != null && Hand.HandVisible)
                    Hand.DrawSkeleton(Skills.Classes[myClass].color, Hand.CurrentNumber > 0 ? $"✋ {Hand.CurrentNumber}" : null);
                ExDialogInput();       // 故事探索的 NPC 對話框：先吃掉點擊（SoloBattle.Explore.cs）
                DrawHud();
                GUI.matrix = keep;
                DrawExploreDialog();   // 對話框畫在最上層、不跟著畫面震動
                DashTapInput();        // 沒被按鈕吃掉的按下：按住畫面中間＝衝刺（SoloBattle.Dash.cs）
            }
        }

        void Panel(Rect r, float alpha = 0.6f)
        {
            GUI.color = new Color(0, 0, 0, alpha);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        Vector2 setupScroll;
        float setupContentHeight;
        void DrawSetup()
        {
            float W = Screen.width, H = Screen.height;
            var safe = Screen.safeArea;
            float topY = H - safe.yMax, botY = H - safe.y;
            int fs = UiKit.BaseFont, fsS = Mathf.RoundToInt(fs * 0.8f), fsL = Mathf.RoundToInt(fs * 1.25f);
            float pad = W * 0.035f, gap = pad * 0.5f;
            // 背景：整片暗色
            UiKit.Backdrop(new Rect(0,0,W,H),Skills.Classes[myClass].color);

            // 依可用高度決定單位行高（內容約 21 行），放得下就用基準行高
            float avail = botY - topY - pad * 2;
            FixLoadout();
            var setupSkills = SetupSkills;
            int skillRows = (setupSkills.Length + 1) / 2;
            float u = fs * 1.65f; // Keep readable cards; the preparation sheet scrolls above the fixed actions.
            float y = 0f;
            float vOff=Mathf.Max(0f,SettingsMenu.BelowGear-(topY+pad));   // 捲動清單從 ⚙ 下面開始（右欄的技能卡、角色按鈕才不會被 ⚙ 蓋住）
            float viewH=Mathf.Max(fs*4,avail-u*2.8f-gap*2-vOff);
            float contentWidth=W-Mathf.Max(18f,fs*.45f);
            setupScroll=UiKit.DragScroll(new Rect(0,topY+pad+vOff,W,viewH),setupScroll,new Rect(0,0,contentWidth,Mathf.Max(viewH,setupContentHeight)));   // 手指拖曳捲動
            setupScroll=GUI.BeginScrollView(new Rect(0,topY+pad+vOff,W,viewH),setupScroll,new Rect(0,0,contentWidth,Mathf.Max(viewH,setupContentHeight)),false,true);
            W=contentWidth;
            var cls = Skills.Classes[myClass];

            UiKit.Title(new Rect(pad,y,W-pad*2,u*1.2f),NetMode ? "職業對戰：選擇技能" : "選擇技能",cls.color,fsL);
            y += u * 1.3f;

            // 目前的角色（一個主角色：初心者 10 級到職業工會轉職，之後職業固定；不能在這裡換職業）
            {
                var mp = Progress.Char(myClass);
                var classR = new Rect(pad, y, W - pad * 2, u * 1.3f);
                UiKit.Card(classR, 0.6f, cls.color, 0.8f);
                float badgeSize = classR.height * .66f;
                var classBasic = Skills.BasicOf(myClass);
                UiKit.Badge(new Rect(classR.x + gap * .5f, classR.y + classR.height * .17f, badgeSize, badgeSize), classBasic != null ? SkillIcons.Get(classBasic.id) : null, cls.color);
                string jobNote = myClass == Skills.Novice ? (mp.CanChangeJob ? "　✨ 可以轉職了！到村子的職業工會選職業" : $"　（{Skills.JobLevel} 級到職業工會轉職）") : "";
                UiKit.Text(new Rect(classR.x + badgeSize + gap, classR.y, classR.width - badgeSize - gap * 1.5f, classR.height), $"{cls.name}　Lv{mp.level}{jobNote}", fsS, myClass == Skills.Novice && mp.CanChangeJob ? new Color(1f, 0.9f, 0.4f) : Color.white, TextAnchor.MiddleLeft, true);
            }
            y += u * 1.3f + gap;
            cls = Skills.Classes[myClass];
            var descR = new Rect(pad, y, W - pad * 2, u * 1.5f);
            UiKit.Card(descR, 0.5f, cls.color, 0.35f);
            var myAdv = Progress.Char(myClass).Adv;
            float bbw = descR.width * 0.3f;
            UiKit.Text(new Rect(descR.x + gap, descR.y + gap * 0.4f, descR.width - bbw - gap * 3, descR.height - gap * 0.8f), (myAdv != null ? $"✨ 進階：{myAdv.name}（{myAdv.core}）" : cls.desc) + $"\nHP {cls.maxHp + (myAdv?.hpAdd ?? 0)}・MP {cls.maxMp + (myAdv?.mpAdd ?? 0)}", fsS, new Color(0.9f, 0.92f, 1f));
            // 普攻：點了看詳細說明（和技能卡一樣）
            var basicSk = Skills.BasicOf(myClass);
            if (basicSk != null && UiKit.Button(new Rect(descR.xMax - bbw - gap, descR.y + gap * 0.4f, bbw, descR.height - gap * 0.8f), $"🗡 普攻\n{basicSk.name}", fsS, false, basicSk.color)) infoSkill = basicSk.id;
            y += u * 1.5f + gap;

            // 技能卡片（2 欄）：圖示＋名稱／手勢→放招／數值
            UiKit.Text(new Rect(pad, y, ProfileSetup?W*.51f-pad:W-pad*2, u), BaseNeed == 0 ? "還沒學會技能：到炎之里找居民解任務學招式（普攻可以直接用）" : BaseNeed < MaxSlots ? $"選 {BaseNeed} 個技能（{myLoadout.Count}/{BaseNeed}）　學更多招就能放滿 {MaxSlots} 格" : $"選 {MaxSlots} 個技能（{myLoadout.Count}/{MaxSlots}）　{(MaxSlots == 4 ? "進階職業：4 格放任意技能" : "點技能看詳細說明")}", fsS, new Color(1f, 0.9f, 0.6f));
            if (ProfileSetup)
            {
                // 所有模式：角色養成（能力值、技能樹、裝備；和故事模式同一個角色）
                var pf = Progress.Char(myClass);
                float cbw = W * 0.4f;
                if (UiKit.Button(new Rect(W - pad - cbw, y - u * 0.15f, cbw, u * 1.1f), $"📜 角色 Lv{pf.level}" + (pf.statPoints + pf.UsableSkillPoints > 0 ? "（可加點）" : ""), fsS, pf.statPoints + pf.UsableSkillPoints > 0, new Color(0.8f, 0.55f, 1f)))
                    charOpen = true;
            }
            y += u;
            float sw = (W - pad * 2 - gap) / 2f, sh = u * 2.4f;
            for (int i = 0; i < setupSkills.Length; i++)
            {
                var sk = Skills.All[setupSkills[i]];
                bool on = myLoadout.Contains(sk.id);
                var r = new Rect(pad + (i % 2) * (sw + gap), y + (i / 2) * (sh + gap), sw, sh);
                UiKit.Card(r,on?.92f:.72f,sk.color,on?1f:.45f);
                float isz = sh * 0.82f;
                var ir = new Rect(r.x + sh * 0.09f, r.y + sh * 0.09f, isz, isz);
                GUI.color = on ? Color.white : new Color(0.55f, 0.55f, 0.55f);
                GUI.DrawTexture(ir, SkillIcons.Get(sk.id));
                GUI.color = Color.white;
                float tx = ir.xMax + sh * 0.08f, tw = r.xMax - tx - sh * 0.06f;
                string eff = sk.type == SkillType.Self ? (sk.self == SelfKind.Heal ? $"回復{sk.heal}" : sk.self == SelfKind.Cleanse ? "解異常" : sk.self == SelfKind.Armor ? $"減傷{sk.buffReduce * 100f:0}%" : sk.self == SelfKind.Prayer ? $"冷卻-{sk.buffDur:0}s" : "防禦") : sk.damage > 0 ? $"傷害{sk.damage}{(sk.multi > 1 ? $"×{sk.multi}" : "")}" : "效果";
                UiKit.Text(new Rect(tx, r.y + sh * 0.05f, tw, sh * 0.32f), (on ? "✔ " : "") + (Advanced.IsAdvSkill(sk.id) ? "✨" : "") + sk.name, fs, on ? Color.white : new Color(0.8f, 0.8f, 0.8f), TextAnchor.MiddleLeft, true);
                UiKit.Text(new Rect(tx, r.y + sh * 0.37f, tw, sh * 0.27f), $"🎤唸「{sk.name}」→ {HandGesture.ReleaseLabel(sk)}", fsS, new Color(1f, 0.85f, 0.5f));
                UiKit.Text(new Rect(tx, r.y + sh * 0.64f, tw, sh * 0.32f), $"MP{sk.cost}・{(sk.charge > 0f ? $"蓄力{sk.charge:0.#}s" : "免蓄力")}・{eff}・{sk.RangeText}", fsS, new Color(0.8f, 0.85f, 0.95f));
                // 點技能卡：打開詳細說明（在說明裡選／移除）
                if (GUI.Button(r, GUIContent.none, GUIStyle.none)) infoSkill = sk.id;
            }
            y += ((setupSkills.Length + 1) / 2) * (sh + gap);

            // 敵人（練習模式：隨機、5 職業、木頭人；故事模式：說明＋進村子；雙人：顯示對手狀態）
            if (!NetMode && entry == Entry.Story)
            {
                string info = !IntroPending
                    ? "📖 故事模式：選好職業和技能，進入村子。\n副本、每日挑戰、討伐 Boss、觀戰都在村子裡；無盡塔在大地圖上。關卡難度在出發前選。"
                    : "📖 第一次冒險：選好職業和技能後開始序章，接著由村口的教官木頭人帶你上一次教學，完成後正式進入炎之里。";
                float ih = UiKit.TextHeight(info, W - pad * 2 - gap * 2, fsS) + gap;
                UiKit.Card(new Rect(pad, y, W - pad * 2, ih + gap), 0.55f, new Color(1f, 0.8f, 0.4f), 0.5f);
                UiKit.Text(new Rect(pad + gap, y + gap * 0.5f, W - pad * 2 - gap * 2, ih), info, fsS, new Color(1f, 0.95f, 0.85f), TextAnchor.UpperLeft);
                y += ih + gap * 2;
            }
            else if (!NetMode)
            {
                UiKit.Text(new Rect(pad, y, W - pad * 2, u), "對手（電腦）", fsS, new Color(1f, 0.9f, 0.6f));
                y += u;
                float ew = (W - pad * 2 - gap * 3) / 4f;
                int nc = Skills.ClassOrder.Length, nOpt = nc + 2;
                for (int i = 0; i < nOpt; i++)
                {
                    string id = i == 0 ? "random" : i == nc + 1 ? "dummy" : Skills.ClassOrder[i - 1];
                    string nm = id == "random" ? "隨機" : id == "dummy" ? "🪵 木頭人" : Skills.Classes[id].name;
                    var c = id == "random" ? new Color(1f, 0.85f, 0.3f) : id == "dummy" ? new Color(0.75f, 0.55f, 0.3f) : Skills.Classes[id].color;
                    if (UiKit.Button(new Rect(pad + (i % 4) * (ew + gap), y + (i / 4) * (u * 1.15f + gap), ew, u * 1.15f), nm, fsS, id == enemyClass, c)) enemyClass = id;
                }
                y += ((nOpt + 3) / 4) * (u * 1.15f + gap);
                if (enemyClass != "dummy") DrawDifficultyRow(ref y, pad, gap, u, fsS, W);
            }
            else
            {
                // 雙人模式：對戰或合作打 Boss（切換時告訴對方，兩邊一起切）
                float mw = (W - pad * 2 - gap * 3) / 4f;
                string[] modeNames = { "⚔ 對戰", "🤝 合作 Boss", "♾ 無盡合作", "🏰 副本" };
                Color[] modeCols = { new Color(1f, 0.55f, 0.35f), new Color(1f, 0.35f, 0.1f), new Color(0.75f, 0.45f, 1f), new Color(0.4f, 0.85f, 0.75f) };
                for (int mi = 0; mi < 4; mi++)
                    if (UiKit.Button(new Rect(pad + mi * (mw + gap), y, mw, u * 1.15f), modeNames[mi], fsS, NetModeCode == mi, modeCols[mi]) && NetModeCode != mi)
                    {
                        coop = mi >= 1; netEndless = mi == 2; netDungeon = mi == 3; netStory = false; localReady = false;
                        NetSend?.Invoke(new Msg { t = "mode", e = mi, k = netDungeonId });
                    }
                y += u * 1.15f + gap;
                if (netDungeon && coop)
                {
                    // 選副本（每個人都可以換；換了大家一起換）
                    // 兩個一排（副本可以很多）；還沒解鎖的不能選
                    float dw = (W - pad * 2 - gap) / 2f;
                    int shown = 0;
                    foreach (var dd in Dungeons.All)
                    {
                        if (!dd.Unlocked || dd.IsChapter) continue;   // 第一大關只有單人
                        int di = shown++;
                        if (UiKit.Button(new Rect(pad + (di % 2) * (dw + gap), y + (di / 2) * (u * 1.3f + gap * 0.5f), dw, u * 1.3f), $"{dd.name}\nLv{dd.level}・{dd.minPlayers}～{dd.maxPlayers} 人", fsS, netDungeonId == dd.id, modeCols[3]) && netDungeonId != dd.id)
                        { netDungeonId = dd.id; localReady = false; NetSend?.Invoke(new Msg { t = "mode", e = 3, k = dd.id }); }
                    }
                    y += ((shown + 1) / 2) * (u * 1.3f + gap * 0.5f) + gap * 0.5f;
                    var sel = Dungeons.Get(netDungeonId);
                    if (sel != null) { UiKit.Text(new Rect(pad, y, W - pad * 2, u * 1.3f), $"{sel.desc}（{sel.SizeText}）", fsS, new Color(0.85f, 0.95f, 0.9f), TextAnchor.UpperLeft); y += u * 1.3f + gap; }
                }
                if (coop && (NetIsHost || !(netDungeon || netStory))) DrawDifficultyRow(ref y, pad, gap, u, fsS, W);   // 副本、故事合作：難度由房主決定
                string who = coop ? "隊友" : "對手";
                if (coop && netStory) DrawStoryParty(ref y, pad, gap, u, fs, fsS, W);   // 故事合作：等待隊友到齊（SoloBattle.StoryCoop.cs）
                else if (coop && netDungeon) DrawDungeonParty(ref y, pad, gap, u, fs, fsS, W);   // 副本：等待玩家到齊的隊伍畫面
                else if (PeerIds.Count <= 1)
                {
                    bool rr = PeerIds.Count == 1 && peerInfo.TryGetValue(PeerIds[0], out var p0) && p0.ready;
                    string rs = rr ? $"{who}：{(Skills.Classes.TryGetValue(peerInfo[PeerIds[0]].cls ?? "", out var rc) ? rc.name : "?")}（已準備）" : PeerIds.Count == 0 ? "等待其他人加入…" : $"{who}：還沒準備好";
                    UiKit.Text(new Rect(pad, y, W - pad * 2, u * 1.2f), rs, fs, rr ? new Color(0.5f, 1f, 0.6f) : new Color(1f, 0.8f, 0.5f));
                    y += u * 1.3f;
                }
                else
                {
                    // 多人：房間裡每個人的準備狀態
                    UiKit.Text(new Rect(pad, y, W - pad * 2, u), $"👥 房間 {PeerIds.Count + 1} 人" + (coop ? "（敵人血量依人數增加）" : "（⚠ 對戰只能兩人，請選合作）"), fsS, coop ? new Color(0.85f, 0.9f, 1f) : new Color(1f, 0.6f, 0.4f));
                    y += u;
                    foreach (var pid in PeerIds)
                    {
                        bool rr = peerInfo.TryGetValue(pid, out var pi) && pi.ready;
                        string cn = pi != null && Skills.Classes.TryGetValue(pi.cls ?? "", out var rc2) ? rc2.name : "";
                        UiKit.Text(new Rect(pad, y, W - pad * 2, u * 0.95f), $"{PeerName(pid)}：" + (rr ? $"{cn}（已準備）" : "還沒準備好"), fsS, rr ? new Color(0.5f, 1f, 0.6f) : new Color(1f, 0.8f, 0.5f));
                        y += u * 0.95f;
                    }
                    y += u * 0.2f;
                }
            }

            // 語音
            float vx = pad, vw = W - pad * 2;
            if (UseSpeech) UiKit.Text(new Rect(vx, y, vw, u * 1.15f), "🎤 每次放技能前都要先唸出技能名稱（不用錄音）", fsS, new Color(0.85f, 0.9f, 1f));
            else
            {
                float rw = (vw - gap * (myLoadout.Count - 1)) / Mathf.Max(1, myLoadout.Count);
                for (int i = 0; i < myLoadout.Count; i++)
                {
                    var sk = Skills.All[myLoadout[i]];
                    bool rec = recordingSkill == sk.id;
                    if (UiKit.Button(new Rect(vx + i * (rw + gap), y, rw, u * 1.15f), rec ? "● 錄音中" : $"錄{sk.name} {voice.Count(sk.id)}/2", fsS, rec || voice.Ready(sk.id), rec ? Color.red : sk.color, voiceOn))
                    {
                        if (rec) recordingSkill = null;
                        else { recordingSkill = sk.id; if (voice.Count(sk.id) >= 2) voice.ClearSkill(sk.id); Say($"🎤 唸出「{sk.name}」的咒語（自己決定怎麼唸）", 3f); }
                    }
                }
            }
            y += u * 1.15f + gap;
            if (recordingSkill != null && mic.Running)
            {
                float lv = Mathf.Clamp01(mic.Spotter.Level / Mathf.Max(0.001f, mic.Spotter.StartThreshold * 3f));
                UiKit.Bar(new Rect(pad, y, W - pad * 2, u * 0.4f), lv, mic.Spotter.InSpeech ? new Color(0.3f, 1f, 0.4f) : Color.gray, "", fsS);
                y += u * 0.5f;
            }
            if (Time.time < messageUntil) UiKit.Text(new Rect(pad, y, W - pad * 2, u), message, fsS, new Color(1f, 0.95f, 0.6f), TextAnchor.MiddleCenter);

            setupContentHeight=Mathf.Max(viewH,y+u+gap);
            GUI.EndScrollView();
            W=Screen.width;
            // 下方固定：開始／準備、其他按鈕
            float by = botY - pad - u * 1.2f;
            float hw = (W - pad * 2 - gap) / 2f;
            if (!NetMode && UiKit.Button(new Rect(pad, by, hw, u * 1.2f), "重新放置場地", fsS)) RequestRedraw?.Invoke();   // （首頁的「換模式」）
            if (UiKit.Button(new Rect(NetMode ? pad : pad + hw + gap, by, NetMode ? W - pad * 2 : hw, u * 1.2f), NetMode ? "返回" : "換模式", fsS))
            { if (NetMode) Hide(); else RequestChangeMode?.Invoke(); }
            by -= u * 1.6f + gap;
            bool voiceOk = UseSpeech || VoiceReady;   // 沒有語音辨識時，要先把 3 個技能的咒語錄好
            string startText = !voiceOk ? "🎤 先錄好 3 個技能的咒語" : NetMode ? (localReady ? "等待對方準備…" : netEndless && coop ? "♾ 準備好了（無盡合作）" : coop ? "🤝 準備好了（合作打 Boss）" : "⚔ 準備好了") : (enemyClass == "dummy" ? "🪵 開始練習" : enemyClass == "boss" ? "🔥 挑戰 Boss" : enemyClass == "endless" ? "♾ 開始無盡模式" : enemyClass == "story" ? (!IntroPending ? "🏘 進入村子" : "📖 開始序章") : enemyClass == "daily" ? $"📅 開始{DailyChallenge.Names[Mathf.Clamp(dailyPick, 0, DailyChallenge.KindCount - 1)]}" : enemyClass == "tutorial" ? "🎓 開始教學" : enemyClass == "dungeon" ? "🏰 打開副本清單" : "⚔ 開始戰鬥");
            bool dungeonParty = NetMode && coop && netDungeon, storyParty = NetMode && coop && netStory;
            if (dungeonParty)
            {
                int n = PeerIds.Count + 1;
                startText = !voiceOk ? startText : NetIsHost ? (PartyReady ? (PeerIds.Count == 0 ? "🏰 一個人開始副本" : $"🏰 開始副本（{n} 人）") : $"等待隊友準備…（{ReadyCount()}/{PeerIds.Count}）")
                    : localReady ? "✔ 已準備，等待房主開始…" : "✔ 準備好了";
            }
            if (storyParty)
            {
                int n = PeerIds.Count + 1;
                startText = !voiceOk ? startText : NetIsHost ? (StoryPartyReady ? (PeerIds.Count == 0 ? "📖 一個人開始" : $"📖 開始（{n} 人）") : $"等待隊友準備…（{ReadyCount()}/{PeerIds.Count}）")
                    : localReady ? "✔ 已準備，等待房主開始…" : "✔ 準備好了";
            }
            bool startOk = LoadoutReady && voiceOk && (!dungeonParty || (NetIsHost ? PartyReady : !localReady)) && (!storyParty || (NetIsHost ? StoryPartyReady : !localReady));
            if (UiKit.Button(new Rect(pad, by, W - pad * 2, u * 1.6f), startText, fsL, true, cls.color, startOk))
            {
                if (NetMode && coop && netStory && NetIsHost) HostStartStory();   // 故事合作：房主按開始
                else if (NetMode && coop && netDungeon && NetIsHost) HostStartDungeon();   // 副本：房主按開始
                else if (NetMode) SendReady();
                else if (enemyClass == "story" || enemyClass == "tutorial" || enemyClass == "dungeon") StartBattle();   // 打開地圖／清單、教學：不用整備
                else OpenPrep(startText.Replace("⚔ ", "").Replace("🔥 ", "").Replace("♾ ", "").Replace("🪵 ", ""), EndlessSetup, enemyClass == "endless" ? null : "這個模式不能使用道具（故事、副本、無盡模式才能用）", StartBattle);
            }
        }

        readonly UiKit.ResourceTrail hudHealthTrail = new UiKit.ResourceTrail();
        readonly UiKit.ResourceTrail hudManaTrail = new UiKit.ResourceTrail();

        void DrawHud()
        {
            float W = Screen.width, H = Screen.height, pad = W * 0.03f, gap = pad * 0.5f;
            int fs = UiKit.BaseFont, fsS = Mathf.RoundToInt(fs * 0.8f), fsL = Mathf.RoundToInt(fs * 1.25f);
            float lh = fs * 1.6f;
            float top = H - Screen.safeArea.yMax + pad * 0.5f, botY = H - Screen.safeArea.y;
            var me = Me; var en = En; float now = battle.now;
            float pillW = W - pad * 2;
            string chargeTip = null; Color chargeTipColor = Color.white;

            // 被打中：整個畫面閃紅
            if (hitFlash > 0.01f) { GUI.color = new Color(1f, 0f, 0.05f, hitFlash * 0.45f); GUI.DrawTexture(new Rect(0, 0, W, H), Texture2D.whiteTexture); GUI.color = Color.white; }
            DrawDashHud(W, H);
            Diag.Mark = "戰鬥:地圖畫面";
            DrawExploreHud(W, H);
            Diag.Mark = "戰鬥:畫面後段";   // 故事探索：目標、任務、小地圖、對話框      // 衝刺中：畫面兩側的速度線
            DrawTravelFade(W, H);   // 副本走通道：走進黑霧／到站亮起
            DrawDarkVignette(W, H); DrawQuietMeter(W, H);   // 黑暗探索的視野、噤聲潛行的音量計（SoloBattle.MapModes.cs）
            DrawRoomEventHud(W, H);   // 副本特殊地點：任務說明、黑暗、道具血條
            DrawDangerHud(W, H);
            DrawActionCue(W, H);   // 鏡像試煉的動作卡、路上身體障礙的「跳／蹲／閃」提示（SoloBattle.ActionCue.cs）
            DrawChestPopup(W, H);   // 寶箱：拿到什麼（SoloBattle.ChestArt.cs）
            DrawStageMapHud(W, H);   // 故事小關的地圖：找到幾顆星星（SoloBattle.StageMaps.cs）
            DrawChapterHud(W, H);   // 第一大關：脫出點（存檔回村）、岩漿與落石的提示（SoloBattle.Chapter.cs）   // 站在敵人蓄力中的攻擊範圍裡：畫面邊緣發紅光（SoloBattle.DangerHud.cs）
            DrawGamble(W, H);   // 鬥場賭局：選詛咒卡
            DrawArenaHud(W, H);       // 故事：隊長的旗子、增援方向（SoloBattle.ArenaProps.cs）
            DrawStageModsHud(W, H);   // 故事關卡：天候色調、天候與小目標
            DrawComboHud(W, H);       // 故事：連殺（SoloBattle.StageRating.cs）

            // 致盲：畫面蓋上煙霧
            if (me.blindUntil > now) { GUI.color = new Color(0.55f, 0.55f, 0.6f, 0.92f); GUI.DrawTexture(new Rect(0, 0, W, H), Texture2D.whiteTexture); GUI.color = Color.white; UiKit.Pill(H * 0.32f, $"煙霧中… {me.blindUntil - now:F1}s", fsL, Color.white, pillW); }
            // 敵人法術逼近：邊框閃紅
            if (incomingFlash > 0.01f)
            {
                GUI.color = new Color(1f, 0.15f, 0.2f, incomingFlash * 0.8f);
                float t = W * 0.025f;
                GUI.DrawTexture(new Rect(0, 0, W, t), Texture2D.whiteTexture); GUI.DrawTexture(new Rect(0, H - t, W, t), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(0, 0, t, H), Texture2D.whiteTexture); GUI.DrawTexture(new Rect(W - t, 0, t, H), Texture2D.whiteTexture);
                GUI.color = Color.white;
            }

            // 上方：以前的敵人資訊卡（第幾波、敵人名稱與血量、狀態）整欄拿掉（使用者要求：畫面乾淨）；
            // topR 留著給每日挑戰、轉職試煉、教學的提示卡當位置。敵人血量看頭上的血條；敵人詠唱時才浮出一行提醒
            var topR = new Rect(pad, top, SettingsMenu.RightEdge(top, top + lh * 2.9f, W - pad) - pad, lh * 2.9f);   // 右上角讓給 ⚙
            if (en.Alive && en.charging != null && phase == Phase.Fighting && !dummyMode)
                UiKit.Pill(top + lh * 0.5f, $"⚠ {en.name} 詠唱 {en.charging.name}（{Mathf.FloorToInt(battle.ChargeProgress(en) * 100)}%）", fsS, new Color(1f, 0.75f, 0.4f), pillW);
            if (daily != null) DrawDailyHud(topR, W, H, lh, fs, fsS, fsL, pillW);   // 每日挑戰：計時、分數、獎牌（蓋在敵人卡片上）
            if (classTrial != null) DrawClassTrialHud(topR, W, H, lh, fs, fsS, fsL, pillW);   // 轉職的專業試煉：計時、進度、咒文
            if (tutorial && phase == Phase.Fighting) DrawTutorialHud(topR, W, H, lh, fs, fsS, fsL, pillW);   // 教學關：第幾步、要做什麼
            DrawBattleTutHud(topR, W, H, lh, fs, fsS, pillW);   // 1-1／1-2 的戰鬥教學
            DrawPotionLesson(W, H, fs, fsS, fsL);   // 1-2：喝藥水教學
            DrawScrollAsk(W, H, fs, fsS);           // 回城捲軸：暫停＋確認
            DrawLootRoll(W, H, fs, fsS);            // 故事合作：擲骰（史詩以上、精魄）
            if (phase == Phase.Fighting) DrawPalmCharge(fs);   // 初心者普攻：手掌集氣指示（SoloBattle.SwipeTrail.cs）
            // 合作：右上角的隊伍（頭像、名字、血量、每秒傷害、每秒治療；SoloBattle.StoryCoop.cs）
            float partyH = coop && battle.allies.Count > 0 ? DrawPartyFrame(top + gap * 0.5f, W, lh, fsS, en) : 0f;   // 頂部欄拿掉了：隊伍框往上移
            // 我身上的持續狀態：技能圖示＋倒數（正面綠框、負面紅框；SoloBattle.StatusIcons.cs）
            DrawStatusIcons(Me, now, W - W * 0.02f, top + lh * 1.6f + gap * 0.5f + (partyH > 0f ? partyH + gap * 0.3f : 0f), fs);

            // 小 Boss（第 3 波單獨登場的特殊敵人）：頭上的名字與血條
            foreach (var mb in battle.minions)
            {
                if (!mb.Alive || !mb.miniBoss) continue;
                var ms = cam.WorldToScreenPoint(WorldFrame.FromWorld(mb.head + Vector3.up * 0.5f));
                if (ms.z <= 0) continue;
                var mr = new Rect(ms.x - W * 0.14f, H - ms.y, W * 0.28f, lh * 0.4f);
                UiKit.Bar(mr, mb.hp / mb.maxHp, new Color(1f, 0.55f, 0.2f), $"{Mathf.CeilToInt(mb.hp)}", fsS);
                UiKit.Text(new Rect(mr.x, mr.y - lh * 0.5f, mr.width, lh * 0.5f), "👹 " + mb.name, fsS, new Color(1f, 0.8f, 0.4f), TextAnchor.MiddleCenter, true);
            }
            // 敵人頭上的血條
            var hs = cam.WorldToScreenPoint(WorldFrame.FromWorld(en.head + Vector3.up * 0.3f));
            if (hs.z > 0 && en.Alive)
            {
                var r = new Rect(hs.x - W * 0.12f, H - hs.y, W * 0.24f, lh * 0.35f);
                UiKit.Bar(r, en.hp / en.maxHp, new Color(1f, 0.25f, 0.35f), "", fsS);
                // 敵我距離：蓄力中的技能射程到得了就綠色，太遠就紅色（太遠也能放，只是飛不到）
                float dist = battle.Distance;
                string rangeNote = ""; Color dc = Color.white;
                if (me.charging != null && me.charging.type == SkillType.Projectile)
                {
                    bool far = battle.RangeState(me, me.charging) > 0;
                    dc = far ? new Color(1f, 0.4f, 0.4f) : new Color(0.4f, 1f, 0.5f);
                    rangeNote = far ? "　超出射程" : "　射程內";
                }
                UiKit.Text(new Rect(r.x - W * 0.12f, r.yMax + 2, r.width + W * 0.24f, lh), $"{dist:F1} m{rangeNote}", fs, dc, TextAnchor.UpperCenter, true);
                if (en.charging != null) UiKit.Text(new Rect(r.x - W * 0.12f, r.y - lh, r.width + W * 0.24f, lh * 0.95f), $"⚠ {en.charging.name}", fs, new Color(1f, 0.75f, 0.4f), TextAnchor.LowerCenter, true);
            }

            // 所有敵人（Boss、電腦對手、小怪）：在畫面中 → 頭上標距離（最近的寫「最近」、正在出手的紅色 ⚠）；不在畫面中 → 畫面邊緣的箭頭
            if (phase == Phase.Fighting && !dummyMode && daily == null && classTrial == null) DrawEnemyMarkers(W, H, lh, fsS);
            if(phase==Phase.Fighting)DrawAllyLabels(cam,W,H,fsS);

            // 小怪頭上的小血條
            if (battle.minions.Count > 0)
                foreach (var mn in battle.minions)
                {
                    if (!mn.Alive || mn.hidden) continue;   // 埋著的食人花：只有地上一圈葉子，不畫血條
                    var ms = cam.WorldToScreenPoint(WorldFrame.FromWorld(mn.Feet + Vector3.up * (MinionRig.Height + 0.2f)));
                    if (ms.z <= 0) continue;
                    UiKit.Bar(new Rect(ms.x - W * 0.06f, H - ms.y, W * 0.12f, lh * 0.22f), mn.hp / mn.maxHp, mn.windupUntil > 0f ? new Color(1f, 0.2f, 0.1f) : new Color(1f, 0.55f, 0.2f), "", fsS);
                }

            // 飄字
            foreach (var f in floaters)
            {
                float age = Time.time - f.born;
                if (age > 1.2f) continue;
                Vector2 p;
                if (f.screen) p = new Vector2(W / 2, H * 0.45f - age * 60f);
                else
                {
                    var sp = cam.WorldToScreenPoint(WorldFrame.FromWorld(f.posMap));
                    if (sp.z <= 0) continue;
                    p = new Vector2(sp.x, H - sp.y - age * 60f);
                }
                float supplyOffset=0;
                if(f.iconId!=null&&SkillIcons.IsSupply(f.iconId)){var gc=GUI.color;GUI.color=new Color(1,1,1,1-age/1.2f);SupplyArt.Draw(new Rect(p.x-W*.3f,p.y-lh,lh,lh),f.iconId);GUI.color=gc;supplyOffset=lh*1.1f;}
                if(supplyOffset==0 && UiKit.RewardIcon(new Rect(p.x-W*.3f,p.y-lh,lh,lh),f.iconId,f.text,new Color(f.color.r,f.color.g,f.color.b,1-age/1.2f)))supplyOffset=lh*1.1f;
                UiKit.Text(new Rect(p.x - W * 0.3f+supplyOffset, p.y - lh, W * 0.6f-supplyOffset, lh * 1.5f), f.text, fsL, new Color(f.color.r, f.color.g, f.color.b, 1f - age / 1.2f), TextAnchor.MiddleCenter, true);
            }
            floaters.RemoveAll(f => Time.time - f.born > 1.2f);

            // 副本的劇情字幕卡：放在上方資訊的正下方（以前固定在 17% 高度，會蓋住角色按鈕和藥水列）；
            // 先畫，後面的閃避／伏擊警告才會疊在它上面
            float alliesH = coop && battle.allies.Count > 0 ? PartyFrameH(lh) + gap * 0.2f : 0f;
            hudStackBottom = endless ? top + lh * 2.9f + gap + alliesH + lh * 4.4f + gap * 0.3f : topR.yMax + alliesH + gap;
            if (phase == Phase.Fighting && (dungeon != null || StoryCoop)) DrawDungeonTicker(W, hudStackBottom, pad, fs, fsS);

            // 蓄力狀態
            if (me.charging != null)
            {
                float prog = battle.ChargeProgress(me);
                bool bow = HandGesture.ReleaseOf(me.charging) == HandGesture.Style.Bow && Hand != null;   // 獵人：拉滿弓就是蓄力完成
                string st = bow ? (Hand.BowDrawn ? "🏹 拉滿！手回畫面張開放箭" : Hand.BowStage == 1 ? "✊ 握著拳拉出畫面外（拉弓）" : "畫面中握拳（捏弦）") :
                    me.charging.releaseNear && prog < 1f && Battle.StealthAmbush(me) ? $"{(me.seenByFoe && !battle.StealthFar(me) ? "👁 被看見（暫停；離敵人 2.5m 以上也會累計）" : me.seenByFoe ? "🫥 離敵人夠遠" : "🫥 躲開視線中")}　累計 {Mathf.Min(me.hiddenTime, Battle.StealthTime):0.0}／{Battle.StealthTime:0} 秒" :
                    me.charging.releaseNear && prog < 1f ? $"蓄力 {Mathf.FloorToInt(prog * 100)}%　" +
                        (!me.palmVisible ? "✋ 手掌伸到鏡頭前才會蓄力" : "蓄滿自動伏擊（敵人在身邊就直接出手）") :
                    prog < 1f && me.charging.stillRadius > 0f ? $"蓄力 {Mathf.FloorToInt(prog * 100)}%　站著別動！（離原地 {Battle.FlatDistance(me.Feet, me.chargeFrom):0.0}／{me.charging.stillRadius:0.0}m）" :
                    HandGesture.ReleaseOf(me.charging) == HandGesture.Style.Chant ?
                        (prog < 1f ? $"蓄力 {Mathf.FloorToInt(prog * 100)}%　" : "") +
                        (ChantDone ? "✨ 咒語完成！手在畫面比 5（五指張開）放招" + (Hand != null && Hand.HandVisible ? $"（目前：{(Hand.CurrentNumber > 0 ? Hand.CurrentNumber.ToString() : "—")}）" : "")
                                   : $"唸咒語「{me.charging.chant}」") :
                    prog < 1f ? $"蓄力 {Mathf.FloorToInt(prog * 100)}%（蓄滿後{HandGesture.ReleaseLabel(me.charging)}）" :
                    me.charging.releaseNear ? "進入伏擊…" :
                    HandGesture.ReleaseHint(me.charging) + (HandGesture.ReleaseOf(me.charging) == HandGesture.Style.Number && Hand != null && Hand.HandVisible ? $"（目前：{(Hand.CurrentNumber > 0 ? Hand.CurrentNumber.ToString() : "—")}）" : "");
                if (bow && me.charging.stillRadius > 0f)
                {
                    float mv = Battle.FlatDistance(me.Feet, me.chargeFrom);
                    if (mv > me.charging.stillRadius * 0.4f) st += $"　⚠ 站著別動！（{mv:0.0}／{me.charging.stillRadius:0.0}m）";
                }
                float ocf = battle.OverchargeFrac(me);
                if (ocf > 0f) st += $"　⚡蓄力 {100f + 100f * ocf:0}%（傷害 +{Battle.OverchargeDamage * 100f * ocf:0}%）";
                else if (me.overcharge && prog >= 1f) st += "　（繼續拉著可以蓄到 200%）";
                chargeTip = $"{me.charging.name}　{st}"; chargeTipColor = prog < 1f ? Color.white : me.charging.color;   // 最後才畫（不被準星、鎖定框蓋住）
            }
            // 伏擊狀態：我在伏擊 → 提示靠近；敵人在伏擊 → 警告保持距離
            if (me.armed != null)
            {
                float leftT = Mathf.Max(0f, me.armedUntil - now), need = Battle.AmbushReach;
                var nf = battle.NearestFoe(me, out var nfDist);
                UiKit.Pill(H * 0.31f, $"🗡 {me.armed.name}伏擊中：靠近敵人 {need:0.#}m 內自動出手（" + (nf != null ? $"最近 {nfDist:F1}m・" : "") + $"剩 {leftT:F1} 秒・被打到會取消）", fs, me.armed.color, pillW);
            }
            bool pvp = NetMode && !coop;   // 真人對戰：不提示怎麼躲
            if (en.armed != null && en.Alive && !pvp)
                UiKit.Pill(H * 0.37f, $"⚠ 敵人伏擊中！保持距離（> {en.armed.rangeMax:0.#}m）", fs, new Color(1f, 0.4f, 0.45f), pillW);
            // 閃避提示：敵人攻擊蓄力過半時告訴你怎麼躲
            if (!pvp && en.charging != null && en.Alive && en.charging.type == SkillType.Projectile && battle.ChargeProgress(en) >= 0.5f)
            {
                var ecs = en.charging;
                string tip = ecs.id == "b_leap" ? $"⚠ {ecs.name}：Boss 要跳過來了，離開落點紅圈！" : ecs.atTarget ? $"⚠ {ecs.name}：離開腳下的紅圈！" : ecs.lob ? $"⚠ {ecs.name}：看落點紅圈閃開！" : ecs.areaRadius > 0f ? $"⚠ {ecs.name}：走出 Boss 周圍的紅圈！" : ecs.fromAbove ? $"⚠ {ecs.name}：落下時離開紅圈！" : ecs.duckable ? $"⚠ {ecs.name}：↓ 蹲下躲！" : $"⚠ {ecs.name}：快速側跨閃開！";
                if (coop && en.target != null && en.target != me) tip = $"⚠ Boss 準備對隊友使出 {ecs.name}";
                UiKit.Pill(H * 0.43f, tip, fs, ecs.duckable ? new Color(1f, 0.7f, 0.3f) : new Color(1f, 0.45f, 0.45f), pillW);
            }
            // 增益狀態：精神集中、刺殺準備
            {
                string buffs = "";
                if (me.focusUntil > now) buffs += $"🎯 精神集中 冷卻減半 {me.focusUntil - now:0}s　";
                if (me.prepUntil > now) buffs += $"🗡 刺殺準備 傷害 +{me.prepBonus * 100:0}% {me.prepUntil - now:0.0}s（被打到就取消）";
                if (buffs.Length > 0) UiKit.Pill(H * 0.145f, buffs.Trim(), fsS, new Color(1f, 0.85f, 0.4f), pillW);
            }
            if (me.crouching) UiKit.Pill(H * 0.19f, "↓ 蹲下中", fsS, new Color(0.6f, 0.9f, 1f), pillW);
            DrawArenaHints(H, fs, fsS, pillW);
            foreach (var mn in battle.minions)
                if (mn.Alive && mn.minionKind == 5 && mn.windupUntil > 0f && (mn.target == null || mn.target == me))
                { UiKit.Pill(H * 0.49f, "⚠ 狙擊手瞄準你了！準備側跨", fs, new Color(1f, 0.35f, 0.75f), pillW); break; }
            if (en.charging != null && en.charging.self == SelfKind.Summon && en.Alive) UiKit.Pill(H * 0.43f, "⚠ Boss 準備召喚小怪！", fs, new Color(1f, 0.55f, 0.2f), pillW);
            int nMin = 0; foreach (var mn in battle.minions) if (mn.Alive) nMin++;
            if (nMin > 0) UiKit.Pill(top + lh * 3.6f + (coop ? lh : 0f) + (endless ? lh * 2.0f : 0f), $"👹 小怪 ×{nMin}", fsS, new Color(1f, 0.6f, 0.3f), W * 0.4f);

            // 準星（畫面中央）＋蓄力進度：所有技能都朝這裡放；外圈刻度＝蓄力進度，蓄滿閃爍（畫法在 ChargeReticle.cs）
            ChargeReticle.Draw(new Vector2(W / 2f, H * AimYFrac), W * 0.04f, me.charging != null, me.charging != null ? battle.ChargeProgress(me) : 0f,
                me.charging != null ? me.charging.color : Color.white, battle.OverchargeFrac(me));
            DrawRuneGuide(W, H);
            Hand?.DrawGUI(small, me.charging != null ? me.charging.color : Color.white);
            if (Time.time < heardUntil) UiKit.Pill(H * 0.24f, heard, fsL, new Color(1f, 0.95f, 0.6f), pillW);
            else if (voiceOn && VoiceReady && mic.Running && mic.Spotter.InSpeech) UiKit.Pill(H * 0.25f, "🎤 …", fs, Color.white, pillW);

            // 鎖定框／敵人方向提示
            if (phase == Phase.Fighting && en.Alive && !frozen && !NoEnemy)
            {
                if (enemyOnScreen)
                {
                    float t = Mathf.Max(3f, W * 0.006f);
                    // 方框顏色：一般綠色；對手開了格擋／護盾／反擊／守護時變藍色並標示
                    bool enGuard = en.blockUntil > now || en.shieldUntil > now || en.counterUntil > now || en.armorUntil > now;
                    var frameC = enGuard ? new Color(0.4f, 0.7f, 1f, 0.95f) : new Color(0.3f, 1f, 0.4f, 0.9f);
                    GUI.color = frameC;
                    var r = enemyRect;
                    // 只畫四個角，比較不擋畫面
                    float cl = Mathf.Min(r.width, r.height) * 0.28f;
                    GUI.DrawTexture(new Rect(r.xMin, r.yMin, cl, t), Texture2D.whiteTexture); GUI.DrawTexture(new Rect(r.xMin, r.yMin, t, cl), Texture2D.whiteTexture);
                    GUI.DrawTexture(new Rect(r.xMax - cl, r.yMin, cl, t), Texture2D.whiteTexture); GUI.DrawTexture(new Rect(r.xMax - t, r.yMin, t, cl), Texture2D.whiteTexture);
                    GUI.DrawTexture(new Rect(r.xMin, r.yMax - t, cl, t), Texture2D.whiteTexture); GUI.DrawTexture(new Rect(r.xMin, r.yMax - cl, t, cl), Texture2D.whiteTexture);
                    GUI.DrawTexture(new Rect(r.xMax - cl, r.yMax - t, cl, t), Texture2D.whiteTexture); GUI.DrawTexture(new Rect(r.xMax - t, r.yMax - cl, t, cl), Texture2D.whiteTexture);
                    GUI.color = Color.white;
                    string guardTxt = en.counterUntil > now ? "　反擊中" : en.shieldUntil > now ? "　護盾" : en.blockUntil > now ? "　格擋中" : en.armorUntil > now ? "　守護" : "";
                    UiKit.Text(new Rect(r.x, r.yMax + 2, Mathf.Max(r.width, W * 0.45f), lh * 0.8f), "🎯 鎖定" + guardTxt, fsS, frameC, TextAnchor.UpperLeft, true);
                }
                else if (!bossMode)   // Boss／無盡模式改用「最近的敵人」方位標示
                    UiKit.Pill(H * 0.58f, (enemyScreenSide < 0 ? "◀ 敵人在左邊" : "敵人在右邊 ▶") + "（沒鎖定也能放，朝準星飛）", fs, new Color(1f, 0.45f, 0.45f), pillW);
            }

            // 無盡／故事：遠距離小怪正在瞄準我 → 頭上閃 ⚠（畫面外就在畫面邊緣畫箭頭）＋上方提示
            if (endless && battle != null && cam != null)
            {
                Fighter aimer = null; float aimerLeft = 99f; int aimers = 0;
                foreach (var m in battle.minions)
                {
                    if (!m.Alive || m.windupUntil <= 0f || !Battle.IsRangedMinion(m.minionKind) || m.assassin || m.healer || m.summoner) continue;   // 刺客（原本是遠程怪的骨架）用近身突襲，有自己的「背後！」提示
                    if (m.target != null && m.target != me) continue;   // 合作：瞄準隊友的不提示
                    aimers++;
                    float left = Mathf.Max(0f, m.windupUntil - now);
                    if (left < aimerLeft) { aimerLeft = left; aimer = m; }
                    var wp = WorldFrame.FromWorld(m.head + Vector3.up * 0.3f);
                    var v = cam.WorldToViewportPoint(wp);
                    float blink = 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(Time.time * 10f));
                    var warnC = new Color(1f, 0.25f, 0.2f, blink);
                    float sz = fs * 2.2f;
                    if (v.z > 0.1f && v.x > 0.03f && v.x < 0.97f && v.y > 0.03f && v.y < 0.97f)
                        UiKit.Text(new Rect(v.x * W - sz, (1f - v.y) * H - sz * 1.1f, sz * 2f, sz), "⚠", Mathf.RoundToInt(fs * 1.8f), warnC, TextAnchor.MiddleCenter, true);
                    else
                    {
                        // 畫面外：沿著敵人方向貼在畫面邊緣
                        var rel = cam.transform.InverseTransformPoint(wp);
                        var d2 = new Vector2(rel.x, rel.y); if (d2.sqrMagnitude < 1e-6f) d2 = Vector2.right;
                        d2.Normalize();
                        float k = Mathf.Min((W * 0.5f - sz) / Mathf.Max(1e-3f, Mathf.Abs(d2.x)), (H * 0.5f - sz * 2f) / Mathf.Max(1e-3f, Mathf.Abs(d2.y)));
                        var c2 = new Vector2(W * 0.5f + d2.x * k, H * 0.5f - d2.y * k);
                        string arrow = Mathf.Abs(d2.x) > Mathf.Abs(d2.y) ? (d2.x < 0 ? "◀⚠" : "⚠▶") : (d2.y > 0 ? "▲⚠" : "▼⚠");
                        UiKit.Text(new Rect(c2.x - sz, c2.y - sz * 0.5f, sz * 2f, sz), arrow, Mathf.RoundToInt(fs * 1.5f), warnC, TextAnchor.MiddleCenter, true);
                    }
                }
                if (aimer != null)
                {
                    float side = Vector3.Dot(WorldFrame.FromWorld(aimer.Feet) - cam.transform.position, cam.transform.right);
                    string nm = Battle.MinionNames[Mathf.Clamp(aimer.minionKind, 0, Battle.MinionNames.Length - 1)];
                    UiKit.Pill(H * 0.25f, $"⚠ {nm}正在瞄準你（{(side < 0 ? "左邊" : "右邊")}・{Battle.FlatDistance(aimer.Feet, me.Feet):0}m）" + (aimers > 1 ? $"　共 {aimers} 隻" : "") + "　準備閃避！", fs, new Color(1f, 0.3f, 0.25f), pillW, 0.7f);
                }
            }

            // 下方：我的狀態與技能（由下往上排）
            int ncol = Mathf.Max(3, me.loadout.Count);
            float sw = (W - pad * 2 - gap * (ncol - 1)) / ncol;
            float isz = Mathf.Min(sw * 0.42f, lh * 1.7f);   // 使用者要求：下方欄壓縮，避免蓋住畫面
            float rowH = lh * 0.62f;
            float tileH = gap * 0.6f + isz + rowH * 3 + gap * 0.4f;
            float sy = botY - pad * 0.5f - tileH;
            string myStatus = StatusText(me, now);
            float statH = string.IsNullOrEmpty(myStatus) ? 0f : lh * 0.7f;   // 沒有狀態就不佔一行
            float statY = sy - gap * 0.4f - statH;
            float mpY = statY - lh * 0.6f, hpY = mpY - lh * 0.68f;
            float hintY = hpY - gap * 0.4f - lh * 1.0f;
            bool hasHeard = UseSpeech && voiceOn && !string.IsNullOrEmpty(speech.LastHeard);
            float panelY = hintY - (hasHeard ? lh * 0.8f : 0f) - gap;
            UiKit.Card(new Rect(gap * 0.5f, panelY, W - gap, botY - panelY + H), 0.55f);

            bool voiceActive = voiceOn && (UseSpeech || VoiceReady);
            string voiceHint = !voiceOn || voiceActive ? "" : "（語音：咒語還沒錄完，到選技能畫面錄）";
            float micW = W * 0.24f;
            UiKit.Text(new Rect(pad, hintY, W - pad * 2 - micW - gap, lh * 1.0f),
                (UseSpeech ? "🎤 先唸技能名稱＝詠唱" : "🎤 先唸咒語＝詠唱") + "，蓄滿後做該技能的放招動作" + voiceHint, fsS, new Color(1f, 0.92f, 0.65f));
            if (hasHeard) UiKit.Text(new Rect(pad, hintY - lh * 0.8f, W - pad * 2, lh * 0.8f), $"聽到：{speech.LastHeard}", fsS, new Color(0.8f, 0.9f, 1f));
            float mx = W - pad - micW;
            if (UseSpeech && voiceOn)
                UiKit.Text(new Rect(mx, hintY, micW, lh * 0.75f), speech.Running ? "🎤 聆聽中" : "🎤 " + speech.Status, fsS, speech.Running ? new Color(0.5f, 1f, 0.6f) : new Color(0.8f, 0.8f, 0.8f), TextAnchor.MiddleRight);
            // 麥克風音量：說話中變綠色
            if (mic.Running)
            {
                float lv = Mathf.Clamp01(mic.Spotter.Level / Mathf.Max(0.001f, mic.Spotter.StartThreshold * 3f));
                UiKit.Bar(new Rect(mx, hintY + lh * 0.72f, micW, lh * 0.22f), lv, mic.Spotter.InSpeech ? new Color(0.3f, 1f, 0.4f) : Color.gray, "", fsS);
            }
            hudHealthTrail.Draw(new Rect(pad, hpY, W - pad * 2, lh * 0.6f), me.hp / me.maxHp, UiKit.Theme.Health, $"HP {Mathf.CeilToInt(me.hp)} / {Mathf.CeilToInt(me.maxHp)}", fsS);
            hudManaTrail.Draw(new Rect(pad, mpY, W - pad * 2, lh * 0.52f), me.mp / me.maxMp, UiKit.Theme.Mana, $"MP {Mathf.FloorToInt(me.mp)} / {Mathf.FloorToInt(me.maxMp)}", fsS);
            // 普攻小卡拿掉（使用者要求）；狀態文字佔整行
            if (statH > 0f) UiKit.Text(new Rect(pad, statY, W - pad * 2, statH), myStatus, fsS, new Color(0.75f, 0.9f, 1f));

            for (int i = 0; i < me.loadout.Count; i++)
            {
                var s = me.loadout[i];
                var r = new Rect(pad + i * (sw + gap), sy, sw, tileH);
                float cd = me.cooldownUntil.TryGetValue(s.id, out var u) ? Mathf.Max(0, u - now) : 0;
                bool charging = me.charging == s;
                bool usable = me.mp >= s.cost && cd <= 0;
                // 技能卡（點了看詳細說明）：上面圖示、下面名稱／手勢→放招／MP 或冷卻；手正比著這個手勢時亮起來
                UiKit.SkillCard(r, s.color, usable, charging);
                if (charging || (me.armed == s && phase == Phase.Fighting)) DrawCastingTile(r, s.color, fsS);   // 正在放的這一招：一直閃
                var ir = new Rect(r.center.x - isz / 2, r.y + gap * 0.6f, isz, isz);
                // 技能圖示（發光徽章）：詠唱中外圈脈動發光；冷卻中由上往下蓋暗；MP 不足變灰
                if (charging)
                {
                    float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 8f);
                    GUI.color = WithAlpha(s.color, 0.35f + 0.4f * pulse);
                    float gx = isz * 0.1f;
                    GUI.DrawTexture(new Rect(ir.x - gx, ir.y - gx, ir.width + gx * 2, ir.height + gx * 2), SkillIcons.Get(s.id));
                }
                GUI.color = usable ? Color.white : new Color(0.45f, 0.45f, 0.45f);
                GUI.DrawTexture(ir, SkillIcons.Get(s.id));
                if (cd > 0)
                {
                    float frac = Mathf.Clamp01(cd / Mathf.Max(0.01f, s.cooldown));
                    GUI.color = Color.white;
                    UiKit.Cooldown(ir, frac, cd, fsS);
                }
                GUI.color = Color.white;
                float tx = r.x + gap * 0.4f, tw = r.width - gap * 0.8f, ty = ir.yMax + gap * 0.2f;
                var tc = usable ? Color.white : new Color(0.65f, 0.65f, 0.65f);
                string vtag = UseSpeech || voice.Ready(s.id) ? "" : " 🎤未錄";
                UiKit.Text(new Rect(tx, ty, tw, rowH), s.name + vtag, fs, tc, TextAnchor.MiddleCenter, true);
                UiKit.Text(new Rect(tx, ty + rowH, tw, rowH), $"🎤→{HandGesture.ReleaseLabel(s)}", fsS, usable ? new Color(1f, 0.85f, 0.5f) : tc, TextAnchor.MiddleCenter);
                UiKit.Text(new Rect(tx, ty + rowH * 2, tw, rowH), cd > 0 ? $"冷卻 {cd:F1}s" : me.mp < s.cost ? $"MP 不足・{s.cost}" : $"MP {s.cost}", fsS, cd > 0 ? new Color(0.7f, 0.7f, 0.7f) : new Color(0.6f, 0.8f, 1f), TextAnchor.MiddleCenter);
                if (phase == Phase.Fighting && GUI.Button(r, GUIContent.none, GUIStyle.none)) infoSkill = s.id;   // 點技能卡：看詳細說明（戰鬥不會暫停）；結算時不收點擊，免得擋住結算按鈕
            }

            // 無盡模式：等級與經驗條；可以升級時顯示按鈕（單人會自動打開選單）
            if (endless && phase == Phase.Fighting)
            {
                var pf = prof ?? Progress.Char(myClass);
                int lv = pf.level;
                int cur = CharacterProfile.XpForLevel(lv), next = CharacterProfile.XpForLevel(lv + 1);
                float xy = top + lh * 1.6f + gap + (coop && battle.allies.Count > 0 ? PartyFrameH(lh) + gap * 0.2f : 0f);
                UiKit.Bar(new Rect(pad, xy, W - pad * 2, lh * 0.45f), (pf.xp - cur) / (float)Mathf.Max(1, next - cur), new Color(0.75f, 0.45f, 1f), pf.LevelLocked ? $"Lv {lv}　要轉職才能繼續升級" : $"Lv {lv}　{pf.xp - cur}/{next - cur}", fsS);
                // 「📜 角色」按鈕拿掉（使用者要求；角色在戰鬥前的整備畫面開）
                // 道具（使用者要求：小圖示＋數量就好，不寫全名）：說「喝藥水／大藥水／魔力藥水」或比 🤙；回城捲軸可以點；冷卻中蓋暗
                float iy = xy + lh * 0.6f, psz = lh * 1.0f;
                int ci = 0;
                foreach (var c in Economy.Consumables)
                {
                    if (c.scroll && storyStage == null) continue;
                    int n = CarryLeftOf(c.id);
                    bool cdOk = c.scroll || PotionReady(c.id);
                    var sr = new Rect(pad + ci * (psz * 1.9f + gap * 0.5f), iy, psz * 1.9f, psz);
                    if (c.scroll && n > 0 && !scrollAsk && UiKit.Button(sr, "", fsS, false, new Color(1f, 0.8f, 0.4f))) UseConsumable(c);
                    GUI.color = new Color(0f, 0f, 0f, 0.35f); GUI.DrawTexture(sr, Texture2D.whiteTexture); GUI.color = Color.white;
                    // 圖示（程式畫的藥瓶／捲軸；emoji 在手機上常顯示不出來）＋數量
                    var ir = new Rect(sr.x + sr.height * 0.08f, sr.y + sr.height * 0.06f, sr.height * 0.88f, sr.height * 0.88f);
                    GUI.color = n > 0 ? Color.white : new Color(1f, 1f, 1f, 0.35f); GUI.DrawTexture(ir, ConsumableIcons.Get(c.id), ScaleMode.ScaleToFit); GUI.color = Color.white;
                    UiKit.Text(new Rect(ir.xMax, sr.y, sr.xMax - ir.xMax, sr.height), n.ToString(), fsS, n > 0 ? Color.white : Color.gray, TextAnchor.MiddleCenter, true);
                    if (!cdOk && n > 0)
                    {
                        float k = Mathf.Clamp01((PotionReadyAt(c.id) - Time.time) / Mathf.Max(0.1f, c.cooldown));
                        GUI.color = new Color(0f, 0f, 0f, 0.5f); GUI.DrawTexture(new Rect(sr.x, sr.y, sr.width, sr.height * k), Texture2D.whiteTexture); GUI.color = Color.white;
                    }
                    ci++;
                }
                iy -= lh * 0.45f;
                iy += DrawBattlePotions(new Rect(pad, iy + lh * 1.05f, W - pad * 2, lh * 1.1f), gap, fsS);   // 強化藥劑：點了就喝（SoloBattle.Potions.cs）
                iy += DrawBaitButtons(new Rect(pad, iy + lh * 1.05f, W - pad * 2, lh * 1.1f), gap, fsS);   // 寵物誘餌：場上有對象才出現（SoloBattle.Pets.cs）
                // 「🎁 待領取」那一欄拿掉（使用者要求；過關結算時一樣會列出拿到的東西）
            }

            // 蓄力／怎麼施法的提示：放在下方面板正上方（不在畫面中央，敵人靠近也不會被敵人和鎖定框擋住），底色較不透明、最後才畫
            {
                float chargeY = panelY - gap - fs * 1.9f;
                float guideTop = DrawCastGuide(panelY - gap * 2.5f, W, pillW, fs, fsS, fsL, me.charging != null ? chargeTip?.Substring(me.charging.name.Length).Trim() : null);   // 放招提示卡（可以關）
                if (guideTop >= 0f) { if (Time.time < messageUntil) UiKit.Pill(guideTop - fs * 1.6f, message, fs, Color.white, pillW); }
                else
                {
                    if (chargeTip != null) UiKit.Pill(chargeY, chargeTip, fs, chargeTipColor, pillW, 0.88f);
                    if (Time.time < messageUntil) UiKit.Pill(chargeTip != null ? chargeY - fs * 3.6f : H * 0.64f, message, fs, Color.white, pillW);
                }
            }

            if (frozen)
            {
                var fr = new Rect(pad, H * 0.3f, W - pad * 2, H * 0.2f);
                UiKit.Card(fr, 0.85f, new Color(1f, 0.75f, 0.3f), 0.8f);
                UiKit.Text(new Rect(fr.x + gap, fr.y + gap, fr.width - gap * 2, fr.height * 0.45f), NetMode ? "⚠ AR 追蹤中斷，暫時不能施法" : "⏸ AR 追蹤中斷，戰鬥暫停", fsL, Color.white, TextAnchor.MiddleCenter, true);
                UiKit.Text(new Rect(fr.x + gap, fr.y + fr.height * 0.5f, fr.width - gap * 2, fr.height * 0.45f), Tracking.Reason + (NetMode ? "\n對手仍以你最後的位置判定" : "\n恢復追蹤後自動繼續"), fs, new Color(0.9f, 0.92f, 1f), TextAnchor.MiddleCenter);
            }

            if (phase == Phase.Fighting && drun == null && battle != null && battle.npcs.Count > 0) DrawNpcBars(W, H, lh, fsS);   // 收服的魔物：頭上的名字與血條
            if (phase == Phase.Fighting && drun != null)
            {
                // 副本地圖：人物頭上的血條、對話窗（藥水列上方、提示文字再上面）、任務／抉擇／寶箱／選下一站（SoloBattle.DungeonMap.cs）
                DrawNpcBars(W, H, lh, fsS);
                DrawChatLog(W, H, pad, fsS, panelY - gap - fs * 7.6f, !DungeonPopupOpen);   // 有抉擇／寶箱／選下一站視窗時不畫 💬 按鈕（免得搶走視窗按鈕的點擊）
                DrawDungeonMapUi(W, H, pad, fs, fsS, hudStackBottom + (tickerLine != null ? TickerHeight + gap : 0f));
            }
            if (phase == Phase.Over && victory == null) DrawExerciseCard(W, top + (botY - top) * 0.07f, pad, lh, fsS);   // 運動紀錄（勝利窗格裡另外顯示）
            if (phase == Phase.Over && victory != null && DrawVictory(W, H, pad, top, botY, gap, lh, fs, fsS)) { }   // 勝利結算窗格（按「繼續」後才是原本的按鈕）
            else if (phase == Phase.Over && daily != null) DrawDailyResult(W, pad, top, botY, gap, lh, fs, fsS);
            else if (phase == Phase.Over && classTrial != null) DrawClassTrialResult(W, pad, top, botY, gap, lh, fs, fsS);
            else if (phase == Phase.Over && tutorial) DrawTutorialDone(W, pad, top, botY, gap, lh, fs);
            else if (phase == Phase.Over && storyStage != null && NetMode)
            {
                // 故事合作的結算：回隊伍畫面（房主再選關卡要回村子重新邀請）／回大廳
                var st = storyStage; bool won = battle.stageCleared;
                var orr = new Rect(pad, top + (botY - top) * .24f, W - pad * 2, (botY - top) * .36f);
                UiKit.Result(orr, won);
                UiKit.Text(new Rect(orr.x, orr.y + gap, orr.width, orr.height * 0.4f), won ? $"🏆 {st.title}" : "💀 全隊倒下…", fs * 2, Color.white, TextAnchor.MiddleCenter, true);
                if (won && !NetIsHost) UiKit.Text(new Rect(orr.x, orr.y + orr.height * 0.42f, orr.width, lh), "（你的故事進度不變：只有房主的會推進）", fsS, new Color(0.85f, 0.9f, 1f), TextAnchor.MiddleCenter);
                float bw = (orr.width - gap * 3) / 2f, bh = lh * 1.8f, oby = orr.yMax - gap - bh;
                if (UiKit.Button(new Rect(orr.x + gap, oby, bw, bh), "回隊伍畫面", fs, true, new Color(0.4f, 0.85f, 0.75f))) ShowSetup();   // 大家準備好再由房主開始（同一關）
                if (UiKit.Button(new Rect(orr.x + gap * 2 + bw, oby, bw, bh), "回大廳", fs)) ShowSetup();
            }
            else if (phase == Phase.Over && storyStage != null)
            {
                var st = storyStage; bool won = battle.stageCleared;
                var orr = new Rect(pad, top+(botY-top)*.24f, W-pad*2, (botY-top)*.36f);
                UiKit.Result(orr,won);
                UiKit.Text(new Rect(orr.x, orr.y + gap, orr.width, orr.height * 0.4f), won ? $"🏆 {st.title}" : "💀 失敗…", fs * 2, Color.white, TextAnchor.MiddleCenter, true);
                var next = won && !IsTrial && !IsJobTrial ? NextStage(st) : null;
                float bw = (orr.width - gap * 3) / 2f, bh = lh * 1.8f, oby = orr.yMax - gap - bh;
                if (IsJobTrial)
                {
                    // 初心者轉職試煉・實戰：通過 → 回職業工會選職業；失敗 → 再挑戰／回工會
                    if (!won && UiKit.Button(new Rect(orr.x + gap, oby, bw, bh), "再挑戰", fs, true, new Color(0.4f, 0.8f, 1f))) StartStageBattle();
                    if (UiKit.Button(new Rect(orr.x + gap * 2 + bw, oby, bw, bh), "🏛 回職業工會", fs, won, new Color(0.85f, 0.6f, 1f))) GoGuild();
                }
                else if (IsTrial && won)
                {
                    if (UiKit.Button(new Rect(orr.x + gap, oby, bw, bh), "🏛 回職業工會", fs, true, new Color(0.85f, 0.6f, 1f)))
                    { ShowSetup(); storyMapOpen = true; world.OpenTown(Battle.ThemeOf(Advanced.TrialLastWave)); world.OpenGuild(); }
                }
                // 初心者打完 1-3：回村子轉職（轉職完成才能打 1-4）
                else if (won && st.id == "1-3" && NeedJobChange)
                {
                    if (UiKit.Button(new Rect(orr.x + gap, oby, bw, bh), "🏛 回村子轉職", fs, true, new Color(0.85f, 0.6f, 1f))) GoJobChange();
                }
                // 這一章全部打通：下一關在下一個城鎮之後 → 先抵達下一個城鎮
                else if (won && next != null && next.theme != st.theme && Story.IsUnlocked(next))
                {
                    int nt = Mathf.Clamp(next.theme, 0, WorldUI.Towns.Length - 1);
                    if (UiKit.Button(new Rect(orr.x + gap, oby, bw, bh), $"🏘 前往{WorldUI.Towns[nt].name}", fs, true, WorldUI.Towns[nt].color))
                    { ShowSetup(); storyMapOpen = true; world.OpenTown(nt); }
                }
                else if (UiKit.Button(new Rect(orr.x + gap, oby, bw, bh), won ? (next != null && Story.IsUnlocked(next) ? "▶ 下一關" : "再打一次") : "再挑戰", fs, true, new Color(0.4f, 0.8f, 1f)))
                { if (won && next != null && Story.IsUnlocked(next)) { var n2 = next; ShowSetup(); StartStory(n2); } else StartStageBattle(); }
                if (!IsTrial && !IsJobTrial && UiKit.Button(new Rect(orr.x + gap * 2 + bw, oby, bw, bh), $"🏘 回{WorldUI.Towns[Mathf.Clamp(st.theme, 0, WorldUI.Towns.Length - 1)].name}", fs))
                { ShowSetup(); storyMapOpen = true; world.OpenTown(Mathf.Clamp(st.theme, 0, WorldUI.Towns.Length - 1)); }
                else if (IsTrial && UiKit.Button(new Rect(orr.x + gap * 2 + bw, oby, bw, bh), "🗺 大地圖", fs)) { ShowSetup(); storyMapOpen = true; world.screen = WorldUI.Screen.Map; }
            }
            else if (phase == Phase.Over && towerRun && battle != null)
            {
                // 無盡塔：挑戰成功 → 直接回到塔外；失敗 → 再挑戰／回塔外
                if (battle.stageCleared) { GoVillage(); return; }
                var orr = new Rect(pad, top + (botY - top) * .24f, W - pad * 2, (botY - top) * .36f);
                UiKit.Result(orr, false);
                UiKit.Text(new Rect(orr.x, orr.y + gap, orr.width, orr.height * 0.4f), $"💀 第 {battle.wave} 波倒下", fs * 2, Color.white, TextAnchor.MiddleCenter, true);
                float bw = (orr.width - gap * 3) / 2f, bh = lh * 1.8f, oby = orr.yMax - gap - bh;
                if (UiKit.Button(new Rect(orr.x + gap, oby, bw, bh), $"再挑戰第 {towerFrom} 波起", fs, true, new Color(0.7f, 0.55f, 1f))) { ShowSetup(); villageReturn = WorldUI.Screen.Tower; StartBossBattle(false, true); }
                if (UiKit.Button(new Rect(orr.x + gap * 2 + bw, oby, bw, bh), "🗼 回無盡塔", fs)) GoVillage();
            }
            else if (phase == Phase.Over && dungeon != null)
            {
                // 副本結算：再挑戰（多人＝大家再按準備）／回城鎮（單人）或回大廳（多人）
                var d = dungeon; bool won = battle.stageCleared;
                var orr = new Rect(pad, top+(botY-top)*.24f, W-pad*2, (botY-top)*.36f);
                UiKit.Result(orr, won);
                UiKit.Text(new Rect(orr.x, orr.y + gap, orr.width, orr.height * 0.4f), won ? $"🏰 {d.name} 通關！" : $"💀 {d.name}…全隊倒下", fs * 2, Color.white, TextAnchor.MiddleCenter, true);
                float bw = (orr.width - gap * 3) / 2f, bh = lh * 1.8f, oby = orr.yMax - gap - bh;
                if (UiKit.Button(new Rect(orr.x + gap, oby, bw, bh), NetMode ? "回隊伍畫面" : "再挑戰", fs, true, new Color(0.4f, 0.85f, 0.75f)))
                { if (NetMode) ShowSetup(); else { ShowSetup(); StartDungeonRun(d, false); } }   // 連線：回隊伍畫面，大家準備好再由房主開始
                if (!NetMode && UiKit.Button(new Rect(orr.x + gap * 2 + bw, oby, bw, bh), "🏘 回城鎮", fs))
                { ShowSetup(); storyMapOpen = true; world.OpenTown(world.town); }
                else if (NetMode && UiKit.Button(new Rect(orr.x + gap * 2 + bw, oby, bw, bh), "回大廳", fs)) ShowSetup();
            }
            else if (phase == Phase.Over)
            {
                var orr = new Rect(pad, top+(botY-top)*.24f, W-pad*2, (botY-top)*.36f);
                UiKit.Result(orr,!en.Alive&&!endless);
                UiKit.Text(new Rect(orr.x, orr.y + gap, orr.width, orr.height * 0.4f), endless ? $"♾ 撐到第 {battle.wave} 波" : !en.Alive ? (bossMode ? "🏆 討伐成功！" : "🏆 勝利！") : "💀 敗北…", fs * 2, Color.white, TextAnchor.MiddleCenter, true);
                float bw = (orr.width - gap * 3) / 2f, bh = lh * 1.8f, oby = orr.yMax - gap - bh;
                if (UiKit.Button(new Rect(orr.x + gap, oby, bw, bh), NetMode ? (localReady ? "等待對手…" : "再來一局") : "再來一局", fs, true, new Color(0.4f, 0.8f, 1f), !(NetMode && localReady)))
                { if (NetMode) SendReady(); else StartBattle(); }
                if (UiKit.Button(new Rect(orr.x + gap * 2 + bw, oby, bw, bh), villageReturn.HasValue ? "🏘 回村子" : "選技能", fs)) { if (villageReturn.HasValue) GoVillage(); else ShowSetup(); }
            }
        }

        /// <summary>標示離我最近的敵人在哪個方位（Boss 模式、無盡模式）</summary>
        /// <summary>電腦敵人用技能時的出手動作（劍士橫砍、刺客突刺、獵人放箭、法師／牧師推出）</summary>
        static string AttackKindOf(string cls) => cls == Skills.Novice ? "novice_throw" : cls == "swordsman" ? "slash" : cls == "assassin" ? "stab" : cls == "archer" ? "shoot" : "magic";

        /// <summary>
        /// 標出所有敵人（Boss、電腦對手、每一隻小怪）：
        ///   在畫面中 → 頭上的小標籤（最近的那隻寫「最近」；正在預備／蓄力出手的變紅色「⚠」閃爍）；
        ///   不在畫面中 → 畫面邊緣的箭頭指出方位與距離（最近的大一點；身後的也指得到）。
        /// </summary>
        void DrawEnemyMarkers(float W, float H, float lh, int fsS)
        {
            var foes = new List<Fighter>();
            if (En.Alive) foes.Add(En);
            foreach (var mn in battle.minions) if (mn.Alive) foes.Add(mn);
            if (foes.Count == 0) return;
            Fighter near = null; float best = float.MaxValue;
            foreach (var f in foes) { float d = Battle.FlatDistance(f.Feet, Me.Feet); if (d < best) { best = d; near = f; } }
            float pulse = 0.75f + 0.25f * Mathf.Sin(Time.time * 6f);
            var used = new List<Rect>();   // 畫面邊緣的標籤不要疊在一起
            // 先畫遠的、最後畫最近的（最近的在最上面）
            foes.Sort((x, y) => Battle.FlatDistance(y.Feet, Me.Feet).CompareTo(Battle.FlatDistance(x.Feet, Me.Feet)));
            foreach (var f in foes)
            {
                bool isNear = f == near, boss = f == En && bossMode;
                bool attacking = f.isMinion ? f.windupUntil > 0f : f.charging != null || f.windupUntil > battle.now;
                float d = Battle.FlatDistance(f.Feet, Me.Feet);
                var col = attacking ? new Color(1f, 0.2f, 0.15f) : boss ? new Color(1f, 0.35f, 0.15f) : f == En ? new Color(1f, 0.45f, 0.45f) : new Color(1f, 0.75f, 0.3f);
                string nm = boss ? "Boss" : f.name;
                var wp = WorldFrame.FromWorld(f.Chest);
                var sp = cam.WorldToScreenPoint(wp);
                bool onScreen = sp.z > 0.2f && sp.x > 0 && sp.x < W && sp.y > 0 && sp.y < H;
                if (onScreen)
                {
                    if (f == En && !bossMode) continue;   // 電腦對手：鎖定框已經標了
                    var hp = cam.WorldToScreenPoint(WorldFrame.FromWorld(f.head + Vector3.up * (f == En ? 0.6f : 0.45f)));
                    if (hp.z <= 0f) continue;
                    string tag = attacking ? "⚠" : "▼";
                    string txt = isNear ? $"{tag} 最近 {d:F1}m" : $"{tag} {d:F1}m";
                    if (attacking) col.a = pulse;
                    UiKit.Text(new Rect(hp.x - W * 0.2f, H - hp.y - lh * 1.1f, W * 0.4f, lh * 0.9f), txt, isNear ? fsS : Mathf.RoundToInt(fsS * 0.8f), col, TextAnchor.LowerCenter, true);
                    continue;
                }
                // 不在畫面中：用鏡頭座標算方位（背後的也能指），貼在畫面邊緣
                var local = cam.transform.InverseTransformPoint(wp);
                var dir2 = new Vector2(local.x, local.y);
                if (local.z < 0f && dir2.sqrMagnitude < 0.01f) dir2 = new Vector2(0f, -1f);   // 正後方：指下方
                if (dir2.sqrMagnitude < 1e-6f) dir2 = Vector2.right;
                dir2.Normalize();
                float margin = W * 0.12f;
                var c = new Vector2(W / 2f, H / 2f);
                float kx = (W / 2f - margin) / Mathf.Max(1e-4f, Mathf.Abs(dir2.x)), ky = (H / 2f - margin * 1.6f) / Mathf.Max(1e-4f, Mathf.Abs(dir2.y));
                var edge = c + new Vector2(dir2.x, -dir2.y) * Mathf.Min(kx, ky);   // GUI 的 y 向下
                float ang = Mathf.Atan2(-dir2.y, dir2.x) * Mathf.Rad2Deg;
                string arrow = ang > -22.5f && ang <= 22.5f ? "➡" : ang > 22.5f && ang <= 67.5f ? "↘" : ang > 67.5f && ang <= 112.5f ? "⬇" : ang > 112.5f && ang <= 157.5f ? "↙"
                    : ang > 157.5f || ang <= -157.5f ? "⬅" : ang > -157.5f && ang <= -112.5f ? "↖" : ang > -112.5f && ang <= -67.5f ? "⬆" : "↗";
                string back = local.z < 0f ? "（身後）" : "";
                float bw = isNear || boss ? W * 0.34f : W * 0.2f, bh = isNear || boss ? lh * 1.5f : lh * 0.9f;
                var r = new Rect(edge.x - bw / 2f, edge.y - bh / 2f, bw, bh);
                // 和已經畫的標籤重疊：沿著邊往內側錯開
                for (int k = 0; k < 6 && used.Exists(u => u.Overlaps(r)); k++) r.y += (edge.y > H / 2f ? -1f : 1f) * bh * 0.9f;
                used.Add(r);
                float a = (attacking ? pulse : 0.85f);
                UiKit.Card(r, 0.6f * a, col, 0.9f);
                if (isNear || boss)
                {
                    UiKit.Text(new Rect(r.x + 4, r.y + 2, r.width - 8, r.height * 0.55f), $"{arrow} {(attacking ? "⚠ " : "")}{nm}", fsS, col, TextAnchor.MiddleCenter, true);
                    UiKit.Text(new Rect(r.x + 4, r.y + r.height * 0.5f, r.width - 8, r.height * 0.45f), $"{d:F1}m{back}", fsS, Color.white, TextAnchor.MiddleCenter);
                }
                else UiKit.Text(new Rect(r.x + 2, r.y, r.width - 4, r.height), $"{arrow}{(attacking ? "⚠" : "")} {d:F1}m", Mathf.RoundToInt(fsS * 0.8f), attacking ? col : Color.white, TextAnchor.MiddleCenter, true);
            }
        }

        /// <summary>法師詠唱中：畫面中央畫出要照著畫的符文軌跡（起點有圓點、箭頭表示方向）</summary>
        void DrawRuneGuide(float W, float H)
        {
            var me = Me;
            if (me?.charging == null) return;
            if (HandGesture.ReleaseOf(me.charging) != HandGesture.Style.Rune) return;   // 法師現在用比數字，不畫符文
            var rune = RuneRecognizer.RuneOf(me.charging.id);
            var g = RuneRecognizer.Guide(rune);
            if (g == null || (Hand != null && Hand.RuneReady)) return;   // 畫好了就不再顯示軌跡
            float R = Mathf.Min(W, H) * 0.22f, cx = W / 2f, cy = H * 0.45f;
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 4f);
            var c = me.charging.color;
            for (int i = 0; i < g.Length; i++)
            {
                var p = new Vector2(cx + g[i].x * R, cy - g[i].y * R);
                float sz = i == 0 ? R * 0.12f : R * 0.045f;
                GUI.color = new Color(c.r, c.g, c.b, i == 0 ? 0.9f : 0.35f + 0.25f * pulse);
                GUI.DrawTexture(new Rect(p.x - sz / 2, p.y - sz / 2, sz, sz), Texture2D.whiteTexture);
            }
            GUI.color = Color.white;
            UiKit.Pill(cy + R * 1.1f + UiKit.BaseFont, $"用食指畫「{RuneRecognizer.RuneName(rune)}」符文（大圓點是起點）", UiKit.BaseFont, new Color(c.r, c.g, c.b, 1f), W * 0.94f);
        }

        string StatusText(Fighter f, float now)
        {
            var parts = new List<string>();
            if (f.blockUntil > now) parts.Add($"格擋 {f.blockUntil - now:F1}s");
            if (f.shieldUntil > now) parts.Add($"護盾 {f.shieldLeft}");
            if (f.counterUntil > now) parts.Add($"反擊 {f.counterUntil - now:F1}s");
            if (f.armorUntil > now) parts.Add($"守護 {f.armorUntil - now:F1}s");
            if (f.dots.Count > 0) parts.Add("中毒");
            if (f.snaredUntil > now) parts.Add($"定身 {f.snaredUntil - now:F1}s");
            if (f.blindUntil > now) parts.Add("致盲");
            int traps = 0; foreach (var t in battle.traps) if (t.owner == f) traps++;
            if (traps > 0) parts.Add($"陷阱×{traps}");
            // 進階職業
            if (f.swordUntil > now) parts.Add($"劍來 {f.swordUntil - now:0} 秒");
            if (f.yujianUntil > now) parts.Add("御劍中");
            if (f.adv == "marksman") { int st = battle.EagleStacks(f); parts.Add(st > 0 ? $"鷹眼 {st}/3" : "鷹眼（站著不動）"); }
            if (f.adv == "inquisitor") parts.Add($"信仰 {f.faith}/{Battle.FaithMax}");
            if (f.adv == "bishop" && battle.Still(f)) parts.Add("祈禱領域");
            if (f.adv == "archmage" && f.ampNext) parts.Add("增幅中");
            if (f.comboUntil > now) parts.Add($"連殺 {f.comboUntil - now:F1}s");
            if (f.frenzyUntil > now) parts.Add($"狂暴 {f.frenzyUntil - now:F1}s");
            if (f.undyingUntil > now) parts.Add(f.undyingUntil > 1e8f ? "💠 鬥魂（不死一次）" : "不死之軀");
            if (f.invulnUntil > now) parts.Add($"無敵 {f.invulnUntil - now:F1}s");
            if (f.manaShieldUntil > now) parts.Add($"魔力護盾 {f.manaShieldUntil - now:F1}s");
            if (f.manaCoat) parts.Add("🛡 魔力盾（受傷扣 MP）");
            if (f.selfOathUntil > now) parts.Add("守護誓言");
            if (f.oathUntil > now) parts.Add("受誓言守護");
            if (f.subUntil > now) parts.Add("替身");
            if (f.cloneUntil > now) parts.Add($"分身 {f.cloneUntil - now:F1}s");
            if (f.danceUntil > now) parts.Add($"影舞 {f.danceUntil - now:F1}s");
            if (f.rollUntil > now) parts.Add($"翻滾射擊 {f.rollUntil - now:F1}s");
            if (f.markNextUntil > now) parts.Add("致命標記");
            if (f.blessUntil > now) parts.Add("復活祝福");
            if (f.markedUntil > now) parts.Add("被懲戒");
            int pets = 0; foreach (var pt in battle.pets) if (pt.owner == f && pt.kind != "clone" && !pt.remote) pets++;
            if (pets > 0) parts.Add($"召喚物×{pets}");
            return string.Join("　", parts);
        }
    }
}

