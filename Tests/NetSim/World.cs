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

// シミュレーターの World: クライアント（プレイヤー）・オブジェクトの Owner・Manual 同期（RequestSerialization → 遅れて OnDeserialization）・ネットワークのイベント・抜ける・後から来る。
// VRChat に合わせた点:
//   - Owner でないクライアントの RequestSerialization は捨てる。Owner には自分の同期は届かない。
//   - 同じオブジェクトへの同期は送った順に届く（同じ送り手の間）。途中の状態は飛ばされることがある（まとめて最後だけ届く）。
//   - オブジェクトごとに届く遅れは別（卓とチャンクのオブジェクトの届く順は決まらない）。
//   - 抜けた人のオブジェクトは残った中でインスタンスに最も長く居る人（マスター）に移る。
//   - 後から来た人には各オブジェクトの最後に送られた状態が届く。
// 合わせていない点: Owner の移動は全員に同時に見える（実際は遅れ・取り合いがある）。帯域の制限・送れなかった場合は無い。
using System;
using System.Collections.Generic;
using System.Reflection;
using JanTable;
using UdonSharp;

public class NetSimClient
{
    public int pid;
    public bool alive = true;
    public MjGame game;
    public JtNetApi api;
    public NetTable table;
    public NetSeat[] seats;
    public NetLogChunk[] chunks;
    public NetStartRequest startReq;
    public UdonSharpBehaviour[] objs; // 0 卓・1〜4 席・5〜 チャンク・最後 「始める」のリクエスト
    // シミュレーターのプレイヤー
    public int wantSeat = -1;
    public bool idle;               // 何もしない（座ったまま操作しない）
    public bool lateJoiner;         // 対局の途中で来た人
    public double thinkUntil = -1;
    public int submits;
}

public class NetSimWorld
{
    public double now;
    public Random rng;
    public List<NetSimClient> clients = new List<NetSimClient>();
    public int nextPid = 1;
    public int chunkObjs = 32;
    public double minDelay = 0.05, maxDelay = 0.5;
    public double coalesceProb = 0.3;   // 届く時に、同じオブジェクトの新しい状態が待っていれば古い方を飛ばす確率
    public double eventLossProb = 0.1;  // ネットワークのイベントが届かない確率
    public double frameSkipProb = 0.05; // そのクライアントのフレームが遅れる確率
    public int serverMsBase = 2147483647 - 200000; // サーバーの時刻が途中で int の範囲を一周する
    public int rules = 0;
    public float roundEndSec = 0.3f, absentDelay = 0.5f, turnTimeMulti = 60f;
    public bool useSplit = true;
    public static int minPlayers = 0; // 0 は NetTable の既定のまま。テストが問題を検出できるかの確認用（引数 min3）

    Dictionary<int, int> owner = new Dictionary<int, int>();
    Dictionary<object, int> objIds = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
    Dictionary<int, object[]> lastSnap = new Dictionary<int, object[]>();
    HashSet<(NetSimClient, int)> requests = new HashSet<(NetSimClient, int)>();
    Dictionary<(int, int), double> lastAt = new Dictionary<(int, int), double>();
    long msgOrder;

    class Msg { public double at; public long order; public NetSimClient to; public int obj; public object[] snap; public string method; public int from; }
    List<Msg> inflight = new List<Msg>();

    static Dictionary<Type, FieldInfo[]> syncedFields = new Dictionary<Type, FieldInfo[]>();

    public NetSimWorld(int seed) { rng = new Random(seed); }

    static FieldInfo[] Synced(Type t)
    {
        if (syncedFields.TryGetValue(t, out var f)) return f;
        var list = new List<FieldInfo>();
        foreach (var fi in t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            if (fi.GetCustomAttribute<UdonSyncedAttribute>() != null) list.Add(fi);
        f = list.ToArray();
        syncedFields[t] = f;
        return f;
    }

    static object Copy(object v) { return v is int[] a ? (object)a.Clone() : v; }

    // ---------------- Owner ----------------
    public int ObjId(object b) { return objIds[b]; }
    public int OwnerOf(int obj) { return owner.TryGetValue(obj, out var p) ? p : 0; }
    public void SetOwner(int obj, int pid) { owner[obj] = pid; }
    public bool PlayerExists(int id) { foreach (var c in clients) if (c.alive && c.pid == id) return true; return false; }
    public NetSimClient Master() { NetSimClient m = null; foreach (var c in clients) if (c.alive && (m == null || c.pid < m.pid)) m = c; return m; }
    public NetSimClient ClientOf(int pid) { foreach (var c in clients) if (c.alive && c.pid == pid) return c; return null; }

    // ---------------- 組み立て ----------------
    static MjGame MakeGame()
    {
        var agari = new MjAgari();
        var yaku = new MjYaku { agari = agari };
        var calls = new MjCalls { agari = agari };
        var wall = new MjWall();
        return new MjGame { wall = wall, agari = agari, yaku = yaku, calls = calls };
    }

    public NetSimClient Join()
    {
        var c = new NetSimClient { pid = nextPid++ };
        c.game = MakeGame();
        c.api = new JtNetApi { world = this, client = c };
        c.table = new NetTable { game = c.game, api = c.api, roundEndSeconds = roundEndSec, absentActionDelay = absentDelay, turnTimeMulti = turnTimeMulti };
        c.table.defaultRules = rules; // mode（JtMode）は null のまま。卓の Owner が始めるときに defaultRules を写す
        c.table.useSplitTicks = useSplit;
        if (minPlayers > 0) c.table.minPlayersToStart = minPlayers;
        c.startReq = new NetStartRequest { api = c.api };
        c.table.startRequest = c.startReq;
        c.seats = new NetSeat[4];
        c.chunks = new NetLogChunk[chunkObjs];
        c.objs = new UdonSharpBehaviour[6 + chunkObjs];
        c.objs[5 + chunkObjs] = c.startReq;
        c.objs[0] = c.table;
        for (int s = 0; s < 4; s++) { c.seats[s] = new NetSeat { table = c.table, api = c.api, seatIndex = s }; c.objs[1 + s] = c.seats[s]; }
        for (int k = 0; k < chunkObjs; k++) { c.chunks[k] = new NetLogChunk { table = c.table }; c.objs[5 + k] = c.chunks[k]; }
        c.table.seats = c.seats;
        c.table.chunks = c.chunks;
        bool first = Master() == null;
        for (int i = 0; i < c.objs.Length; i++)
        {
            objIds[c.objs[i]] = i;
            int obj = i;
            c.objs[i].__onRequestSerialization = () => requests.Add((c, obj));
            if (first) owner[i] = c.pid;
        }
        clients.Add(c);
        // 後から来た人には各オブジェクトの最後の状態が届く
        foreach (var kv in lastSnap) Enqueue(c, kv.Key, kv.Value, null);
        return c;
    }

    /// <summary>抜ける。持っていたオブジェクトは master に移る。</summary>
    public void Leave(NetSimClient c)
    {
        c.alive = false;
        var m = Master();
        if (m == null) return;
        var keys = new List<int>(owner.Keys);
        foreach (var k in keys) if (owner[k] == c.pid) owner[k] = m.pid;
    }

    void Enqueue(NetSimClient to, int obj, object[] snap, string method, int from = 0)
    {
        double d = minDelay + rng.NextDouble() * (maxDelay - minDelay);
        double at = now + d;
        var key = (to.pid, obj);
        if (snap != null && lastAt.TryGetValue(key, out var prev) && at < prev) at = prev; // 同じオブジェクトは送った順に届く
        if (snap != null) lastAt[key] = at;
        inflight.Add(new Msg { at = at, order = msgOrder++, to = to, obj = obj, snap = snap, method = method, from = from });
    }

    public void SendEvent(NetSimClient from, int obj, string method)
    {
        if (rng.NextDouble() < eventLossProb) return;
        inflight.Add(new Msg { at = now + minDelay + rng.NextDouble() * (maxDelay - minDelay), order = msgOrder++, to = null, obj = obj, method = method });
    }

    // ---------------- 1 フレーム ----------------
    public void Frame(double dt, Action<NetSimClient> playerLogic)
    {
        Deliver();
        var order = new List<NetSimClient>();
        foreach (var c in clients) if (c.alive) order.Add(c);
        for (int i = order.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (order[i], order[j]) = (order[j], order[i]); }
        foreach (var c in order)
        {
            if (rng.NextDouble() < frameSkipProb) continue;
            c.table.NetStep();
            playerLogic?.Invoke(c);
        }
        Flush();
        now += dt;
    }

    void Flush()
    {
        foreach (var (c, obj) in requests)
        {
            if (!c.alive || OwnerOf(obj) != c.pid) continue; // Owner でなければ送れない
            var b = c.objs[obj];
            var fs = Synced(b.GetType());
            var snap = new object[fs.Length];
            for (int i = 0; i < fs.Length; i++) snap[i] = Copy(fs[i].GetValue(b));
            lastSnap[obj] = snap;
            foreach (var o in clients) if (o.alive && o != c) Enqueue(o, obj, snap, null, c.pid);
        }
        requests.Clear();
    }

    void Deliver()
    {
        var due = inflight.FindAll(m => m.at <= now);
        if (due.Count == 0) return;
        inflight.RemoveAll(m => m.at <= now);
        due.Sort((a, b) => a.at != b.at ? a.at.CompareTo(b.at) : a.order.CompareTo(b.order));
        for (int i = 0; i < due.Count; i++)
        {
            var m = due[i];
            if (m.method != null)
            {
                var oc = ClientOf(OwnerOf(m.obj));
                if (oc == null) continue;
                oc.objs[m.obj].GetType().GetMethod(m.method).Invoke(oc.objs[m.obj], null);
                continue;
            }
            if (!m.to.alive) continue;
            if (OwnerOf(m.obj) == m.to.pid) continue; // Owner には届かない
            bool newer = false;
            for (int j = i + 1; j < due.Count; j++) if (due[j].method == null && due[j].to == m.to && due[j].obj == m.obj) { newer = true; break; }
            if (newer && rng.NextDouble() < coalesceProb) continue;
            Apply(m.to, m.obj, m.snap);
        }
    }

    void Apply(NetSimClient to, int obj, object[] snap)
    {
        var b = to.objs[obj];
        var fs = Synced(b.GetType());
        for (int i = 0; i < fs.Length; i++) fs[i].SetValue(b, Copy(snap[i]));
        b.OnDeserialization();
    }
}
