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

// 局の進行（MjGame）のテスト。4 席とも人の操作（GetOptions の中から乱数で選ぶ打ち手）で半荘を進める。
//   dotnet run -c Release -- [半荘の数（既定 300）] [noron]
//   noron: 初心者卓で打ち手がロンを選ばない（テストが問題を検出できるかの確認用。初心者卓のロンが 0 回になって不合格になるはず）
//   tamper: 再生に入れる操作の記録の打牌を 1 件替える（テストが問題を検出できるかの確認用。再生の食い違いで不合格になるはず）
// 確かめること:
//   1) 例外なく終局する（止まらない）
//   2) 点の合計が保たれる（局の終わりごとに 点の合計 + 供託 = 100000、終局で 点の合計 = 100000・供託 0）
//   3) 同じシードと操作の記録（rec*）を別の MjGame に QueueAction で入れると、イベントの配列（ev*）と点が一致する（再生）
//   4) ロン・ツモ・リーチ・ポン・チー・カン・荒牌の流局・初心者卓のロンが、それぞれ 1 回以上起きる
using System;
using System.Collections.Generic;
using JanTable;

static class Program
{
    static int fail = 0;
    static List<string> failed = new List<string>();

    static void Check(bool ok, string name)
    {
        if (ok) return;
        fail++;
        if (failed.Count < 30) failed.Add(name);
        Console.WriteLine("  NG: " + name);
    }

    static MjGame Make(bool split)
    {
        var agari = new MjAgari();
        var yaku = new MjYaku { agari = agari };
        var calls = new MjCalls { agari = agari };
        var wall = new MjWall();
        var g = new MjGame { wall = wall, agari = agari, yaku = yaku, calls = calls };
        g.splitTicks = split;
        g.Init();
        return g;
    }

    // ---------------- 打ち手 ----------------

    // 手の中で牌の kind が「つながっている」度合い（低いほど切りやすい）
    static int[] cnt = new int[34];
    static double Keep(int k)
    {
        double v = (cnt[k] - 1) * 3.0;
        if (k < 27)
        {
            int n = k % 9;
            if (n >= 1 && cnt[k - 1] > 0) v += 1.5;
            if (n <= 7 && cnt[k + 1] > 0) v += 1.5;
            if (n >= 2 && cnt[k - 2] > 0) v += 0.7;
            if (n <= 6 && cnt[k + 2] > 0) v += 0.7;
            if (n == 0 || n == 8) v -= 0.3;
        }
        else v -= 0.5;
        return v;
    }

    // 操作を選ぶ。和了・カン・リーチは高い割合で、鳴きは少し、ほかは打牌（つながりの弱い牌ほど選びやすくする）・パス
    static void Choose(MjGame g, int seat, Random rng, bool noRon, out int type, out int arg)
    {
        int n = g.GetOptions(seat);
        type = MjGame.A_None; arg = -1;
        var discards = new List<int>();
        int passIdx = -1;
        var special = new List<int>();
        for (int i = 0; i < n; i++)
        {
            int t = g.optType[i];
            if (t == MjGame.A_Ron && noRon && g.beginnerRules) continue;
            if (t == MjGame.A_Discard) discards.Add(i);
            else if (t == MjGame.A_Pass) passIdx = i;
            else special.Add(i);
        }
        // 和了を最初に見る
        foreach (int i in special)
        {
            int t = g.optType[i];
            if ((t == MjGame.A_Ron || t == MjGame.A_Tsumo) && rng.NextDouble() < 0.95) { type = t; arg = g.optArg[i]; return; }
        }
        foreach (int i in special)
        {
            int t = g.optType[i];
            double p = 0;
            if (t == MjGame.A_Riichi) p = 0.5;
            else if (t == MjGame.A_Ankan || t == MjGame.A_Kakan || t == MjGame.A_Minkan) p = 0.6;
            else if (t == MjGame.A_Pon) p = 0.25;
            else if (t == MjGame.A_Chi) p = 0.15;
            else if (t == MjGame.A_Kyuushu) p = 0.3;
            if (rng.NextDouble() < p) { type = t; arg = g.optArg[i]; return; }
        }
        if (discards.Count > 0)
        {
            int pick;
            if (rng.NextDouble() < 0.2) pick = discards[rng.Next(discards.Count)];
            else
            {
                g.CountsOf(seat, cnt);
                pick = discards[0];
                double best = double.MaxValue;
                foreach (int i in discards)
                {
                    double v = Keep(g.optArg[i] / 4) + rng.NextDouble() * 0.1;
                    if (v < best) { best = v; pick = i; }
                }
            }
            type = MjGame.A_Discard; arg = g.optArg[pick]; return;
        }
        if (passIdx >= 0) { type = MjGame.A_Pass; arg = -1; return; }
        if (special.Count > 0) { int i = special[rng.Next(special.Count)]; type = g.optType[i]; arg = g.optArg[i]; }
    }

    // ---------------- カウンター ----------------
    static int cRon, cTsumo, cRiichi, cPon, cChi, cAnkan, cMinkan, cKakan, cRyuukyoku, cAbort, cBeginnerRon, cBeginnerGames, cSplitGames, cTobi;
    static int cExceptions, cStuck, cReplayed, cReplayMismatch, cSumNg;

    static int Run(int seed, int rules, bool split, bool noRon, out MjGame game)
    {
        var g = Make(split);
        game = g;
        g.ApplyRules(rules);
        var rng = new Random(seed * 31 + 7);
        g.StartGame(seed, seed & 3);
        int guard = 0;
        while (g.phase != MjGame.P_GameEnd)
        {
            if (++guard > 200000) { cStuck++; Console.WriteLine("  停滞: seed=" + seed + " phase=" + g.phase); return -1; }
            if (g.HasPendingSteps()) { g.Tick(); continue; }
            if (g.phase == MjGame.P_RoundEnd)
            {
                int sum = 0; for (int s = 0; s < 4; s++) sum += g.scores[s];
                if (sum + g.kyotaku * 1000 != 100000) { cSumNg++; Check(false, "局の終わりの点の合計 seed=" + seed + " sum=" + sum + " kyotaku=" + g.kyotaku); }
                g.ProceedToNextRound();
                continue;
            }
            bool any = false;
            for (int s = 0; s < 4; s++)
            {
                if (!g.IsWaitingFor(s)) continue;
                any = true;
                Choose(g, s, rng, noRon, out int t, out int a);
                bool ok = t != MjGame.A_None && g.SubmitAction(s, t, a);
                if (!ok) { Check(false, "選んだ操作が受け付けられない seed=" + seed + " seat=" + s + " type=" + t + " arg=" + a); g.SubmitDefaultAction(s); }
                break; // 1 つ入れたら状態を見直す
            }
            if (!any)
            {
                g.Tick();
                if (!g.HasPendingSteps() && g.phase != MjGame.P_GameEnd && g.phase != MjGame.P_RoundEnd)
                {
                    bool w = false; for (int s = 0; s < 4; s++) if (g.IsWaitingFor(s)) w = true;
                    if (!w) { cStuck++; Console.WriteLine("  誰の操作も待っていない: seed=" + seed + " phase=" + g.phase); return -1; }
                }
            }
        }
        return 0;
    }

    static void Count(MjGame g)
    {
        for (int i = 0; i < g.evCount; i++)
        {
            int t = g.evType[i];
            if (t == MjGame.E_Win) { if (g.evA[i] < 0) cTsumo++; else { cRon++; if (g.beginnerRules) cBeginnerRon++; } }
            else if (t == MjGame.E_Riichi) cRiichi++;
            else if (t == MjGame.E_Call)
            {
                int c = g.evA[i];
                if (c == MjCalls.C_Pon) cPon++;
                else if (c == MjCalls.C_Chi) cChi++;
                else if (c == MjCalls.C_Ankan) cAnkan++;
                else if (c == MjCalls.C_Minkan) cMinkan++;
                else if (c == MjCalls.C_Kakan) cKakan++;
            }
            else if (t == MjGame.E_Exhaustive) cRyuukyoku++;
            else if (t == MjGame.E_Abort) cAbort++;
            else if (t == MjGame.E_GameEnd && g.evA[i] == MjGame.End_Tobi) cTobi++;
        }
    }

    static bool Tamper = false, tampered = false;

    // rec の操作の記録を別の MjGame に入れて、同じ進行になるか
    static void Replay(MjGame src, int rules, bool split)
    {
        var r = Make(split);
        r.ApplyRules(rules);
        r.StartGame(src.gameSeed, src.startDealer);
        for (int i = 0; i < src.recCount; i++)
        {
            int a = src.recArg[i];
            // tamper: 操作の記録の中ほどの最初の打牌を、手の中の別の牌に替える（再生の比較が食い違いを見つけるかの確認用）
            if (Tamper && i >= src.recCount / 2 && src.recType[i] == MjGame.A_Discard && !tampered) { a = a ^ 4; tampered = true; }
            r.QueueAction(src.recSeat[i], src.recType[i], a);
        }
        tampered = false;
        int guard = 0;
        while ((r.QueuePending() > 0 || r.HasPendingSteps()) && guard < 200000) { r.Tick(); guard++; }
        cReplayed++;
        bool ok = r.queueRejected == 0 && r.phase == src.phase && r.evCount == src.evCount && r.recCount == src.recCount;
        for (int s = 0; s < 4 && ok; s++) if (r.scores[s] != src.scores[s]) ok = false;
        for (int i = 0; i < src.evCount && ok; i++)
        {
            if (r.evType[i] != src.evType[i] || r.evSeat[i] != src.evSeat[i] || r.evA[i] != src.evA[i] || r.evB[i] != src.evB[i] || r.evC[i] != src.evC[i] || r.evD[i] != src.evD[i]) ok = false;
        }
        if (!ok)
        {
            cReplayMismatch++;
            Check(false, "再生の食い違い seed=" + src.gameSeed + " rejected=" + r.queueRejected + " ev " + r.evCount + "/" + src.evCount + " rec " + r.recCount + "/" + src.recCount + " phase " + r.phase + "/" + src.phase);
        }
    }

    static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        int games = 300;
        bool noRon = false;
        foreach (var a in args)
        {
            if (a == "noron") noRon = true;
            else if (a == "tamper") Tamper = true;
            else if (int.TryParse(a, out int v)) games = v;
        }
        Console.WriteLine("半荘 " + games + "（初心者卓・splitTicks・東風戦を混ぜる）" + (noRon ? "・初心者卓でロンを選ばない打ち手" : ""));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < games; i++)
        {
            int seed = 1000 + i * 7;
            int rules = (i % 3 == 0 ? 1 : 0) | (i % 10 == 9 ? (MjGame.Len_Tonpu << 1) : 0);
            bool split = i % 4 == 1;
            if ((rules & 1) != 0) cBeginnerGames++;
            if (split) cSplitGames++;
            MjGame g = null;
            try
            {
                if (Run(seed, rules, split, noRon, out g) < 0) { Check(false, "終局しない seed=" + seed); continue; }
                int sum = 0; for (int s = 0; s < 4; s++) sum += g.scores[s];
                if (sum != 100000 || g.kyotaku != 0) { cSumNg++; Check(false, "終局の点の合計 seed=" + seed + " sum=" + sum + " kyotaku=" + g.kyotaku); }
                Check(g.statBadWin == 0, "役無しの和了 seed=" + seed);
                Count(g);
                Replay(g, rules, !split); // 分け方を変えても同じになるか
            }
            catch (Exception e)
            {
                cExceptions++;
                Check(false, "例外 seed=" + seed + ": " + e.GetType().Name + " " + e.Message);
                if (cExceptions <= 3) Console.WriteLine(e);
            }
        }
        Console.WriteLine("時間 " + sw.ElapsedMilliseconds + " ms");
        Console.WriteLine("半荘 " + games + "（初心者卓 " + cBeginnerGames + "・splitTicks " + cSplitGames + "）・再生 " + cReplayed + "（食い違い " + cReplayMismatch + "）・例外 " + cExceptions + "・停滞 " + cStuck + "・点の合計の食い違い " + cSumNg + "・トビ終了 " + cTobi);
        Console.WriteLine("回数: ロン " + cRon + "（初心者卓 " + cBeginnerRon + "）・ツモ " + cTsumo + "・リーチ " + cRiichi + "・ポン " + cPon + "・チー " + cChi
            + "・暗槓 " + cAnkan + "・明槓 " + cMinkan + "・加槓 " + cKakan + "・荒牌 " + cRyuukyoku + "・途中流局 " + cAbort);
        Check(cRon > 0, "ロンが 0 回");
        Check(cTsumo > 0, "ツモが 0 回");
        Check(cRiichi > 0, "リーチが 0 回");
        Check(cPon > 0, "ポンが 0 回");
        Check(cChi > 0, "チーが 0 回");
        Check(cAnkan + cMinkan + cKakan > 0, "カンが 0 回");
        Check(cRyuukyoku > 0, "荒牌の流局が 0 回");
        Check(cBeginnerRon > 0, "初心者卓のロンが 0 回");
        Console.WriteLine(fail == 0 ? "合格" : "不合格（" + fail + " 件）");
        foreach (var f in failed) Console.WriteLine("  失敗: " + f);
        return fail == 0 ? 0 : 1;
    }
}
