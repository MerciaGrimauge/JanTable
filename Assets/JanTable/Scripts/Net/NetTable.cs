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
    /// 卓の同期オブジェクト（1 つ）。この Owner（卓の Owner）が対局を進める。
    /// 同期する変数: 対局の番号・状態・シード・起家・席ごとの人の番号・席ごとの受け取った通し番号・ログ（int を 1 件 1 つ）。
    /// ログは、末尾の ChunkSize 件までをこのオブジェクトで送り、埋まったチャンクは NetLogChunk に移す（毎回全部を送らないため）。
    /// 全員が自分のクライアントで MjGame を同じログで再生する。卓の Owner は席の操作を検証してログに足す。表示側は MjGame.Tick を呼ばない（ここで呼ぶ）。
    /// 対局の途中で人が抜けた席（席の人が 0）は、卓の Owner が時間切れと同じ既定の操作（ツモ切り・鳴かない・上がらない）を absentActionDelay 秒（既定 0.5 秒）後に入れる。
    /// 空いた席には対局の途中でも座れる（座った人がその席の続きを打つ）。
    /// 使い方は Scripts/Net/README.md。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class NetTable : UdonSharpBehaviour
    {
        // ---------------- 参照（Inspector で割り当てる） ----------------
        public MjGame game;
        public NetSeat[] seats;        // 4
        public NetLogChunk[] chunks;   // チャンクのオブジェクト（ChunkSize × この数＋ChunkSize 件まで）
        public JtNetApi api;
        /// <summary>始めるのに要る、座っている人の数。既定は 4（4 人がそろったら始められる）。</summary>
        public int minPlayersToStart = 4;
        /// <summary>
        /// 対局中に席を立ってから「抜けた」とみなすまでの秒数。移動に触れただけで席を出ることがあるため。
        /// この間に同じ人が座り直せば続ける。インスタンスから抜けた人は待たない。0 以下なら待たない。
        /// </summary>
        public float standGraceSec = 10f;
        /// <summary>抜けた席の既定の操作を入れる前の間（秒）。見ている人が追えるように少しだけ置く。0 なら同じフレームで入れる。</summary>
        public float absentActionDelay = 0.5f;
        /// <summary>卓のモード（インスタンスのオーナーが決める）。無ければ defaultRules。</summary>
        public JtMode mode;
        public int defaultRules = 1; // JtMode が無いとき（既定は初心者卓・半荘）
        /// <summary>対局の途中で人が全員居なくなったら打ち切る（MjGame.EndNoPlayer）。</summary>
        public bool endWhenEmpty = true;
        [System.NonSerialized] float[] standSince;
        /// <summary>局の結果を見せる秒数。</summary>
        public float roundEndSeconds = 8f;
        /// <summary>ログを送る間隔の下限（秒）。この間の操作はまとめて送る。</summary>
        public float sendInterval = 0.2f;
        /// <summary>再生: 1 フレームに入れる操作の数の上限と、時間の上限（ミリ秒）。</summary>
        public int replayMaxPerFrame = 16;
        public float replayBudgetMs = 3f;
        /// <summary>
        /// キャッチアップ中でないときの、1 フレームに再生する件数（1 件の中が重いので、ふつうは 1）。
        /// 遅れが replayCatchUpLag 件を超えたらキャッチアップ中とみなし、replayMaxPerFrame・replayBudgetMs で回す（後から来た人・作り直し）。
        /// </summary>
        public int replayLivePerFrame = 1;
        public int replayCatchUpLag = 8;
        /// <summary>MjGame.splitTicks（打牌の後の段階を別の Tick に分ける）を game に入れる。ログの中身は変わらない。</summary>
        public bool useSplitTicks = true;
        /// <summary>卓の人が 1 人のとき、局の結果で自動で進まず RequestProceed を待つ。2 人以上・0 人は roundEndSeconds で自動。</summary>
        public bool soloWaitProceed = true;
        [System.NonSerialized] bool proceedRequested;
        /// <summary>欠けたチャンクを、卓の Owner でないクライアントが書き直すまでの秒数。</summary>
        public float repairDelay = 3f;
        /// <summary>手番の時間切れ（秒）。卓の人が 1 人のとき（0 以下は無し）と、2 人以上のとき。切れたら MjGame.SubmitDefaultAction。</summary>
        public float turnTimeSolo = 0f;
        public float turnTimeMulti = 60f;
        /// <summary>卓の Owner でない人の「始める」のリクエスト（省略可。無ければネットワークのイベントでリクエストを送る）。</summary>
        public NetStartRequest startRequest;

        public const int ChunkSize = 128;
        public const int S_Lobby = 0;
        public const int S_Playing = 1;
        public const int S_Ended = 2;

        // ---------------- 同期する変数 ----------------
        [UdonSynced] int sGameNo = 0;      // 対局の番号（始めるたびに 1 増える。0 はまだ無い）
        [UdonSynced] int sState = 0;       // S_*
        [UdonSynced] int sSeed = 0;
        [UdonSynced] int sDealer = 0;
        [UdonSynced] int[] sSeatPlayer = new int[4]; // 今その席で打っている人（0 は抜けた・空き）
        [UdonSynced] int[] sSeatSeq = new int[4];    // 席ごとに、受け取った操作の通し番号
        [UdonSynced] int sLogTotal = 0;    // ログの件数
        [UdonSynced] int sChunkCount = 0;  // NetLogChunk に移したチャンクの数
        [UdonSynced] int[] sTail = new int[ChunkSize]; // チャンクに移していない末尾（sLogTotal − sChunkCount×ChunkSize 件）
        // 時間切れ: 席ごとの「今の手番」の始まり。キーは手番が始まった時のログの件数（-1 は手番でない）、時刻はサーバーの時刻（ミリ秒）
        [UdonSynced] int[] sWaitKey = new int[] { -1, -1, -1, -1 };
        [UdonSynced] int[] sWaitSince = new int[4];
        [UdonSynced] int sTimeLimitMs = 0; // 今の時間切れ（0 は無し）
        [UdonSynced] int sReqHandled = 0;  // 受け取った「始める」のリクエストの通し番号
        [UdonSynced] int sRules = 0;       // 対局のルール。bit 0 初心者卓・bit 1〜2 局の数（0 半荘・1 東風戦・2 一荘戦）。始めた時の JtMode の値（MjGame.ApplyRules）

        // ---------------- 自分のクライアントの状態 ----------------
        [System.NonSerialized] bool inited;
        [System.NonSerialized] int localGameNo;     // 自分の MjGame が再生している対局
        [System.NonSerialized] bool wasOwner;
        [System.NonSerialized] bool active;         // 卓の Owner としてログに足している
        [System.NonSerialized] bool dirty;
        [System.NonSerialized] bool sendNow;
        [System.NonSerialized] float lastSend;
        [System.NonSerialized] float roundEndAt;
        [System.NonSerialized] float[] chunkMissingSince;
        [System.NonSerialized] float lastResendReq = -100f;
        [System.NonSerialized] float lastResend = -100f;
        [System.NonSerialized] int absentKey = -1;
        [System.NonSerialized] float absentAt;
        [System.NonSerialized] public int statResendReq;  // チャンクの送り直しをリクエストした回数
        [System.NonSerialized] int[] tmpChunk;
        [System.NonSerialized] public int viewEpoch;      // 自分の MjGame を最初から作り直した回数（表示は変わったら全部描き直す）
        [System.NonSerialized] public int statResync;     // 食い違いで作り直した回数
        [System.NonSerialized] public int statAccepted;   // 卓の Owner として受け付けた席の操作
        [System.NonSerialized] public int statRejected;   // 卓の Owner として捨てた席の操作（合わない）
        [System.NonSerialized] public int statRepaired;   // 欠けたチャンクを書き直した数
        [System.NonSerialized] public int statTakeovers;  // 卓の Owner になった回数
        [System.NonSerialized] public bool overflow;      // ログが入り切らなかった（chunks を増やす）
        [System.NonSerialized] public int statTimeouts;   // 卓の Owner として入れた時間切れの操作
        [System.NonSerialized] public int statAbsentActs; // 卓の Owner として入れた、抜けた席の既定の操作
        [System.NonSerialized] public int statSeatTaken;  // 対局の途中で、空いた席に人が座った回数
        [System.NonSerialized] public int statStartRefused; // 人が足りなくて始めなかった回数
        [System.NonSerialized] public int statMinTimeoutWaitMs = 2147483647; // 時間切れにした手番の、始まりからの最短の時間（時間の上限より短くないはず）

        void InitLocal()
        {
            if (inited) return;
            inited = true;
            localGameNo = 0;
            roundEndAt = -1f;
            chunkMissingSince = new float[chunks.Length];
            for (int i = 0; i < chunks.Length; i++) chunkMissingSince[i] = -1f;
            tmpChunk = new int[ChunkSize];
            game.Init();
            game.autoProceed = false;
            game.splitTicks = useSplitTicks;
        }

        void Update()
        {
            NetStep();
        }

        /// <summary>毎フレームの処理（Update から呼ぶ。.NET のシミュレーターからも直接呼ぶ）。</summary>
        public void NetStep()
        {
            InitLocal();
            // 同期が落ち着く前は、Owner と取り違えていても Owner の処理をしない（入った直後の誤認への備え）
            bool owner = api.IsOwner(this) && api.NetworkSettled();
            if (owner && !wasOwner) BecomeOwner();
            if (!owner) active = false;
            wasOwner = owner;

            if (sGameNo > 0 && sGameNo != localGameNo) StartLocal();
            bool caughtUp = Replay();
            // 分けた段階（打牌の後の応答の判定・応答の決定・次のツモ）を、新しい操作が無いフレームでも 1 段階ずつ進める
            if (game.HasPendingSteps()) game.Tick();
            RepairChunks(owner);
            if (!owner) return;
            if (!caughtUp) return;
            active = true;
            OwnerStep();
        }

        // =====================================================================
        // 表示・入力から呼ぶメソッド
        // =====================================================================

        /// <summary>表示側から入力を受けるメソッド。自分の席の操作を送る（MjGame.SubmitAction の代わり）。送れたら true。</summary>
        public bool Submit(int seat, int type, int arg)
        {
            if (seat < 0 || seat >= seats.Length) return false;
            return seats[seat].SubmitLocal(type, arg);
        }

        /// <summary>「始める」。卓の Owner なら始め、そうでなければ卓の Owner にリクエストを送る（届かなければもう一度押す）。人が足りなければ始めない。</summary>
        public void RequestStart()
        {
            if (sState == S_Playing) return;
            if (api.IsOwner(this)) { OwnerStart(); return; }
            if (startRequest != null)
            {
                int serial = sReqHandled;
                if (startRequest.GetSerial() > serial) serial = startRequest.GetSerial();
                startRequest.Submit(serial + 1, sGameNo);
            }
            else api.SendToOwner(this, "NetRequestStart");
        }

        /// <summary>今その席で打っている人の数（対局中）。</summary>
        public int HumanCount()
        {
            int n = 0;
            for (int s = 0; s < 4; s++) if (sSeatPlayer[s] > 0) n++;
            return n;
        }

        /// <summary>今座っている人の数（席のオブジェクトの Owner と座っている人が同じものだけ。同じ人が 2 席に居れば 1 と数える）。</summary>
        public int SeatedCount()
        {
            int n = 0;
            for (int s = 0; s < 4 && s < seats.Length; s++)
            {
                if (!seats[s].OccupantValid()) continue;
                int occ = seats[s].GetOccupant();
                bool dup = false;
                for (int o = 0; o < s; o++) if (seats[o].OccupantValid() && seats[o].GetOccupant() == occ) dup = true;
                if (!dup) n++;
            }
            return n;
        }

        /// <summary>今「始める」で始められるか（対局中でなく、座っている人が minPlayersToStart 人以上）。</summary>
        public bool CanStart()
        {
            return sState != S_Playing && SeatedCount() >= minPlayersToStart;
        }

        /// <summary>局の結果で「次の局へ」を待っているか（卓の人が 1 人・soloWaitProceed・自分の game が局の結果で追いついている）。表示の「次の局へ」ボタンに使う。</summary>
        public bool IsWaitingProceed()
        {
            if (sState != S_Playing || localGameNo != sGameNo) return false;
            if (!soloWaitProceed || HumanCount() != 1) return false;
            return game.phase == MjGame.P_RoundEnd && game.recCount == sLogTotal;
        }

        /// <summary>自分が「次の局へ」を押せるか（待っていて、自分がその 1 人で、前のリクエストを卓の Owner が受け取り済み）。</summary>
        public bool CanRequestProceed()
        {
            if (!IsWaitingProceed()) return false;
            int s = LocalSeat();
            if (s < 0 || sSeatPlayer[s] != api.LocalId()) return false;
            return !seats[s].HasPending();
        }

        /// <summary>
        /// 「次の局へ」。局の結果で、卓の人が 1 人のとき、その人が押す（卓の Owner なら次のフレームで進む。卓の Owner でなければ自分の席の同期でリクエストを送る）。
        /// リクエストを送れたら true。2 人以上のときは自動で進むので false。
        /// </summary>
        public bool RequestProceed()
        {
            if (!CanRequestProceed()) return false;
            if (api.IsOwner(this) && active) { proceedRequested = true; return true; }
            return seats[LocalSeat()].RequestProceedLocal(game.recCount);
        }

        /// <summary>ネットワークのイベント（卓の Owner で動く）。</summary>
        public void NetRequestStart()
        {
            if (!api.IsOwner(this)) return;
            OwnerStart();
        }

        /// <summary>自分が座る・立つ（席のオブジェクトを直接呼んでもよい）。</summary>
        public bool SitLocal(int seat)
        {
            if (seat < 0 || seat >= seats.Length) return false;
            return seats[seat].Sit();
        }

        public void StandLocal()
        {
            for (int s = 0; s < seats.Length; s++) if (seats[s].IsMine()) seats[s].Stand();
        }

        /// <summary>座る席以外の、自分が座っている席を立つ。</summary>
        public void StandOtherSeats(int keep)
        {
            for (int s = 0; s < seats.Length; s++) if (s != keep && seats[s].IsMine()) seats[s].Stand();
        }

        public bool CanChangeSeats() { return sState != S_Playing; }

        /// <summary>
        /// 対局中に、自分がその席に座れるか: その席でまだ自分が打っている（立った後、抜けたとみなされる前）か、
        /// その席が抜けた席（席の人が 0）で、自分がほかの席で打っていない。
        /// </summary>
        public bool CanTakeSeat(int seat)
        {
            if (sState != S_Playing || seat < 0 || seat > 3) return false;
            int me = api.LocalId();
            if (me <= 0) return false;
            if (sSeatPlayer[seat] == me) return true;
            if (sSeatPlayer[seat] != 0) return false;
            for (int o = 0; o < 4; o++) if (sSeatPlayer[o] == me) return false;
            return true;
        }

        /// <summary>CanTakeSeat と同じ（別名）。</summary>
        public bool CanResit(int seat) { return CanTakeSeat(seat); }
        public int GetGameNo() { return sGameNo; }
        public int GetState() { return sState; }
        public int GetSeatSeq(int seat) { return sSeatSeq[seat]; }
        /// <summary>対局中にその席で打っている人の番号（0 は抜けた・空き。抜けた席は既定の操作で進む）。</summary>
        public int GetSeatPlayer(int seat) { return sSeatPlayer[seat]; }
        public int GetLogTotal() { return sLogTotal; }
        public bool IsActiveOwner() { return active; }

        /// <summary>自分が打っている席（対局中は卓の記録、それ以外は座っている席。無ければ -1）。</summary>
        public int LocalSeat()
        {
            int me = api.LocalId();
            if (me <= 0) return -1;
            for (int s = 0; s < 4; s++)
            {
                if (sState == S_Playing) { if (sSeatPlayer[s] == me) return s; }
                else if (seats[s].IsMine()) return s;
            }
            return -1;
        }

        /// <summary>自分の MjGame が同期のログに追いついていないか（後から来た・作り直し中。表示は演出を省く）。</summary>
        public bool IsCatchingUp()
        {
            if (sGameNo <= 0) return false;
            if (localGameNo != sGameNo) return true;
            return sLogTotal - game.recCount > replayCatchUpLag; // 数件の遅れ（1 フレーム 1 件の再生）はキャッチアップ中にしない
        }

        /// <summary>自分がその席の操作を今送れるか（表示の「操作のボタンを出す」に使う）。</summary>
        public bool CanLocalSubmit(int seat)
        {
            if (sState != S_Playing || localGameNo != sGameNo) return false;
            int me = api.LocalId();
            if (me <= 0 || sSeatPlayer[seat] != me) return false;
            if (game.recCount < sLogTotal) return false;
            if (!game.IsWaitingFor(seat)) return false;
            return WaitKeyValid(seat); // 卓の Owner が手番の始まりを記録してから（数フレーム遅れることがある）
        }

        /// <summary>その席の今の手番のキー（-1 は手番でない・まだ届いていない）。席の操作に付けて送る。</summary>
        public int GetWaitKey(int seat)
        {
            return WaitKeyValid(seat) ? sWaitKey[seat] : -1;
        }

        /// <summary>
        /// その席の手番の残り時間（秒）。時間切れが無い・その席の手番でない・まだ届いていないなら -1。
        /// 表示用（切れた時の操作は卓の Owner が入れる。表示側は何もしない）。
        /// </summary>
        public float GetTurnTimeLeft(int seat)
        {
            if (sState != S_Playing || sTimeLimitMs <= 0 || seat < 0 || seat > 3) return -1f;
            if (localGameNo != sGameNo || !game.IsWaitingFor(seat)) return -1f;
            if (!WaitKeyValid(seat)) return -1f;
            int left = sWaitSince[seat] + sTimeLimitMs - api.ServerMs();
            if (left < 0) left = 0;
            return left / 1000f;
        }

        /// <summary>今の時間切れの秒数（0 は無し）。</summary>
        public float GetTurnTimeLimit()
        {
            return sTimeLimitMs / 1000f;
        }

        /// <summary>同期された手番のキーが自分の MjGame の今の手番を指しているか（キーより後にその席の操作が無い）。</summary>
        bool WaitKeyValid(int seat)
        {
            int k = sWaitKey[seat];
            if (k < 0 || k > game.recCount) return false;
            return !SeatActedSince(seat, k);
        }

        bool SeatActedSince(int seat, int from)
        {
            for (int i = from; i < game.recCount; i++)
            {
                if (game.recSeat[i] != seat) continue;
                int t = game.recType[i];
                if (t == MjGame.A_Proceed || t == MjGame.A_EndNoPlayer) continue;
                return true;
            }
            return false;
        }

        // =====================================================================
        // 再生（全員）
        // =====================================================================

        void StartLocal()
        {
            game.Init();
            game.autoProceed = false;
            game.splitTicks = useSplitTicks;
            game.ApplyRules(sRules); // 初心者卓と局の数（同期した対局の値。始めた時のモード）
            game.StartGame(sSeed, sDealer);
            localGameNo = sGameNo;
            roundEndAt = -1f;
            absentKey = -1;
            for (int i = 0; i < chunkMissingSince.Length; i++) chunkMissingSince[i] = -1f;
            viewEpoch++;
        }

        void Resync()
        {
            statResync++;
            Debug.Log("[NetTable] 列の食い違い。最初から作り直します（対局 " + sGameNo + "）");
            StartLocal();
        }

        /// <summary>同期のログの続きを、制限の中で MjGame に入れる。ログの最後まで入っていれば true。</summary>
        bool Replay()
        {
            if (sGameNo <= 0) return true; // まだ対局が無い（卓の Owner はロビーの処理をする）
            if (localGameNo != sGameNo) return false;
            int avail = sLogTotal;
            int sealedEnd = sChunkCount * ChunkSize;
            int done = 0;
            float t0 = api.RealMs();
            int maxN = avail - game.recCount > replayCatchUpLag ? replayMaxPerFrame : replayLivePerFrame;
            if (maxN < 1) maxN = 1;
            while (game.recCount < avail && done < maxN)
            {
                int i = game.recCount;
                int packed;
                if (i < sealedEnd)
                {
                    int k = i / ChunkSize;
                    if (k >= chunks.Length) { overflow = true; return false; }
                    if (!chunks[k].Has(sGameNo, k)) return false; // チャンクがまだ届いていない
                    packed = chunks[k].Get(i - k * ChunkSize);
                }
                else
                {
                    int ti = i - sealedEnd;
                    if (ti >= ChunkSize) return false;
                    packed = sTail[ti];
                }
                int rej = game.queueRejected;
                game.QueueAction(UnpackSeat(packed), UnpackType(packed), UnpackArg(packed));
                game.Tick();
                if (game.queueRejected != rej || game.recCount != i + 1)
                {
                    Resync();
                    return false;
                }
                done++;
                if (api.RealMs() - t0 > replayBudgetMs) break;
            }
            return game.recCount >= avail;
        }

        // 送った量（送るたびに VRChat が呼ぶ）
        [System.NonSerialized] public int statSendCount;
        [System.NonSerialized] public int statSendBytes;
        [System.NonSerialized] public int statSendFail;
        public override void OnPostSerialization(VRC.Udon.Common.SerializationResult result)
        {
            statSendCount++;
            statSendBytes += result.byteCount;
            if (!result.success) statSendFail++;
        }

        public override void OnDeserialization()
        {
            if (!inited) return;
            if (localGameNo != sGameNo || sGameNo <= 0) return; // NetStep で始め直す
            // 自分が入れた分と、届いたログを比べる（卓の Owner が替わって、届いていなかった末尾が別の物になった場合など）
            if (game.recCount > sLogTotal) { Resync(); return; }
            int sealedEnd = sChunkCount * ChunkSize;
            int end = game.recCount;
            for (int i = sealedEnd; i < end; i++)
            {
                if (PackRec(i) != sTail[i - sealedEnd]) { Resync(); return; }
            }
        }

        /// <summary>チャンクが届いた（NetLogChunk から呼ぶ）。自分が入れた分と比べる。</summary>
        public void OnChunkArrived(NetLogChunk c)
        {
            if (!inited || localGameNo <= 0) return;
            if (c.GetGameNo() != localGameNo) return;
            int k = c.GetIndex();
            if (k < 0) return;
            int b = k * ChunkSize;
            int end = game.recCount;
            if (end > b + ChunkSize) end = b + ChunkSize;
            for (int i = b; i < end; i++)
            {
                if (PackRec(i) != c.Get(i - b)) { Resync(); return; }
            }
        }

        /// <summary>チャンクに移したと記録されているのに届いていない物を、自分が再生済みなら書き直す（卓の Owner はすぐ、他は少し待って）。</summary>
        void RepairChunks(bool owner)
        {
            if (sGameNo <= 0 || localGameNo != sGameNo) return;
            float now = api.Now();
            int n = sChunkCount;
            if (n > chunks.Length) n = chunks.Length;
            for (int k = 0; k < n; k++)
            {
                if (chunks[k].Has(sGameNo, k)) { chunkMissingSince[k] = -1f; continue; }
                if (chunkMissingSince[k] < 0f) chunkMissingSince[k] = now;
                if (game.recCount < (k + 1) * ChunkSize)
                {
                    // 自分も持っていない（後から来た人など）: 少し待っても届かなければ、卓の Owner に送り直しをリクエストする
                    if (!owner && now - chunkMissingSince[k] >= repairDelay && now - lastResendReq >= repairDelay)
                    {
                        lastResendReq = now;
                        statResendReq++;
                        api.SendToOwner(this, "NetResendChunks");
                    }
                    continue;
                }
                if (!owner && now - chunkMissingSince[k] < repairDelay) continue;
                for (int j = 0; j < ChunkSize; j++) tmpChunk[j] = PackRec(k * ChunkSize + j);
                api.TakeOwner(chunks[k]);
                chunks[k].Write(sGameNo, k, tmpChunk);
                chunkMissingSince[k] = -1f;
                statRepaired++;
            }
        }

        // =====================================================================
        // 卓の Owner
        // =====================================================================

        /// <summary>ネットワークのイベント（卓の Owner で動く）: 持っているチャンクを全部送り直す（repairDelay に 1 回まで）。</summary>
        public void NetResendChunks()
        {
            if (!api.IsOwner(this) || !inited) return;
            float now = api.Now();
            if (now - lastResend < repairDelay) return;
            lastResend = now;
            int n = sChunkCount;
            if (n > chunks.Length) n = chunks.Length;
            for (int k = 0; k < n; k++)
            {
                if (!chunks[k].Has(sGameNo, k)) continue;
                api.TakeOwner(chunks[k]);
                chunks[k].Resend();
            }
        }

        void BecomeOwner()
        {
            statTakeovers++;
            active = false;
            roundEndAt = -1f;
            absentKey = -1;
            lastSend = -100f;
            Debug.Log("[NetTable] 進行役になりました（対局 " + sGameNo + "・列 " + sLogTotal + " 件）");
        }

        /// <summary>始める（卓の Owner）。座っている人が minPlayersToStart 人に足りなければ始めない。</summary>
        void OwnerStart()
        {
            if (sState == S_Playing) return;
            InitLocal();
            if (SeatedCount() < minPlayersToStart)
            {
                statStartRefused++;
                return;
            }
            for (int s = 0; s < 4; s++)
            {
                sSeatPlayer[s] = 0;
                sSeatSeq[s] = 0;
                sWaitKey[s] = -1;
                sWaitSince[s] = 0;
                if (s >= seats.Length) continue;
                NetSeat st = seats[s];
                if (!st.OccupantValid()) continue;
                int occ = st.GetOccupant();
                bool dup = false;
                for (int o = 0; o < s; o++) if (sSeatPlayer[o] == occ) dup = true;
                if (dup) continue;
                sSeatPlayer[s] = occ;
            }
            int seed = api.RandomSeed();
            sGameNo = sGameNo + 1;
            sState = S_Playing;
            sSeed = seed;
            sDealer = (seed >> 5) & 3;
            sRules = mode != null ? mode.GetRules() : defaultRules;
            sLogTotal = 0;
            sChunkCount = 0;
            for (int i = 0; i < ChunkSize; i++) sTail[i] = 0;
            overflow = false;
            StartLocal();
            active = true;
            dirty = true;
            Send(true);
        }

        void OwnerStep()
        {
            CheckStartRequest();
            if (sState != S_Playing || localGameNo != sGameNo) { Send(false); return; }
            MjGame g = game;
            float now = api.Now();
            CheckSeats(g, now);
            // 対局の途中で人が全員居なくなったら打ち切る
            if (endWhenEmpty && HumanCount() == 0 && g.EndNoPlayer())
                Debug.Log("[NetTable] 卓の人が居なくなったので打ち切りました（列 " + g.recCount + "）");
            ReadSeatActions(g);
            if (g.phase == MjGame.P_RoundEnd)
            {
                bool waitSolo = soloWaitProceed && HumanCount() == 1; // 卓の人が 1 人なら、押されるまで待つ
                if (proceedRequested) { proceedRequested = false; roundEndAt = -1f; g.ProceedToNextRound(); }
                else if (waitSolo) roundEndAt = -1f;
                else if (roundEndAt < 0f) roundEndAt = now + roundEndSeconds;
                else if (now >= roundEndAt) { roundEndAt = -1f; g.ProceedToNextRound(); }
            }
            else { roundEndAt = -1f; proceedRequested = false; }
            AutoPlayAbsent(g, now);
            UpdateTurnTimers(g);
            Publish(g);
            if (g.phase == MjGame.P_GameEnd && sLogTotal == g.recCount && sState != S_Ended) { sState = S_Ended; dirty = true; }
            Send(false);
        }

        /// <summary>「始める」のリクエスト（startRequest）を見る。新しいリクエストで、その対局の後の物なら始める。</summary>
        void CheckStartRequest()
        {
            if (startRequest == null) return;
            int serial = startRequest.GetSerial();
            if (serial <= sReqHandled) return;
            sReqHandled = serial;
            dirty = true;
            if (sState == S_Playing || startRequest.GetAfterGame() != sGameNo) return; // 対局中・古いリクエスト
            OwnerStart();
        }

        /// <summary>
        /// 席の人を見る（卓の Owner が毎フレーム。OnPlayerLeft の 1 回に頼らない）。
        /// 打っている人が抜けた・立った（standGraceSec を過ぎた）席は、席の人を 0 にする（以後は AutoPlayAbsent が既定の操作で進める）。
        /// 席の人が 0 の席に、ほかの席で打っていない人が座っていれば、その人がその席の続きを打つ。
        /// </summary>
        void CheckSeats(MjGame g, float now)
        {
            if (standSince == null) standSince = new float[] { -1f, -1f, -1f, -1f };
            for (int s = 0; s < 4; s++)
            {
                int id = sSeatPlayer[s];
                if (id <= 0)
                {
                    standSince[s] = -1f;
                    if (s < seats.Length && seats[s].OccupantValid())
                    {
                        int occ = seats[s].GetOccupant();
                        bool other = false;
                        for (int o = 0; o < 4; o++) if (sSeatPlayer[o] == occ) other = true;
                        if (!other)
                        {
                            sSeatPlayer[s] = occ;
                            statSeatTaken++;
                            dirty = true;
                            Debug.Log("[NetTable] 席 " + s + " に人（" + occ + "）が座りました（列 " + g.recCount + "）");
                        }
                    }
                    continue;
                }
                bool left = !api.PlayerExists(id);
                bool stood = !left && s < seats.Length && seats[s].IsKnown() && seats[s].GetOccupant() != id;
                if (!left && !stood) { standSince[s] = -1f; continue; }
                // 立っただけなら standGraceSec 待つ（その間に座り直せば上で戻る）
                if (stood && standGraceSec > 0f)
                {
                    if (standSince[s] < 0f) { standSince[s] = now; continue; }
                    if (now - standSince[s] < standGraceSec) continue;
                }
                standSince[s] = -1f;
                Debug.Log("[NetTable] 席 " + s + " の人（" + id + "）が " + (left ? "抜けた" : "立った") + "ので、既定の操作で進めます（列 " + g.recCount + "）");
                sSeatPlayer[s] = 0;
                sWaitKey[s] = -1;
                dirty = true;
            }
        }

        /// <summary>
        /// 抜けた席（席の人が 0）の手番・応答を、時間切れと同じ既定の操作（ツモ切り・鳴かない・上がらない）で進める。
        /// 手番が始まってから absentActionDelay 秒の後に入れる。卓の Owner だけが呼ぶ（ログにはふつうの打牌・パスとして入る）。
        /// </summary>
        void AutoPlayAbsent(MjGame g, float now)
        {
            if (g.HasPendingSteps()) return;
            bool any = false;
            for (int s = 0; s < 4; s++) if (sSeatPlayer[s] <= 0 && g.IsWaitingFor(s)) any = true;
            if (!any) { absentKey = -1; return; }
            if (absentKey != g.recCount) { absentKey = g.recCount; absentAt = now + absentActionDelay; }
            if (now < absentAt) return;
            for (int s = 0; s < 4; s++)
            {
                if (sSeatPlayer[s] > 0 || !g.IsWaitingFor(s)) continue;
                if (g.SubmitDefaultAction(s)) statAbsentActs++;
            }
            absentKey = -1;
        }

        /// <summary>席のオブジェクトに書かれた新しい操作を読み、MjGame で検証してログに足す。合わない物も受け取り済みにする（送った人がやり直せる）。</summary>
        void ReadSeatActions(MjGame g)
        {
            for (int s = 0; s < 4 && s < seats.Length; s++)
            {
                int id = sSeatPlayer[s];
                if (id <= 0) continue;
                NetSeat st = seats[s];
                if (st.GetOccupant() != id || st.GetGameNo() != sGameNo) continue;
                int seq = st.GetSeq();
                if (seq <= sSeatSeq[s]) continue;
                if (st.GetActType() == MjGame.A_Proceed)
                {
                    // 「次の局へ」のリクエスト（キー = リクエストを送った人が見たログの件数。局の結果の後に何も積まれていなければ有効）
                    bool okP = g.phase == MjGame.P_RoundEnd && st.GetActKey() == g.recCount;
                    if (okP) proceedRequested = true;
                    if (okP) statAccepted++; else statRejected++;
                    sSeatSeq[s] = seq;
                    dirty = true;
                    continue;
                }
                // 今の手番への操作だけを受け付ける（時間切れの後に遅れて届いた物を、次の手番に当てない）
                int curKey = WaitKeyValid(s) ? sWaitKey[s] : -1;
                bool ok = st.GetActKey() >= 0 && st.GetActKey() == curKey && g.SubmitAction(s, st.GetActType(), st.GetActArg());
                if (ok) statAccepted++; else statRejected++;
                sSeatSeq[s] = seq;
                dirty = true;
            }
        }

        /// <summary>
        /// 手番の時間を見る（卓の Owner だけ）。手番の始まり（キーと時刻）は同期するので、卓の Owner が替わっても数え直さず、続きから数える。
        /// 切れたら MjGame.SubmitDefaultAction（ログにはふつうの打牌・パスとして入る）。席の操作はこの前（ReadSeatActions）に読むので、
        /// 同じフレームに両方あれば席の操作が先に入り、時間切れは入らない。
        /// </summary>
        void UpdateTurnTimers(MjGame g)
        {
            int humans = HumanCount();
            float lim = humans >= 2 ? turnTimeMulti : turnTimeSolo;
            int limMs = lim > 0f ? (int)(lim * 1000f) : 0;
            if (limMs != sTimeLimitMs) { sTimeLimitMs = limMs; dirty = true; }
            int now = api.ServerMs();
            if (g.HasPendingSteps()) return; // 段階の途中は誰も待っていない扱いになるので、手番のキーを消さずに次のフレームで見る
            for (int s = 0; s < 4; s++)
            {
                bool waiting = sSeatPlayer[s] > 0 && g.IsWaitingFor(s);
                if (!waiting)
                {
                    if (sWaitKey[s] >= 0) { sWaitKey[s] = -1; dirty = true; }
                    continue;
                }
                if (!WaitKeyValid(s))
                {
                    // 手番の始まりは、その手番を作った操作が全員に配られてから
                    if (sLogTotal < g.recCount) continue;
                    sWaitKey[s] = g.recCount;
                    sWaitSince[s] = now;
                    dirty = true;
                    continue;
                }
                if (limMs <= 0) continue;
                int waited = now - sWaitSince[s]; // サーバーの時刻が一周しても引き算なら正しい
                if (waited < limMs) continue;
                if (g.SubmitDefaultAction(s))
                {
                    statTimeouts++;
                    if (waited < statMinTimeoutWaitMs) statMinTimeoutWaitMs = waited;
                }
                sWaitKey[s] = -1;
                dirty = true;
            }
        }

        /// <summary>自分の MjGame の rec の新しい分を、同期のログに足す。末尾が埋まったらチャンクに移す。</summary>
        void Publish(MjGame g)
        {
            while (sLogTotal < g.recCount)
            {
                int tailN = sLogTotal - sChunkCount * ChunkSize;
                if (tailN >= ChunkSize)
                {
                    int k = sChunkCount;
                    if (k >= chunks.Length) { overflow = true; return; }
                    api.TakeOwner(chunks[k]);
                    chunks[k].Write(sGameNo, k, sTail);
                    sChunkCount = k + 1;
                    tailN = 0;
                    sendNow = true; // チャンクと卓を同じ時に送る
                }
                sTail[tailN] = PackRec(sLogTotal);
                sLogTotal++;
                dirty = true;
            }
        }

        void Send(bool force)
        {
            if (!dirty) return;
            float now = api.Now();
            if (!force && !sendNow && now - lastSend < sendInterval) return;
            lastSend = now;
            dirty = false;
            sendNow = false;
            RequestSerialization();
        }

        // =====================================================================
        // 1 件の操作 = int 1 つ: 席(2 ビット) | 種類(4 ビット)<<2 | (引数+1)(8 ビット)<<6
        // =====================================================================

        int PackRec(int i)
        {
            return (game.recSeat[i] & 3) | ((game.recType[i] & 15) << 2) | (((game.recArg[i] + 1) & 255) << 6);
        }

        public int UnpackSeat(int p) { return p & 3; }
        public int UnpackType(int p) { return (p >> 2) & 15; }
        public int UnpackArg(int p) { return ((p >> 6) & 255) - 1; }
    }
}
