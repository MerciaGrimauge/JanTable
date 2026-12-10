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

using UdonSharp;
using UnityEngine;

namespace JanTable
{
    /// <summary>
    /// 卓の本体。イベントの配列を読んで、変わった時だけ表示を更新する。
    /// 進行（Tick・次の局・StartGame）は net（Scripts/Net の NetTable）に任せ、ここは表示と入力の受け付けだけ。
    /// 効果音もここで鳴らす（表示だけ。同期のログには入らない）。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MjTable : UdonSharpBehaviour
    {
        public MjGame game;
        public NetTable net;                // 同期（必須）
        public MjTableInput input;
        public MjTileView tiles;
        public MjPanel panel;
        public MjHud hud;
        public MjText text;
        public MjHint hint;
        public MjCutin cutin;               // 上がりのカットイン（無ければ出さない）
        public JtMode mode;                 // 卓のモード（ふつうの卓・初心者卓）
        public MjSeat[] seats;
        public int maxEventsPerFrame = 3;   // 1 フレームに読むイベントの上限（残りは次のフレーム）
        public float startLockSec = 2f;     // 席を移った直後は「始める」を押せない（席の同期が落ち着くまで）
        // 効果音（3D。卓の中央から鳴らす）
        public AudioSource sfx;
        public AudioClip[] clipClick;       // 打牌 3 種
        public AudioClip clipShuffle;
        public AudioClip clipRiichi;
        public AudioClip clipAgari;
        public AudioClip clipTurn;

        [System.NonSerialized] public int localSeat = -1;
        [System.NonSerialized] public int revealMask;
        [System.NonSerialized] public int frames;
        [System.NonSerialized] public int reasonCount;     // 確認用: 上がれない理由を出した数
        [System.NonSerialized] public string lastReason = "";
        [System.NonSerialized] public bool dbgTiming;  // 確認用: Update の中の段階ごとの時間を dbgMs に残す（計測用）
        [System.NonSerialized] public float[] dbgMs = new float[12]; // 0 進行 1 イベント 2 牌 3 ネームプレート・パネル 4 パネル／牌の続き 5 panel.Tick 6 hud.Tick（イベントの内: 8 半荘の始め 9 局の結果のパネルの始め 10 見出しと音）
        [System.NonSerialized] public int prewarm;   // ロビーの下準備の段階（MjHud.PrewarmStep と効果音）。済めば 99
        [System.NonSerialized] bool uiPending;
        [System.NonSerialized] int evRead;
        [System.NonSerialized] int lastEpoch = -1;
        [System.NonSerialized] float roundEndTime;
        [System.NonSerialized] float seatChangeTime = -100f;
        [System.NonSerialized] bool lockShown;
        [System.NonSerialized] bool dirty;
        [System.NonSerialized] bool lastCanSubmit;
        [System.NonSerialized] int clickN;
        [System.NonSerialized] bool inited;

        void Start() { EnsureInit(); }

        public void EnsureInit()
        {
            if (inited) return;
            inited = true;
            text.Init();
            game.autoProceed = false;
            game.Init();
            tiles.Init();
            panel.Init();
            hud.Init();
            dirty = true;
        }

        public void MarkDirty() { dirty = true; }

        public bool Running()
        {
            if (net != null) return !net.CanChangeSeats();
            int ph = game.phase;
            return ph != MjGame.P_Idle && ph != MjGame.P_GameEnd;
        }

        /// <summary>その席に座れるか（対局の前・後はどこでも。対局中は自分の席か、抜けた人の空いた席）。</summary>
        public bool CanSit(int seat)
        {
            if (!Running()) return true;
            if (seat == localSeat) return true;
            return net != null && net.CanTakeSeat(seat);
        }

        /// <summary>今その席の操作を出せるか（パネルのボタンを押せるか）。</summary>
        public bool CanSubmit(int seat)
        {
            if (seat < 0 || net == null) return false;
            return net.CanLocalSubmit(seat) && !net.seats[seat].HasPending();
        }

        /// <summary>演出（音など）を省く間（後から来た・作り直し中）。</summary>
        public bool CatchingUp() { return net != null && net.IsCatchingUp(); }

        /// <summary>席を移った直後（startLockSec の間）は「始める」を押せない。</summary>
        public bool StartLocked() { return Time.time - seatChangeTime < startLockSec; }

        /// <summary>「始める」を押せるか（対局中でなく、4 人そろっていて、席を移った直後でない）。</summary>
        public bool CanStart()
        {
            if (net == null || StartLocked()) return false;
            return net.CanStart();
        }

        /// <summary>今座っている人の数（同期が無ければ 0）。</summary>
        public int SeatedCount() { return net != null ? net.SeatedCount() : 0; }

        /// <summary>始めるのに要る人数。</summary>
        public int PlayersToStart() { return net != null ? net.minPlayersToStart : 4; }

        /// <summary>局の結果の、次の局までの残り秒（分からなければ -1）。</summary>
        public float ResultSecondsLeft()
        {
            if (game.phase != MjGame.P_RoundEnd || net == null) return -1f;
            if (SoloWait()) return -1f; // 押すまで待つので秒数は出さない
            float left = net.roundEndSeconds - (Time.time - roundEndTime);
            return left < 0f ? 0f : left;
        }

        public void OnLocalSit(int seat)
        {
            if (net == null) return;
            if (!net.CanChangeSeats())
            {
                // 対局中は立った自分の席に座り直すか、抜けた人の空いた席に座るときだけ
                if (net.CanTakeSeat(seat) && net.SitLocal(seat)) { standAtLocal = -1f; dirty = true; }
                return;
            }
            net.StandOtherSeats(seat);
            net.SitLocal(seat);
            seatChangeTime = Time.time;
            dirty = true;
        }

        public void OnLocalStand(int seat)
        {
            if (net == null) return;
            // 対局中に立つと、standGraceSec の後にその席は抜けた席になる（既定の操作で進む）。その間に座り直せば続ける
            if (Running() && net.CanTakeSeat(seat)) standAtLocal = Time.time;
            net.StandLocal();
            if (!Running()) seatChangeTime = Time.time;
            dirty = true;
        }

        /// <summary>「始める」ボタン。4 人そろっていれば、卓の Owner（NetTable の Owner）に、半荘を始めるようリクエストを送る。</summary>
        public void StartGame()
        {
            EnsureInit();
            if (!CanStart()) { dirty = true; return; }
            net.RequestStart();
        }

        void ResetView()
        {
            evRead = 0;
            revealMask = 0;
            hud.ResultClear();
            panel.ResetHanchan();
            dirty = true;
        }

        /// <summary>
        /// 卓の人が 1 人のときだけ、局の結果で「次の局へ」を押すまで待つ。
        /// 待つかは NetTable が決める（IsWaitingProceed。卓の Owner でない 1 人でも RequestProceed で届く）。
        /// </summary>
        public bool SoloWait()
        {
            return net != null && net.IsWaitingProceed();
        }

        /// <summary>今「次の局へ」を押せるか（自分がその 1 人で、前のリクエストが受け取られた後）。</summary>
        public bool CanPressNext()
        {
            return net != null && net.CanRequestProceed();
        }

        [System.NonSerialized] public int nextPressed;   // 確認用: 「次の局へ」を押した数
        [System.NonSerialized] bool lastSoloWait;
        [System.NonSerialized] bool lastCutinOn;
        [System.NonSerialized] float standAtLocal = -1f;
        [System.NonSerialized] int lastGraceSec = -1;
        [System.NonSerialized] int lastSeated = -1;

        /// <summary>対局中に立った自分が、座り直せば続けられる残りの秒数（切り上げ）。当てはまらなければ -1。MjHud が中央のパネルに出す。</summary>
        public int StandGraceLeft()
        {
            if (net == null || standAtLocal < 0f || !Running()) return -1;
            if (localSeat < 0 || net.seats[localSeat].IsMine()) return -1;
            float left = net.standGraceSec - (Time.time - standAtLocal);
            if (left <= 0f) return -1;
            return (int)Mathf.Ceil(left);
        }

        /// <summary>「次の局へ」ボタン。1 人で待っているときだけ効く。</summary>
        public void NextRound()
        {
            if (game.phase != MjGame.P_RoundEnd || net == null) return;
            // 卓の Owner にリクエストを送る（卓の Owner が受け取って A_Proceed をログに積む）
            if (net.RequestProceed()) nextPressed++;
            dirty = true;
        }

        void Update()
        {
            if (!inited) return;
            frames++;
            bool tm = dbgTiming;
            float tq = 0f;
            if (tm) { for (int k = 0; k < 12; k++) dbgMs[k] = 0f; tq = Time.realtimeSinceStartup * 1000f; }
            int ph = game.phase;
            if (net != null)
            {
                int ls = net.LocalSeat();
                if (ls != localSeat) { localSeat = ls; seatChangeTime = Time.time; dirty = true; }
                if (net.viewEpoch != lastEpoch) { lastEpoch = net.viewEpoch; ResetView(); }
                // 座っている人の数が変わったら描き直す（「始める」を押せるかと、足りない人数の表示）
                if (!Running())
                {
                    int sc = net.SeatedCount();
                    if (sc != lastSeated) { lastSeated = sc; dirty = true; }
                }
            }
            if (prewarm < 99 && frames >= 10) Prewarm(ph);
            if (tm) tq = DbgLap(0, tq);
            if (game.evCount != evRead) ReadEvents();
            if (tm) tq = DbgLap(1, tq);
            bool cs = CanSubmit(localSeat);
            if (cs != lastCanSubmit)
            {
                lastCanSubmit = cs;
                dirty = true;
                // 自分の番の小さな音（ツモの後の打牌の番だけ）
                if (cs && !CatchingUp() && game.phase == MjGame.P_Turn && game.turnSeat == localSeat) Play(clipTurn, 0.5f);
            }
            // 「次の局へ」を待つかが変わったら描き直す（NetTable の判定はイベントと別のフレームで変わる）
            bool sw = SoloWait();
            if (sw != lastSoloWait) { lastSoloWait = sw; dirty = true; }
            bool lk = StartLocked();
            if (lk != lockShown) { lockShown = lk; dirty = true; }
            // カットインが出た・消えたら描き直す（MjHud はカットインの間は結果のパネルを出さないので、消えたときに描き直さないとパネルが出ないままになる）
            bool cuOn = cutin != null && cutin.IsShowing();
            if (cuOn != lastCutinOn) { lastCutinOn = cuOn; dirty = true; }
            int gl = StandGraceLeft();
            if (gl != lastGraceSec) { lastGraceSec = gl; dirty = true; }
            if (dirty)
            {
                dirty = false;
                int hi = -1;
                // 対象の捨て牌（自分がポン・チー・ロンを聞かれている牌）を河の上で持ち上げて光らせる
                if (game.phase == MjGame.P_Respond && cs) hi = game.respTileId;
                tiles.hiId = hi;
                tiles.Refresh(localSeat, game.phase == MjGame.P_RoundEnd || game.phase == MjGame.P_GameEnd ? revealMask : 0);
                if (tm) tq = DbgLap(2, tq);
                // ネームプレート・パネル（MjHud）は軽いので毎回描き直す
                hud.Refresh();
                if (tm) tq = DbgLap(3, tq);
                // パネルの描き直しはイベントを読んだフレームでは行わず次のフレームへ回す（NetTable の再生と重なると重いため）
                uiPending = true;
            }
            else if (uiPending) { uiPending = false; panel.Refresh(); hud.RefreshPanelLine(); }
            else tiles.ApplyMore(); // 前のフレームで動かし切れなかった牌の続き
            if (tm) tq = DbgLap(4, tq);
            panel.Tick();
            if (tm) tq = DbgLap(5, tq);
            hud.Tick();
            if (tm) DbgLap(6, tq);
        }

        // 確認用: 段階 i の時間を残し、今の時刻を返す（dbgTiming のときだけ呼ぶ）
        float DbgLap(int i, float t0)
        {
            float t1 = Time.realtimeSinceStartup * 1000f;
            dbgMs[i] = t1 - t0;
            return t1;
        }

        // ---- 効果音 ----
        /// <summary>
        /// ロビーの間に、対局で初めて使う表示と効果音を 1 フレームに 1 段階ずつ使っておく（初めて使うフレームだけが重いため）。
        /// 対局が先に始まったら、そこでやめる（下準備が無くても動きは同じ。最初の 1 回が重いだけ）。
        /// </summary>
        void Prewarm(int ph)
        {
            if (ph != MjGame.P_Idle) { if (prewarm < 4) hud.PrewarmStep(3); prewarm = 99; return; }
            if (prewarm < 4)
            {
                if (!hud.PrewarmStep(prewarm)) prewarm = 4; else prewarm++;
                return;
            }
            // 効果音は音量 0 で 1 回ずつ鳴らす
            if (sfx != null)
            {
                if (clipShuffle != null) sfx.PlayOneShot(clipShuffle, 0f);
                if (clipRiichi != null) sfx.PlayOneShot(clipRiichi, 0f);
                if (clipAgari != null) sfx.PlayOneShot(clipAgari, 0f);
                if (clipTurn != null) sfx.PlayOneShot(clipTurn, 0f);
                if (clipClick != null) for (int i = 0; i < clipClick.Length; i++) if (clipClick[i] != null) sfx.PlayOneShot(clipClick[i], 0f);
            }
            prewarm = 99;
        }

        void Play(AudioClip c, float vol)
        {
            if (sfx == null || c == null) return;
            sfx.PlayOneShot(c, vol);
        }

        void ReadEvents()
        {
            if (game.evCount < evRead) { evRead = 0; hud.ResultClear(); }
            int end = game.evCount;
            bool quiet = CatchingUp();
            // 1 フレームに読むイベントの数に上限（和了の結果のように一度に 7 個ほど来るフレームが重いため）。キャッチアップ中は多めに
            // 溜まったイベントが多い（再生・作り直しの直後など）ときも多めに読んで、盤面との食い違いを早く無くす
            int cap = (quiet || end - evRead > 16) ? 64 : maxEventsPerFrame;
            if (cap > 0 && end - evRead > cap) end = evRead + cap;
            int me = localSeat >= 0 && localSeat < 4 ? localSeat : -1;
            int lastDisc = -1;
            for (int i = evRead; i < end; i++)
            {
                int t = game.evType[i];
                int s = game.evSeat[i];
                int a = game.evA[i], b = game.evB[i], c = game.evC[i], d = game.evD[i];
                float tq = dbgTiming ? Time.realtimeSinceStartup * 1000f : 0f;
                if (t == MjGame.E_GameStart) { panel.ResetHanchan(); hud.ResetNotes(); if (dbgTiming) DbgLap(8, tq); }
                else if (t == MjGame.E_RoundStart)
                {
                    hud.ResultRoundStart(c);
                    if (dbgTiming) tq = DbgLap(9, tq);
                    revealMask = 0;
                    if (!quiet)
                    {
                        hud.ShowBanner(text.RoundName(a));
                        Play(clipShuffle, 0.45f);
                        if (dbgTiming) DbgLap(10, tq);
                    }
                }
                else if (t == MjGame.E_Discard)
                {
                    lastDisc = i;
                    if (!quiet && clipClick != null && clipClick.Length > 0) { Play(clipClick[clickN % clipClick.Length], 0.55f); clickN++; }
                }
                else if (t == MjGame.E_Riichi)
                {
                    hud.ResultRiichi();
                    if (!quiet) Play(clipRiichi, 0.5f);
                }
                else if (t == MjGame.E_Win)
                {
                    // 上がりのバー（2 人同時のロンは先の 1 人）
                    if (!quiet && cutin != null && !cutin.IsShowing()) cutin.ShowPlain(a < 0, hud.SeatName(s));
                    if (!quiet) Play(clipAgari, 0.5f);
                    revealMask |= 1 << s;
                    hud.ResultWin(s, a, c);
                    hud.ResultWinHand(s, b);
                }
                else if (t == MjGame.E_Yaku) hud.ResultYaku(a, b);
                else if (t == MjGame.E_WinDetail) hud.ResultDetail(a, d);
                else if (t == MjGame.E_Score) hud.ResultScore(s, a, b, c);
                else if (t == MjGame.E_Exhaustive) { revealMask |= a; hud.ResultDraw(a); }
                else if (t == MjGame.E_Nagashi) { revealMask |= 1 << s; hud.ResultNagashi(s); }
                else if (t == MjGame.E_Pao) hud.ResultPao(s, a);
                else if (t == MjGame.E_ChiLost)
                {
                    // 本人の画面だけ（ほかの人には出さない。手の内が漏れるため）
                    if (!quiet && s == me) { lastReason = b == MjGame.A_Ron ? MjText.ReasonChiLostRon : MjText.ReasonChiLostPon; reasonCount++; panel.ShowReason(lastReason, ""); }
                }
                else if (t == MjGame.E_Atamahane)
                {
                    hud.ResultAtamahane(s);
                    if (!quiet && s == me) { lastReason = MjText.ReasonAtamahane; reasonCount++; panel.ShowReason(lastReason, ""); }
                }
                else if (t == MjGame.E_Abort)
                {
                    // 手を開くのは九種九牌の宣言者だけ
                    if (a == MjGame.Abort_Kyuushu || a <= 0) revealMask |= 1 << s;
                    hud.ResultAbort(a);
                }
                else if (t == MjGame.E_RoundEnd) { roundEndTime = Time.time; hud.ResultRoundEnd(); }
                else if (t == MjGame.E_GameEnd) hud.ResultGameEnd(a);
                else if (t == MjGame.E_Rank) hud.ResultRank(s, a, b);
            }
            // 上がれない理由（他の人の最後の打牌で、形はできていたのにロンのボタンが出なかった）
            if (!quiet && me >= 0 && lastDisc >= 0 && game.evSeat[lastDisc] != me && hint != null)
            {
                int r = hint.RonReason(me, game.evA[lastDisc]);
                if (r != MjHint.R_None)
                {
                    lastReason = r == MjHint.R_NoYaku ? MjText.ReasonNoYakuRon : (r == MjHint.R_Missed ? MjText.ReasonMissed : MjText.ReasonFuriten);
                    reasonCount++;
                    panel.ShowReason(lastReason, r == MjHint.R_NoYaku ? panel.NoYakuHintOnce(me) : "");
                }
            }
            evRead = end;
            dirty = true;
        }
    }
}
