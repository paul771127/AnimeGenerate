using UnityEngine;

namespace SpellDuel
{
    /// <summary>
    /// 第三人稱（使用者要求）：攝影機在角色後方，看得到整隻主角。
    /// AR 裡攝影機就是手機，搬不動 → 反過來把「角色」放在手機前方 ThirdPersonDist 公尺（地面上），
    /// 所有判定（被打、走路、牆、敵人追誰）都用角色的位置。
    /// 轉動手機時：角色留在原地、只轉身，畫面像攝影機繞著角色轉（用衝刺的世界平移 ShiftWorld 做，打完一場移回原位）。
    /// 蹲下、跳起來照舊看手機的高度（角色跟著做）。
    /// 只有單人（連線的對戰、合作照舊第一人稱）；設定裡可以關掉。
    /// 角色模型：和裝備預覽共用 CharacterRig。
    /// </summary>
    public partial class SoloBattle
    {
        /// <summary>
        /// 角色在手機前方幾公尺；往左偏多少（越肩：角色在畫面偏左，正前方近身的敵人從右肩旁邊看得到）；
        /// 攝影機高度＝約 2.9m（使用者要求：頭頂上方半顆頭再高 1m）→ 世界往下降「這個高度 − 手機站著的高度」
        /// </summary>
        public const float ThirdPersonDist = 1.0f /* 使用者：人物離攝影機要盡可能近（轉鏡頭時才不會甩很遠）；之前 2.4： 參考畫面的追尾視角；之前 2.2： 使用者：角色放大後遮住大部分視野 → 拉遠到 2.2m（畫面上的大小約等於之前小角色在 1.5m 時）；之前 1.0： 使用者：在角色正後方約 1 公尺就行；之前： 使用者：鏡頭離角色太遠，再靠近 2m（3.5 → 1.5） */, ThirdPersonSide = 0f /* 使用者：角色移回正中間（改成半透明避免擋視線）；曾經往左 0.2m 的越肩視角；最早也是 0（ 使用者：角色放在畫面正中間 */, HeroCamHeight = 0.85f /* 使用者：視角高度應該跟角色一樣（角色約 0.83m 高）→ 手機比這高就把世界往上抬；之前： 使用者：目的是看清楚腳下有沒有踩到紅圈，鏡頭不用拉高 → 不再把世界往下降，鏡頭＝手機真正的高度（約 1.4m，比角色頭頂高一點） */, MaxLift = 3.3f, MaxRaise = 1.2f;   // 使用者：至少比頭頂上方半顆頭再高 1m；之後再高 1m；之後「稍微降低些」（3.9 → 3.4）；再降 0.5m（3.4 → 2.9）
        float tpLift; System.Func<bool> tpNpcHook;
        /// <summary>第三人稱主角的大小（使用者要求縮成 70%；只縮外觀，判定不變）</summary>
        /// <summary>
        /// 主角的大小（使用者：70% 再縮 70%；曾經改成真人大小，使用者要求調回來、不要放大）。
        /// 鏡頭＝手機真正的高度，不平移世界（抬高會讓敵人、招式飄在真實地板上方）。
        /// 玩家左右移動、蹲下、跳躍，角色照比例跟著做（CharacterRig.DrivePhone：手機高度照 HeroScale 換算）。
        /// </summary>
        public const float HeroScale = 0.76f;   // 使用者：角色縮小後敵人看起來有兩倍高、離鏡頭遠了轉鏡頭時角色會跑很遠 → 放回約 1.2m、貼近鏡頭（1m），改站在畫面左半邊（右半邊留給視野）；曾經 0.45： 使用者給的參考畫面（一般 ARPG 的追尾視角）：鏡頭在角色後上方、角色只佔畫面高度約兩成、腳邊的地面看得很清楚 → 角色約 0.7m、在前方 2.4m；曾經 0.76：   // 使用者：鏡頭比角色的頭高太多 → 角色放大到約 1.2m（0.49 → 0.76），鏡頭只比頭高 20 公分左右；敵人留在真實地板上
        /// <summary>第三人稱的準心在畫面高度的哪裡（從上往下的比例）：比正中間高一點，不會對到角色的頭</summary>
        public const float TpAimY = 0.34f;
        static bool tpAimNow;
        /// <summary>準心的位置（GUI 座標比例，從上往下）</summary>
        static float AimYFrac => tpAimNow ? TpAimY : 0.5f;
        const string ThirdPersonKey = "SD_ThirdPerson";
        public static bool ThirdPerson
        {
            get => PlayerPrefs.GetInt(ThirdPersonKey, 1) == 1;
            set { PlayerPrefs.SetInt(ThirdPersonKey, value ? 1 : 0); PlayerPrefs.Save(); }
        }

        CharacterRig selfRig;
        Vector3 tpLastFwd, tpOffsetW; bool tpHas, tpLifted;
        Vector3 tpTurnMoveW;

        bool TpOn => ThirdPerson && !NetMode && !Watching && battle != null && phase == Phase.Fighting && Me != null && area != null && !InReady;   // 開場校正（站、蹲、手勢）做完才切第三人稱：校正要量手機真正的高度

        /// <summary>SyncPlayer 之後：把角色放到手機前方；轉身時世界平移，讓角色留在原地</summary>
        void ApplyThirdPerson(Fighter me)
        {
            tpAimNow = TpOn;
            if (tpNpcHook == null) tpNpcHook = () => this && TpOn;
            SpriteNpcView.ThirdPersonOn = tpNpcHook;   // 場上 NPC 依鏡頭模式調整大小
            if (!TpOn)
            {
                if (tpLifted && area != null) { ShiftWorld(WorldFrame.DirFromWorld(Vector3.up) * tpLift); me.head.y -= tpLift; }   // 中途關掉：世界升回來
                tpLifted = false; tpHas = false; tpOffsetW = Vector3.zero; return;
            }
            // 攝影機比角色頭頂高半顆頭：整個世界往下降（判定用的高度扣回來，蹲、跳照舊）
            if (!tpLifted)
            {
                float stand = standH > 0.8f ? standH : me.head.y;   // 站著時手機的高度（校正過就用校正值）
                tpLift = 0f;   // 不再平移世界（抬高會讓敵人、招式飄在真實地板上方）；鏡頭＝手機＝角色眼睛的高度
                if (Mathf.Abs(tpLift) > 0.01f) ShiftWorld(WorldFrame.DirFromWorld(Vector3.down) * tpLift);
                tpLifted = true;   // 這一幀的位置是平移前算的，不用扣
            }
            else me.head.y -= tpLift;
            // 第三人稱要把手機往下看角色：手機朝下時手會跟著放低，不算蹲下（使用者回報瞄前方會變成蹲下、瞄天空才站起來）
            // 開場校正（站／蹲）時不補：校正要量到真正的高度（使用者回報蹲下抓不到、要傾斜鏡頭才抓得到）
            float pitchDown = InReady ? 0f : Mathf.Max(0f, -cam.transform.forward.y);
            me.head.y += pitchDown * TpPitchComp;
            var f = Fighter.Flat(me.forward);
            if (f.sqrMagnitude < 1e-4f) f = tpHas ? tpLastFwd : Vector3.forward;
            f.Normalize();
            if (tpHas)
            {
                // 原地轉身時手機會繞著身體畫一小段弧（手臂長）：也一起扣掉，角色才不會跟著挪（使用者：旋轉時不用動）
                var delta = -(TpOffset(f) - TpOffset(tpLastFwd)) - (f - tpLastFwd) * TpArm;
                if (delta.sqrMagnitude > 0.004f * 0.004f)   // 手機微微晃動不平移（省效能）；累積夠了才一次移
                {
                    ShiftWorld(-WorldFrame.DirFromWorld(delta));
                    me.head += delta; dashMoveW += delta;
                    tpTurnMoveW += delta;
                    tpLastFwd = f;
                }
                else f = tpLastFwd;
            }
            else { tpLastFwd = f; tpHas = true; heroHasMotion = false; }
            tpOffsetW = TpOffset(f);
            me.head += tpOffsetW;
        }

        /// <summary>手機往下看時高度的補償（手機朝正下方時補 0.35m）</summary>
        const float TpPitchComp = 0.35f;
        /// <summary>手機離身體的距離（轉身時手機畫的弧半徑）</summary>
        const float TpArm = 0.3f;

        /// <summary>角色相對手機的位置：前方 ThirdPersonDist、往左 ThirdPersonSide</summary>
        static Vector3 TpOffset(Vector3 f) => f * ThirdPersonDist - new Vector3(f.z, 0f, -f.x) * ThirdPersonSide;

        /// <summary>放招／普攻的動作（使用者回報大魔導師攻擊沒動作：以前只有詠唱放出才播，普攻沒有）。普攻播快一點</summary>
        // 普攻＝attack（劍士揮砍、獵人射箭…）；沒有 attack 動作就用施法動作加速播
        void HeroAttackAnim(bool basic)
        {
            if (heroAimDir.sqrMagnitude > 0.5f) { heroFaceDir = heroAimDir; heroFaceUntil = Time.time + 1.2f; }   // 轉向準心對的方向攻擊
            heroCastAnimAt=Time.time;
            if (selfRig) { selfRig.PlayAttack(myClass == Skills.Novice ? "novice" : AttackKindOf(myClass), basic ? 0.06f : 0.15f); }
        }
        float heroCastAnimAt = -9f, heroFaceUntil = -9f;
        Vector3 heroAimDir, heroFaceDir, heroMoveW; float heroSpeed;
        Vector3 heroLastPhone, heroLastForward, heroLastVirtualMove; bool heroHasMotion;

        // 只扣掉實際觀測到的轉身弧線；手機位置沒動時，不憑旋轉量產生反向位移。
        static Vector3 HeroTranslationStep(Vector3 phoneStep, Vector3 armArc)
        {
            phoneStep.y = 0f; armArc.y = 0f;
            if (armArc.sqrMagnitude > 1e-12f)
                phoneStep -= armArc * Mathf.Clamp01(Vector3.Dot(phoneStep, armArc) / armArc.sqrMagnitude);
            return phoneStep;
        }

        float UpdateHeroMovement(float dt)
        {
            if (!Tracking.Ok) { heroHasMotion = false; heroMoveW = Vector3.zero; heroSpeed = 0f; return 0f; }
            var phone = cam.transform.position;
            var forward = Fighter.Flat(cam.transform.forward).normalized;
            // dashMoveW 也包含第三人稱轉向的世界補償；補償不能算成走路或衝刺。
            var virtualMove = dashMoveW - tpTurnMoveW;
            var step = Vector3.zero;
            if (heroHasMotion)
            {
                var physical = HeroTranslationStep(phone - heroLastPhone, (forward - heroLastForward) * TpArm);
                step = WorldFrame.DirToWorld(physical) + virtualMove - heroLastVirtualMove;
            }
            heroLastPhone = phone; heroLastForward = forward; heroLastVirtualMove = virtualMove; heroHasMotion = true;
            var velocity = Fighter.Flat(step) / dt;
            float rawSpeed = velocity.magnitude;
            // 停下後立即歸零，避免平滑殘值讓原地旋轉繼續踏步；忽略定位的細小抖動。
            if (rawSpeed < 0.12f) { heroSpeed = 0f; heroMoveW = Vector3.zero; return 0f; }
            heroSpeed = Mathf.Lerp(heroSpeed, rawSpeed, 1f - Mathf.Exp(-dt * 6f));
            heroMoveW = Vector3.Lerp(heroMoveW, velocity, 1f - Mathf.Exp(-dt * 10f));
            return heroSpeed < 0.45f ? 0f : heroSpeed;
        }
        /// <summary>角色現在要面對的方向（場地座標）：剛攻擊過＝準心的方向，否則＝手機面向</summary>
        Vector3 HeroFacing => Time.time < heroFaceUntil ? heroFaceDir : Fighter.Flat(Me.forward);

        // ---------------------------------------------------------------- 半透明的主角、腳底的判定圈
        /// <summary>主角的透明程度（0＝不透明、0.5＝一半的點看得穿）：使用者要求角色半透明，避免遮擋視線</summary>
        public const float HeroSee = 0.5f;
        GameObject heroRing; float heroSeeAt; MaterialPropertyBlock heroSeeBlock;
        static Material heroRingMat;

        /// <summary>
        /// 使用者要求：腳底要有「會被擊中的判定範圍」的綠圈。判定用的是角色的位置（Me.Feet）和身體半徑（bodyRadius），
        /// 圈就畫在那裡（模型會慢一點點跟上，圈才是真正的判定位置）。
        /// </summary>
        void UpdateHeroMarks(bool show)
        {
            if (!show) { if (heroRing) { Destroy(heroRing); heroRing = null; } return; }
            if (!heroRing)
            {
                heroRing = new GameObject("Hero hit ring");
                var lr = heroRing.AddComponent<LineRenderer>();
                if (!heroRingMat) heroRingMat = new Material(Shader.Find("Sprites/Default")) { name = "Hero hit ring" };
                lr.sharedMaterial = heroRingMat; lr.useWorldSpace = false; lr.loop = true;
                lr.startColor = lr.endColor = new Color(0.3f, 1f, 0.45f, 0.95f);
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; lr.receiveShadows = false;
                const int n = 40; lr.positionCount = n;
                for (int i = 0; i < n; i++) { float a = i * Mathf.PI * 2f / n; lr.SetPosition(i, new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a))); }
            }
            float r = Mathf.Max(0.2f, Me.bodyRadius);
            var ring = heroRing.GetComponent<LineRenderer>();
            ring.startWidth = ring.endWidth = 0.035f;
            heroRing.transform.position = WorldFrame.FromWorld(new Vector3(Me.Feet.x, 0.03f, Me.Feet.z));
            heroRing.transform.localScale = new Vector3(r, 1f, r);
            // 半透明：每 0.5 秒把主角身上所有零件（含剛換上的裝備）設一次
            if (selfRig && Time.time >= heroSeeAt)
            {
                heroSeeAt = Time.time + 0.5f;
                if (heroSeeBlock == null) heroSeeBlock = new MaterialPropertyBlock();
                foreach (var rd in selfRig.GetComponentsInChildren<Renderer>(true))
                {
                    rd.GetPropertyBlock(heroSeeBlock);
                    heroSeeBlock.SetFloat("_See", HeroSee);
                    rd.SetPropertyBlock(heroSeeBlock);
                }
            }
        }

        /// <summary>每幀：主角的 3D 模型跟著位置、面向、動作與即時裝備</summary>
        bool heroWasCharging; float heroLastHp = -1f;
        void UpdateSelfRig()
        {
            bool show = TpOn && Me != null;
            UpdateTpOcclusion(show);   // 場景擋住主角：變半透明（SoloBattle.TpOcclusion.cs）
            UpdateHeroMarks(show);   // 主角半透明、腳底的判定綠圈
            if (!show)
            {
                if (selfRig) { Destroy(selfRig.gameObject); selfRig = null; }
                heroWasCharging=false;
                heroLastHp = -1f; heroHasMotion = false; heroSpeed = 0f; heroMoveW = Vector3.zero; return;
            }
            var adv = Progress.Char(myClass).adv;
            float dt = Mathf.Max(1e-3f, Time.deltaTime);
            float speed = UpdateHeroMovement(dt);
            // Use the same articulated avatar as the equipment preview and network peers.
            if (string.IsNullOrEmpty(adv)) adv=null;
            if (selfRig && (selfRig.ClassId != myClass || selfRig.AdvancedId != adv)) { Destroy(selfRig.gameObject); selfRig = null; }
            if (!selfRig)
            {
                selfRig = CharacterRig.Create(myClass, adv);
                heroLastHp=-1f;
            }
            selfRig.SyncOutfit(Progress.Char(myClass).equipped);
            bool charging=Me.Alive && Me.charging!=null;
            if(heroWasCharging && !charging && Me.Alive && Time.time-heroCastAnimAt>.3f)selfRig.PlayCast();
            heroWasCharging=charging;
            if(heroLastHp>=0 && Me.hp<heroLastHp-.5f && Me.Alive)selfRig.PlayHit();
            heroLastHp=Me.hp;
            selfRig.Airborne=Me.airborneUntil>battle.now;
            // 角色照著手機動：位置＝手機前方 ThirdPersonDist 的那一點、高度＝手機真正的高度（蹲下就蹲、跳起來就跳），面向＝準心／手機的方向
            var heroFwd = WorldFrame.DirFromWorld(HeroFacing); heroFwd.y = 0f;
            if (heroFwd.sqrMagnitude < 1e-4f) heroFwd = Vector3.forward;
            heroFwd.Normalize();
            // 角色維持 HeroScale 的大小：手機的高度、站姿／蹲姿高度都照比例縮小再交給 DrivePhone（站直＝角色站直，蹲多深、跳多高照比例）
            float realStand = standH > 0.8f ? standH : 1.45f, heroK = CharacterRig.DriveEye * HeroScale / realStand;
            float floorY = WorldFrame.Marker.position.y;
            var heroPhone = WorldFrame.FromWorld(Me.Feet) + heroFwd * CharacterRig.PhoneReach;   // DrivePhone 會把腳放在手機後方 PhoneReach：先加回來，腳才剛好在角色的位置
            heroPhone.y = floorY + (cam.transform.position.y - floorY) * heroK;
            selfRig.DrivePhone(heroPhone, Quaternion.LookRotation(heroFwd, Vector3.up), realStand * heroK, (CrouchH > 0f ? CrouchH : realStand * 0.62f) * heroK, false, heroPhone);
            selfRig.SetDead(!Me.Alive);
            selfRig.Charge = Me.Alive && Me.charging != null ? Mathf.Clamp01((battle.now - Me.chargeStart) / Mathf.Max(0.3f, Me.charging.charge)) : 0f;
            selfRig.Guarding = Me.Alive && Me.crouching;
        }
    }
}

