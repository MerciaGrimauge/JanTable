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

// 同期（Scripts/Net）のシミュレーター。4 席の卓を、複数のクライアントで同期する。
//   dotnet run -c Release -- [シナリオの名前 ...]（省略で全部）
// シナリオ:
//   a     4 人が座って始め、各人が操作して終局まで。全クライアント（見学者 1 人を含む）の rec・点・イベントが一致する
//   b     3 人だけだと始まらない（statStartRefused が増え、状態がロビーのまま）
//   c     対局の途中で卓の Owner（見学者）が抜けて交代しても続き、全員が一致して終局する
//   c2    対局の途中で卓の Owner（座っている人）が抜けて交代し、その席は既定の操作で進み、全員が一致して終局する
//   d     途中で 1 人が抜けた席は既定の操作で進み（statAbsentActs > 0）、終局まで行く
//   e     抜けた席に後から来た人が座ると（CanTakeSeat）、その人が続きを打てる（statSeatTaken > 0・その人の操作がログに入る）
//   e_early（名前を指定したときだけ）  e と同じだが、後から来た人が席の状態を受け取る前に座る
//   min3（ほかの名前と一緒に指定）  始めるのに要る人を 3 にする（テストが問題を検出できるかの確認用。b が不合格になるはず）
// どれかが不合格なら終了コード 1。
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
        failed.Add(name);
        Console.WriteLine("  NG: " + name);
    }

    static long EventHash(MjGame g)
    {
        long h = 1469598103934665603L;
        for (int e = 0; e < g.evCount; e++)
        {
            h = (h ^ g.evType[e]) * 1099511628211L;
            h = (h ^ g.evSeat[e]) * 1099511628211L;
            h = (h ^ g.evA[e]) * 1099511628211L;
            h = (h ^ g.evB[e]) * 1099511628211L;
            h = (h ^ g.evC[e]) * 1099511628211L;
            h = (h ^ g.evD[e]) * 1099511628211L;
        }
        return h;
    }

    // ---------------- シミュレーターのプレイヤー ----------------
    static double bogusProb = 0.03; // 不正な操作を送る確率（卓の Owner が捨てるはず）
    static bool earlySit = false;   // シナリオ e_early: 後から来た人が席の状態を受け取る前に座る

    static void Choose(MjGame g, int seat, Random rng, out int type, out int arg)
    {
        int n = g.GetOptions(seat);
        type = MjGame.A_None; arg = -1;
        if (n == 0) return;
        var plain = new List<int>();
        for (int i = 0; i < n; i++)
        {
            int t = g.optType[i];
            double p = 0;
            if (t == MjGame.A_Ron || t == MjGame.A_Tsumo) p = 0.9;
            else if (t == MjGame.A_Riichi) p = 0.5;
            else if (t == MjGame.A_Ankan || t == MjGame.A_Kakan || t == MjGame.A_Minkan) p = 0.5;
            else if (t == MjGame.A_Pon || t == MjGame.A_Chi) p = 0.2;
            else if (t == MjGame.A_Kyuushu) p = 0.3;
            else { plain.Add(i); continue; }
            if (rng.NextDouble() < p) { type = t; arg = g.optArg[i]; return; }
        }
        int k = plain.Count > 0 ? plain[rng.Next(plain.Count)] : rng.Next(n);
        // 打牌は、たいていつながりの弱い牌を選ぶ（和了が起きるように）
        if (g.optType[k] == MjGame.A_Discard && rng.NextDouble() < 0.8)
        {
            g.CountsOf(seat, cnt);
            double best = double.MaxValue;
            foreach (int i in plain)
            {
                if (g.optType[i] != MjGame.A_Discard) continue;
                double v = Keep(g.optArg[i] / 4) + rng.NextDouble() * 0.1;
                if (v < best) { best = v; k = i; }
            }
        }
        type = g.optType[k]; arg = g.optArg[k];
    }

    static int[] cnt = new int[34];
    static double Keep(int k)
    {
        double v = (cnt[k] - 1) * 3.0;
        if (k < 27)
        {
            int m = k % 9;
            if (m >= 1 && cnt[k - 1] > 0) v += 1.5;
            if (m <= 7 && cnt[k + 1] > 0) v += 1.5;
            if (m >= 2 && cnt[k - 2] > 0) v += 0.7;
            if (m <= 6 && cnt[k + 2] > 0) v += 0.7;
        }
        else v -= 0.5;
        return v;
    }

    static void Player(NetSimWorld w, NetSimClient c)
    {
        var t = c.table;
        // 後から来た人は、席の状態を受け取ってから座る（earlySit なら受け取る前でも座る）
        bool known = !c.lateJoiner || earlySit || c.seats[c.wantSeat < 0 ? 0 : c.wantSeat].IsKnown();
        if (c.wantSeat >= 0 && known && !c.seats[c.wantSeat].IsMine() && (t.CanChangeSeats() || t.CanTakeSeat(c.wantSeat))) t.SitLocal(c.wantSeat);
        if (t.GetState() != NetTable.S_Playing || c.idle) return;
        int s = t.LocalSeat();
        if (s < 0) return;
        if (!t.CanLocalSubmit(s) || c.seats[s].HasPending()) { c.thinkUntil = -1; return; }
        if (c.thinkUntil < 0) { c.thinkUntil = w.now + 0.05 + w.rng.NextDouble() * 0.4; return; }
        if (w.now < c.thinkUntil) return;
        c.thinkUntil = -1;
        Choose(c.game, s, w.rng, out int type, out int arg);
        if (type == MjGame.A_None) return;
        if (w.rng.NextDouble() < bogusProb) { type = MjGame.A_Discard; arg = 200; }
        if (t.Submit(s, type, arg)) c.submits++;
    }

    static NetSimClient Owner(NetSimWorld w) { foreach (var c in w.clients) if (c.alive && c.api.IsOwner(c.table)) return c; return null; }

    // ---------------- シナリオ ----------------
    class Sc
    {
        public string name;
        public int seed;
        public int rules = 0;          // bit 0 初心者卓・bit 1〜2 局の数
        public int seated = 4;         // 座る人の数
        public bool ownerSeated;       // 最初に入った人（卓の Owner）も座る（false なら見学者）
        public int ownerLeaveAt = -1;  // ログの件数がこれを超えたら、卓の Owner が抜ける
        public int seatLeaveAt = -1;   // ログの件数がこれを超えたら、座っている人（卓の Owner でない）が 1 人抜ける
        public double lateJoinAfter = -1; // 抜けてからこの秒数で、後から来た人がその席に座る
        public bool expectRefuse;
        public int maxFrames = 400000;
    }

    static void Run(Sc sc)
    {
        Console.WriteLine("場面 " + sc.name + "（種 " + sc.seed + "・rules " + sc.rules + "）");
        var w = new NetSimWorld(sc.seed) { rules = sc.rules };
        var cl = new List<NetSimClient>();
        // 0 番目が最初に入った人（卓の Owner）。ownerSeated なら席 0 に座る。座る人の後に見学者を 1 人置く
        int seatNo = 0;
        int total = sc.seated + 1;
        for (int i = 0; i < total; i++)
        {
            var c = w.Join();
            bool sit = sc.ownerSeated ? (i < sc.seated) : (i >= 1 && i <= sc.seated);
            c.wantSeat = sit ? seatNo++ : -1;
            cl.Add(c);
        }
        var firstOwner = cl[0];
        const double dt = 1.0 / 30;
        double lastReq = -10;
        bool ownerLeft = false, seatLeft = false;
        int leftSeat = -1;
        double leftAt = -1;
        NetSimClient late = null;
        int takeRec = -1, absentAtTake = -1;
        int frame = 0;
        bool ended = false;
        string err = null;
        for (; frame < sc.maxFrames; frame++)
        {
            w.Frame(dt, c => Player(w, c));
            var own = Owner(w);
            if (own == null) { err = "進行役が居ない"; break; }
            var t = own.table;
            // 始める（座っている人のうち卓の Owner でない人が、ロビーの間 2 秒ごとにリクエストを送る）
            if (t.GetState() != NetTable.S_Playing && t.GetGameNo() == 0 && w.now > 1.0 && w.now - lastReq > 2.0)
            {
                lastReq = w.now;
                foreach (var c in w.clients) if (c.alive && c != own && c.wantSeat >= 0) { c.table.RequestStart(); break; }
                if (sc.expectRefuse) own.table.RequestStart(); // 卓の Owner が自分で押す経路も見る
            }
            if (sc.expectRefuse)
            {
                if (w.now > 15.0) break;
                continue;
            }
            // 卓の Owner が抜ける
            if (!ownerLeft && sc.ownerLeaveAt >= 0 && t.GetState() == NetTable.S_Playing && own.game.recCount > sc.ownerLeaveAt
                && (own.game.phase == MjGame.P_Turn || own.game.phase == MjGame.P_Respond))
            {
                ownerLeft = true;
                Console.WriteLine("  進行役（" + own.pid + "・席 " + own.wantSeat + "）が抜けます（列 " + own.game.recCount + "）");
                if (own.wantSeat >= 0) { leftSeat = own.wantSeat; leftAt = w.now; }
                w.Leave(own);
                continue;
            }
            // 座っている人（卓の Owner でない）が抜ける
            if (!seatLeft && sc.seatLeaveAt >= 0 && t.GetState() == NetTable.S_Playing && own.game.recCount > sc.seatLeaveAt)
            {
                NetSimClient who = null;
                foreach (var c in w.clients) if (c.alive && c != own && c.wantSeat >= 0) { who = c; break; }
                seatLeft = true;
                leftSeat = who.wantSeat;
                leftAt = w.now;
                Console.WriteLine("  席 " + leftSeat + " の人（" + who.pid + "）が抜けます（列 " + own.game.recCount + "）");
                w.Leave(who);
            }
            // 後から来た人が抜けた席に座る
            if (late == null && sc.lateJoinAfter >= 0 && leftAt >= 0 && w.now >= leftAt + sc.lateJoinAfter)
            {
                late = w.Join();
                late.lateJoiner = true;
                late.wantSeat = leftSeat;
                Console.WriteLine("  後から来た人（" + late.pid + "）が席 " + leftSeat + " に座ります");
            }
            if (late != null && takeRec < 0 && t.statSeatTaken > 0)
            {
                takeRec = own.game.recCount;
                absentAtTake = t.statAbsentActs;
                Console.WriteLine("  席 " + leftSeat + " に座りました（列 " + takeRec + "・既定の操作 " + absentAtTake + " 回）");
            }
            // 終局: 卓の Owner が終わりにして、全員の MjGame がログに追いついた
            if (t.GetState() == NetTable.S_Ended)
            {
                bool all = true;
                foreach (var c in w.clients)
                    if (c.alive && (c.table.GetGameNo() != t.GetGameNo() || c.game.recCount != t.GetLogTotal() || c.game.phase != MjGame.P_GameEnd || c.table.GetState() != NetTable.S_Ended)) all = false;
                if (all) { ended = true; break; }
            }
        }
        var o = Owner(w);
        if (sc.expectRefuse)
        {
            int refused = o.table.statStartRefused;
            Console.WriteLine("  状態 " + o.table.GetState() + "・対局の番号 " + o.table.GetGameNo() + "・始めなかった " + refused + " 回・CanStart " + o.table.CanStart() + "・座っている人 " + o.table.SeatedCount());
            Check(o.table.GetState() == NetTable.S_Lobby && o.table.GetGameNo() == 0, sc.name + ": 3 人で始まってしまった");
            Check(refused > 0, sc.name + ": statStartRefused が増えていない");
            Check(!o.table.CanStart(), sc.name + ": CanStart が true");
            return;
        }
        Console.WriteLine("  " + (ended ? "終局" : "終局せず") + "・模擬の時間 " + w.now.ToString("F0") + " 秒・フレーム " + frame + (err != null ? "・" + err : ""));
        Check(err == null, sc.name + ": " + err);
        Check(ended, sc.name + ": 終局しない（フレームの上限）");
        if (!ended) return;
        // 全クライアントの一致
        var g0 = o.game;
        long h0 = EventHash(g0);
        int alive = 0;
        foreach (var c in w.clients)
        {
            if (!c.alive) continue;
            alive++;
            var g = c.game;
            bool same = g.recCount == g0.recCount && EventHash(g) == h0 && g.queueRejected == 0;
            for (int i = 0; i < g0.recCount && same; i++) if (g.recSeat[i] != g0.recSeat[i] || g.recType[i] != g0.recType[i] || g.recArg[i] != g0.recArg[i]) same = false;
            for (int s = 0; s < 4 && same; s++) if (g.scores[s] != g0.scores[s]) same = false;
            Check(same, sc.name + ": クライアント " + c.pid + " が進行役と一致しない（rec " + g.recCount + "/" + g0.recCount + "・rejected " + g.queueRejected + "）");
        }
        int sum = 0; for (int s = 0; s < 4; s++) sum += g0.scores[s];
        Check(sum == 100000, sc.name + ": 点の合計 " + sum);
        int wins = 0; for (int e = 0; e < g0.evCount; e++) if (g0.evType[e] == MjGame.E_Win) wins++;
        int takeovers = 0, resync = 0, accepted = 0, rejected = 0, timeouts = 0;
        foreach (var c in w.clients) { takeovers += c.table.statTakeovers; resync += c.table.statResync; accepted += c.table.statAccepted; rejected += c.table.statRejected; timeouts += c.table.statTimeouts; }
        Console.WriteLine("  一致したクライアント " + alive + "・列 " + g0.recCount + "・和了 " + wins + "・終局の理由 " + g0.endReason + "・点 " + string.Join("/", g0.scores)
            + "・受け付け " + accepted + "・捨てた " + rejected + "・進行役になった回数 " + takeovers + "・作り直し " + resync + "・時間切れ " + timeouts
            + "・抜けた席の既定の操作 " + o.table.statAbsentActs + "・空いた席に座った " + o.table.statSeatTaken);
        Check(g0.endReason == MjGame.End_Normal || g0.endReason == MjGame.End_Tobi || g0.endReason == MjGame.End_AgariYame, sc.name + ": 終局の理由 " + g0.endReason);
        if (sc.ownerLeaveAt >= 0)
        {
            Check(ownerLeft, sc.name + ": 進行役が抜けていない");
            Check(o != firstOwner && o.table.statTakeovers > 0, sc.name + ": 進行役が交代していない");
        }
        if (leftSeat >= 0 && sc.lateJoinAfter < 0)
        {
            Check(o.table.statAbsentActs > 0, sc.name + ": 抜けた席の既定の操作が 0 回");
            Check(o.table.GetSeatPlayer(leftSeat) == 0, sc.name + ": 抜けた席の人が 0 になっていない");
        }
        if (sc.lateJoinAfter >= 0)
        {
            Check(late != null, sc.name + ": 後から来た人が居ない");
            Check(o.table.statSeatTaken > 0, sc.name + ": statSeatTaken が 0");
            Check(late != null && o.table.GetSeatPlayer(leftSeat) == late.pid, sc.name + ": 抜けた席の人が後から来た人になっていない");
            int seatActs = 0;
            if (takeRec >= 0) for (int i = takeRec; i < g0.recCount; i++) if (g0.recSeat[i] == leftSeat && g0.recType[i] != MjGame.A_Proceed) seatActs++;
            Console.WriteLine("  後から来た人の送信 " + (late != null ? late.submits : 0) + "・座った後のその席の操作 " + seatActs + "・座った後の既定の操作 " + (o.table.statAbsentActs - absentAtTake));
            if (late != null && o.table.statSeatTaken == 0)
            {
                var fv = typeof(NetSeat).GetField("aVer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Console.WriteLine("  調べ: 後から来た人の席の物 IsMine " + late.seats[leftSeat].IsMine() + "・版 " + fv.GetValue(late.seats[leftSeat])
                    + " / 進行役の側の席の人 " + o.seats[leftSeat].GetOccupant() + "・版 " + fv.GetValue(o.seats[leftSeat]));
            }
            Check(late != null && late.submits > 0, sc.name + ": 後から来た人が操作を送っていない");
            Check(seatActs > 0, sc.name + ": 座った後にその席の操作が列に入っていない");
            Check(absentAtTake >= 0 && o.table.statAbsentActs == absentAtTake, sc.name + ": 座った後も既定の操作が入った");
            Check(absentAtTake > 0, sc.name + ": 座る前に既定の操作が入っていない（抜けた席の扱いを通っていない）");
        }
    }

    static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var all = new List<Sc>
        {
            new Sc { name = "a", seed = 11, rules = 0 },
            new Sc { name = "a1", seed = 12, rules = 1 },
            new Sc { name = "b", seed = 21, seated = 3, expectRefuse = true },
            new Sc { name = "c", seed = 31, rules = 2, ownerLeaveAt = 120 },
            new Sc { name = "c2", seed = 32, rules = 2, ownerSeated = true, ownerLeaveAt = 120 },
            new Sc { name = "d", seed = 41, rules = 2, seatLeaveAt = 100 },
            new Sc { name = "e", seed = 51, rules = 2, seatLeaveAt = 100, lateJoinAfter = 20.0 },
        };
        // e_early は既定では回さない（名前を指定したときだけ）。後から来た人が席の状態を受け取る前に座る
        var early = new Sc { name = "e_early", seed = 51, rules = 2, seatLeaveAt = 100, lateJoinAfter = 20.0 };
        var want = new HashSet<string>(args);
        if (want.Contains("e_early")) all.Add(early);
        // min3: 始めるのに要る人を 3 にする（テストが問題を検出できるかの確認用。シナリオ b が不合格になるはず）
        if (want.Remove("min3")) NetSimWorld.minPlayers = 3;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (var sc in all)
        {
            if (want.Count > 0 && !want.Contains(sc.name)) continue;
            earlySit = sc == early;
            try { Run(sc); }
            catch (Exception e) { Check(false, sc.name + ": 例外 " + e.GetType().Name + " " + e.Message); Console.WriteLine(e); }
        }
        Console.WriteLine("時間 " + sw.ElapsedMilliseconds + " ms");
        Console.WriteLine(fail == 0 ? "合格" : "不合格（" + fail + " 件）");
        foreach (var f in failed) Console.WriteLine("  失敗: " + f);
        return fail == 0 ? 0 : 1;
    }
}
