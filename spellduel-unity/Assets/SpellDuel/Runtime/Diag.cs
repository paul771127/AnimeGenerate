using System;
using System.IO;
using System.Threading;
using UnityEngine;

namespace SpellDuel
{
    /// <summary>
    /// 卡住紀錄器（使用者回報：小關地圖的戰鬥準備頁整個畫面凍結，讀程式找不到原因）：
    ///   ・主執行緒每幀打一次卡（Beat）；背景執行緒發現 4 秒沒打卡＝卡住，把當時跑到哪一段（Mark）寫進檔案。
    ///     下次開遊戲時，畫面最上面顯示「上次卡住：…」20 秒（截圖給開發者）。
    ///   ・程式錯誤（Exception）：記下最後一個，畫面最上面顯示 15 秒；同一個錯誤一直發生會顯示次數。
    /// App 退到背景時不算卡住。
    /// </summary>
    public sealed class Diag : MonoBehaviour
    {
        /// <summary>現在跑到哪一段（各處自己設；每幀結束設回 idle）</summary>
        public static volatile string Mark = "idle";
        /// <summary>附帶的狀態（哪一關、準備步驟…）</summary>
        public static volatile string Context = "";

        static long lastBeat; static volatile bool paused, hangWritten;
        static string hangPath, lastHang, lastError; static int errorCount; static float errorAt = -99f, bootAt;
        static Thread watchdog;
        const double HangSeconds = 4.0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Init()
        {
            try
            {
                hangPath = Path.Combine(Application.persistentDataPath, "sd_hang.txt");
                if (File.Exists(hangPath)) { lastHang = File.ReadAllText(hangPath); File.Delete(hangPath); }
            }
            catch { }
            var go = new GameObject("SpellDuel Diag"); DontDestroyOnLoad(go); go.hideFlags = HideFlags.HideAndDontSave; go.AddComponent<Diag>();
            bootAt = Time.realtimeSinceStartup;
            Application.logMessageReceivedThreaded += OnLog;
            lastBeat = DateTime.UtcNow.Ticks;
            watchdog = new Thread(Watch) { IsBackground = true, Name = "SpellDuel watchdog" };
            watchdog.Start();
        }

        static void OnLog(string message, string stack, LogType type)
        {
            if (type != LogType.Exception) return;
            string first = "";
            if (!string.IsNullOrEmpty(stack)) { int nl = stack.IndexOf('\n'); first = nl > 0 ? stack.Substring(0, nl) : stack; }
            string text = message + (first.Length > 0 ? " @ " + first : "");
            if (text.Length > 260) text = text.Substring(0, 260);
            if (text == lastError) errorCount++; else { lastError = text; errorCount = 1; }
            errorAt = -1f;   // 主執行緒下一幀補上時間
        }

        static void Watch()
        {
            while (true)
            {
                Thread.Sleep(500);
                if (paused || hangWritten || hangPath == null) continue;
                double idle = (DateTime.UtcNow.Ticks - Interlocked.Read(ref lastBeat)) / (double)TimeSpan.TicksPerSecond;
                if (idle < HangSeconds) continue;
                hangWritten = true;
                try { File.WriteAllText(hangPath, $"{Mark}｜{Context}｜{DateTime.Now:MM-dd HH:mm:ss}" + (lastError != null ? $"｜最後的錯誤：{lastError}" : "")); } catch { }
            }
        }

        void Update()
        {
            Interlocked.Exchange(ref lastBeat, DateTime.UtcNow.Ticks);
            if (hangWritten)
            {
                // 又動了＝只是卡頓很久，不是卡死：紀錄留著（下次開遊戲會顯示），之後可以再記一次
                hangWritten = false;
            }
            if (errorAt < 0f && lastError != null) errorAt = Time.realtimeSinceStartup;
        }
        void LateUpdate() { Mark = "idle"; }
        void OnApplicationPause(bool p) { paused = p; Interlocked.Exchange(ref lastBeat, DateTime.UtcNow.Ticks); }
        void OnApplicationFocus(bool f) { Interlocked.Exchange(ref lastBeat, DateTime.UtcNow.Ticks); }

        void OnGUI()
        {
            float now = Time.realtimeSinceStartup;
            string text = null;
            if (lastHang != null && now - bootAt < 20f) text = "⚠ 上次卡住的位置（請截圖）：" + lastHang;
            else if (lastError != null && errorAt >= 0f && now - errorAt < 15f) text = $"⚠ 程式錯誤 ×{errorCount}（請截圖）：{lastError}";
            if (text == null) return;
            GUI.depth = -1000;
            int fs = Mathf.Max(12, Mathf.RoundToInt(Screen.height * 0.014f));
            var style = new GUIStyle(GUI.skin.label) { fontSize = fs, wordWrap = true, alignment = TextAnchor.UpperLeft };
            var r = new Rect(Screen.width * 0.04f, Screen.height * 0.06f, Screen.width * 0.92f, fs * 6f);
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.7f); GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = new Color(1f, 0.8f, 0.5f); GUI.Label(new Rect(r.x + 6, r.y + 4, r.width - 12, r.height - 8), text, style);
            GUI.color = old;
        }
    }
}
