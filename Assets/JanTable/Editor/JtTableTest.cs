// JanTable - a mahjong table for VRChat worlds
// Copyright (C) 2026 The JanTable Authors
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version, with the additional permission
// given in LICENSE-EXCEPTION.txt.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.
//
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UdonSharp;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.Udon;

namespace JanTable.EditorTools
{
    /// <summary>
    /// 卓のテスト（-batchmode -executeMethod JanTable.EditorTools.JtTableTest.Run -buildOut &lt;結果&gt;。-nographics なしで回す）。JtSceneBuild.Build の後に回す。
    /// 4 人がそろわないと始まらない卓なので、1 つのエディタ（1 人）では対局を始められない。そこで次の 3 つを確かめる。
    ///   1. シーンのコンポーネント: UdonSharpBehaviour の種類が卓のコンポーネントだけで、卓のコンポーネントの参照（UnityEngine.Object の public のフィールド）に null が無い。
    ///   2. 進行: シーンの MjGame（UdonSharp の C# の proxy）を、4 席とも GetOptions から乱数で選ぶ打ち手で -tblGames 半荘（既定 20）終局まで回す。
    ///      例外・停滞が無く、終局の点の合計が 100000 であること。
    ///   3. Play（ClientSim）: 数秒動かしても Udon のエラーが 0 件。「始める」（NetTable.RequestStart）を送っても、4 人そろわないので始まらない。
    /// 終了コード: 0 成功 / 1 例外・不合格 / 3 タイムアウト / 4 Udon のエラーあり
    /// </summary>
    [InitializeOnLoad]
    public static class JtTableTest
    {
        private const string KRun = "JtTT.Run", KStart = "JtTT.Start", KLog = "JtTT.Log", KStage = "JtTT.Stage", KT = "JtTT.T", KErr = "JtTT.Err", KFail = "JtTT.Fail";

        // 卓のコンポーネント（これ以外の UdonSharpBehaviour がシーンにあれば不合格）
        private static readonly HashSet<string> Allowed = new HashSet<string>
        {
            "MjAgari", "MjYaku", "MjCalls", "MjWall", "MjGame", "MjText", "MjTable", "MjTableInput", "MjTileView", "MjPanel", "MjHud",
            "MjHint", "MjSeat", "MjCutin", "MjGuide", "JtMode", "JtNetApi", "NetTable", "NetSeat", "NetLogChunk", "NetStartRequest",
            "WorldQualitySettings", // VRChat の SDK の VRCWorld のプレハブに入っている物
        };

        static JtTableTest()
        {
            if (!SessionState.GetBool(KRun, false)) return;
            Application.logMessageReceived += OnLog;
            EditorApplication.update += OnUpdate;
        }

        public static void Run()
        {
            EditorUtility.audioMasterMute = true;
            SessionState.SetString(KLog, "");
            SessionState.SetInt(KErr, 0);
            SessionState.SetInt(KFail, 0);
            try
            {
                EditorSceneManager.OpenScene(JtSceneBuild.ScenePath, OpenSceneMode.Single);
                CheckComponents();
                RunGames(Arg("-tblGames", 20));
            }
            catch (Exception e) { Append("[例外] " + e); Fail(); }
            if (SessionState.GetInt(KFail, 0) > 0) { Finish(1); return; }
            SessionState.SetBool(KRun, true);
            SessionState.SetFloat(KStart, (float)EditorApplication.timeSinceStartup);
            SessionState.SetInt(KStage, 0);
            SessionState.SetFloat(KT, 0);
            Application.logMessageReceived += OnLog;
            EditorApplication.update += OnUpdate;
            EditorApplication.isPlaying = true;
        }

        // ---- 1. シーンのコンポーネント ----
        private static void CheckComponents()
        {
            var all = UnityEngine.Object.FindObjectsOfType<UdonSharpBehaviour>(true);
            var count = new SortedDictionary<string, int>();
            int nulls = 0;
            foreach (var b in all)
            {
                string tn = b.GetType().Name;
                count[tn] = count.TryGetValue(tn, out int c) ? c + 1 : 1;
                if (!Allowed.Contains(tn)) { Append("[不合格] 卓の部品でない UdonSharpBehaviour: " + tn + "（" + b.gameObject.name + "）"); Fail(); }
                foreach (var f in b.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (f.IsDefined(typeof(NonSerializedAttribute), false)) continue;
                    if (f.Name == "mode" && tn == "NetTable") continue; // 省略可
                    if (f.Name == "startRequest" && tn == "NetTable") continue; // 省略可
                    object v = f.GetValue(b);
                    if (typeof(UnityEngine.Object).IsAssignableFrom(f.FieldType))
                    {
                        if (v == null || (v is UnityEngine.Object uo && uo == null)) { Append("[注意] つながっていない参照: " + tn + "." + f.Name + "（" + b.gameObject.name + "）"); nulls++; }
                    }
                    else if (f.FieldType.IsArray && typeof(UnityEngine.Object).IsAssignableFrom(f.FieldType.GetElementType()) && v is Array arr)
                    {
                        for (int i = 0; i < arr.Length; i++)
                        {
                            var e = arr.GetValue(i) as UnityEngine.Object;
                            if (e == null) { Append("[注意] つながっていない参照: " + tn + "." + f.Name + "[" + i + "]（" + b.gameObject.name + "）"); nulls++; break; }
                        }
                    }
                }
            }
            var sb = new StringBuilder("シーンの UdonSharpBehaviour: ");
            foreach (var kv in count) sb.Append(kv.Key).Append(' ').Append(kv.Value).Append("・");
            Append(sb.ToString());
            // 卓の進行に欠かせない参照（null なら不合格）
            var g = Find<MjGame>();
            var t = Find<MjTable>();
            var n = Find<NetTable>();
            if (g == null || g.wall == null || g.agari == null || g.yaku == null || g.calls == null) { Append("[不合格] MjGame の部品がつながっていない"); Fail(); }
            if (t == null || t.game == null || t.net == null || t.hud == null || t.panel == null) { Append("[不合格] MjTable の部品がつながっていない"); Fail(); }
            if (n == null || n.game == null || n.api == null || n.seats == null || n.seats.Length != 4 || n.chunks == null || n.chunks.Length == 0) { Append("[不合格] NetTable の部品がつながっていない"); Fail(); }
            Append("つながっていない参照（注意）: " + nulls + " 件");
        }

        private static T Find<T>() where T : UdonSharpBehaviour
        {
            var a = UnityEngine.Object.FindObjectsOfType<T>(true);
            return a.Length > 0 ? a[0] : null;
        }

        // ---- 2. 進行（エディタで proxy の C# を直接回す。シーンは保存しない） ----
        private static void RunGames(int games)
        {
            var g = Find<MjGame>();
            if (g == null) { Append("[不合格] MjGame が無い"); Fail(); return; }
            g.Init();
            g.splitTicks = false;
            g.autoProceed = false;
            var rng = new System.Random(12345);
            var counts = new int[34];
            int ended = 0, stalls = 0, badSum = 0, rons = 0, tsumos = 0, calls = 0;
            double t0 = EditorApplication.timeSinceStartup;
            for (int k = 0; k < games; k++)
            {
                g.ApplyRules(k % 3 == 0 ? 1 : 0);
                g.StartGame(1000 + k, k & 3);
                int guard = 0;
                while (g.phase != MjGame.P_GameEnd && guard < 200000)
                {
                    guard++;
                    if (g.phase == MjGame.P_RoundEnd) { g.ProceedToNextRound(); continue; }
                    bool acted = false;
                    for (int s = 0; s < 4 && !acted; s++)
                    {
                        if (!g.CanAct(s)) continue;
                        int cnt = g.GetOptions(s);
                        if (cnt <= 0) continue;
                        int pick = -1;
                        for (int i = 0; i < cnt; i++)
                        {
                            int ty = g.optType[i];
                            if ((ty == MjGame.A_Ron || ty == MjGame.A_Tsumo) && rng.NextDouble() < 0.9) { pick = i; break; }
                            if ((ty == MjGame.A_Pon || ty == MjGame.A_Chi || ty == MjGame.A_Minkan || ty == MjGame.A_Ankan || ty == MjGame.A_Kakan || ty == MjGame.A_Riichi) && rng.NextDouble() < 0.3) { pick = i; break; }
                        }
                        if (pick < 0)
                        {
                            // 打牌はつながりの弱い牌を優先して選ぶ（乱数だけだと和了がほとんど出ない）。応答待ちはパス
                            g.CountsOf(s, counts);
                            int passIdx = -1;
                            double best = double.MaxValue;
                            for (int i = 0; i < cnt; i++)
                            {
                                if (g.optType[i] == MjGame.A_Pass) passIdx = i;
                                if (g.optType[i] != MjGame.A_Discard) continue;
                                double v = (rng.NextDouble() < 0.2 ? 0 : Keep(counts, g.optArg[i] / 4)) + rng.NextDouble() * 0.1;
                                if (v < best) { best = v; pick = i; }
                            }
                            if (pick < 0) pick = passIdx >= 0 ? passIdx : rng.Next(cnt);
                        }
                        int type = g.optType[pick];
                        if (!g.SubmitAction(s, type, g.optArg[pick])) { Append("[不合格] 一覧にある操作が通らない（種 " + (1000 + k) + "・席 " + s + "・種類 " + type + "）"); Fail(); return; }
                        if (type == MjGame.A_Ron) rons++;
                        else if (type == MjGame.A_Tsumo) tsumos++;
                        else if (type == MjGame.A_Pon || type == MjGame.A_Chi || type == MjGame.A_Minkan) calls++;
                        acted = true;
                    }
                    if (!acted) { g.Tick(); if (!g.HasPendingSteps() && g.phase != MjGame.P_RoundEnd && g.phase != MjGame.P_GameEnd) { stalls++; break; } }
                }
                if (g.phase == MjGame.P_GameEnd)
                {
                    ended++;
                    int sum = 0;
                    for (int s = 0; s < 4; s++) sum += g.scores[s];
                    if (sum != 4 * MjGame.StartScore) badSum++;
                }
                else stalls++;
            }
            Append("進行: " + games + " 半荘のうち終局 " + ended + "・停滞 " + stalls + "・点の合計の食い違い " + badSum + "・ロン " + rons + "・ツモ " + tsumos + "・鳴き " + calls
                + "・役無しの和了 " + g.statBadWin + "（" + (EditorApplication.timeSinceStartup - t0).ToString("F1") + " 秒）");
            if (ended != games || stalls > 0 || badSum > 0 || g.statBadWin > 0 || rons == 0 || tsumos == 0) { Append("[不合格] 進行"); Fail(); }
        }

        // 牌を残したい度合い（同じ牌・近い数の牌があるほど高い）
        private static double Keep(int[] c, int k)
        {
            double v = (c[k] - 1) * 3.0;
            if (k < 27)
            {
                int n = k % 9;
                if (n >= 1 && c[k - 1] > 0) v += 1.5;
                if (n <= 7 && c[k + 1] > 0) v += 1.5;
                if (n >= 2 && c[k - 2] > 0) v += 0.7;
                if (n <= 6 && c[k + 2] > 0) v += 0.7;
                if (n == 0 || n == 8) v -= 0.3;
            }
            else v -= 0.5;
            return v;
        }

        // ---- 3. Play ----
        private static void OnLog(string c, string st, LogType t)
        {
            if (t != LogType.Error && t != LogType.Exception) return;
            // Unity エディタの Android の端末探しの例外は、このシーンの物ではないので数えない
            if (t == LogType.Exception && st != null && st.Contains("UnityEditor.Android.TargetScanWorker")) return;
            SessionState.SetInt(KErr, SessionState.GetInt(KErr, 0) + 1);
            if (SessionState.GetInt(KErr, 0) <= 20) Append("[エラー] " + c);
        }

        private static void OnUpdate()
        {
            try { Step(); }
            catch (Exception e) { Append("[例外] " + e); Fail(); Finish(1); }
        }

        private static UdonBehaviour U(string name)
        {
            var go = GameObject.Find(name);
            return go != null ? go.GetComponent<UdonBehaviour>() : null;
        }
        private static int I(UdonBehaviour u, string v) { var o = u.GetProgramVariable(v); return o is int i ? i : -999; }
        private static float Now => (float)EditorApplication.timeSinceStartup;

        private static void Step()
        {
            if (Now - SessionState.GetFloat(KStart, 0) > Arg("-tblTotalSec", 300)) { Append("タイムアウト（stage=" + SessionState.GetInt(KStage, 0) + "）"); Finish(3); return; }
            if (!EditorApplication.isPlaying) return;
            int stage = SessionState.GetInt(KStage, 0);
            float t0 = SessionState.GetFloat(KT, 0);
            if (t0 == 0) { SessionState.SetFloat(KT, Now); return; }
            var net = U("NetTable");
            if (net == null) { Append("[不合格] Play の中に NetTable が無い"); Fail(); Finish(1); return; }
            if (stage == 0)
            {
                if (Now - t0 < 8) return; // 同期が落ち着くまで（JtNetApi.NetworkSettled）と、表示が数フレーム回るまで
                Append("Play: 8 秒動かした（状態 " + I(net, "sState") + "）");
                net.SendCustomEvent("RequestStart");
                SessionState.SetInt(KStage, 1);
                SessionState.SetFloat(KT, Now);
                return;
            }
            if (stage == 1)
            {
                if (Now - t0 < 3) return;
                int st = I(net, "sState"), refused = I(net, "statStartRefused"), gameNo = I(net, "sGameNo");
                Append("「始める」の後: 状態 " + st + "・対局の番号 " + gameNo + "・人が足りなくて始めなかった回数 " + refused);
                if (st != NetTable.S_Lobby || gameNo != 0 || refused < 1) { Append("[不合格] 人が足りないのに始まった、または始めなかった記録が無い"); Fail(); }
                Finish(SessionState.GetInt(KFail, 0) > 0 ? 1 : 0);
            }
        }

        private static void Fail() => SessionState.SetInt(KFail, SessionState.GetInt(KFail, 0) + 1);
        private static void Append(string s) => SessionState.SetString(KLog, SessionState.GetString(KLog, "") + s + "\n");
        private static int Arg(string n, int d) { var a = JtBuild.GetArg(n); return int.TryParse(a, out int v) ? v : d; }

        private static void Finish(int code)
        {
            SessionState.SetBool(KRun, false);
            EditorApplication.update -= OnUpdate;
            int err = SessionState.GetInt(KErr, 0);
            if (code == 0 && err > 0) code = 4;
            Append("Udon・Unity のエラー: " + err + " 件・終了コード " + code);
            string outPath = JtBuild.GetArg("-buildOut");
            if (!string.IsNullOrEmpty(outPath)) File.WriteAllText(outPath, SessionState.GetString(KLog, ""), new UTF8Encoding(false));
            if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
            EditorApplication.Exit(code);
        }
    }
}
