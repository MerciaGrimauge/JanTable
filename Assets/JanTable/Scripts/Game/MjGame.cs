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
    /// 対局（東風戦・半荘戦・一荘戦）を最初から最後まで回すステートマシン。Unity の API は使わない（純粋な計算）。
    /// ルールの判定は Scripts/Rules（MjWall・MjAgari・MjYaku・MjCalls）を呼ぶ。
    /// 進め方: StartGame → 毎フレーム Tick()。各席の手番・応答は SubmitAction を待つ。
    /// 同じシードと同じ「操作の記録」なら、同じ進行になる（乱数は MjWall の自前の xorshift だけ）。
    /// 使い方は Scripts/Game/README.md。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MjGame : UdonSharpBehaviour
    {
        // ---------------- 参照（Inspector で割り当てる） ----------------
        public MjWall wall;
        public MjAgari agari;
        public MjYaku yaku;
        public MjCalls calls;
        /// <summary>局の結果の後、次の Tick で次の局へ進むか。false なら ProceedToNextRound() を待つ。</summary>
        public bool autoProceed = false;
        /// <summary>
        /// true: 打牌の後の「応答の判定」「応答の決定」「次のツモ」を別々の Tick で進める（1 回の Tick で重い段階は 1 つ）。
        /// その間は IsWaitingFor・CanAct・GetOptions が「待っていない」を返す。操作が届けば残りを先に済ませる。
        /// 結果（イベントの配列・rec）は false のときと同じ。false（既定）: 1 回の Tick で進める。
        /// 使うときは、新しい操作が無いフレームでも毎フレーム Tick を呼ぶこと（HasPendingSteps が true の間）。
        /// </summary>
        public bool splitTicks = false;

        // ---------------- 定数 ----------------
        public const int StartScore = 25000;
        public const int LastRoundIndex = 7; // 南 4 局

        // 状態（phase）
        public const int P_Idle = 0;
        public const int P_Turn = 1;       // ツモの後。turnSeat が打牌・ツモ・カン・リーチ・九種九牌を選ぶ
        public const int P_AfterCall = 2;  // ポン・チーの直後。turnSeat が打牌だけを選ぶ（喰い替えの牌は不可）
        public const int P_Respond = 3;    // 打牌（または加槓）への応答待ち
        public const int P_RoundEnd = 4;   // 局の結果。次の局を待つ
        public const int P_GameEnd = 5;

        // 操作の種類（SubmitAction と GetOptions で共通）
        public const int A_None = 0;
        public const int A_Discard = 1;  // 引数: 牌の id
        public const int A_Riichi = 2;   // 引数: 宣言牌の id
        public const int A_Tsumo = 3;
        public const int A_Ankan = 4;    // 引数: kind
        public const int A_Kakan = 5;    // 引数: kind
        public const int A_Kyuushu = 6;
        public const int A_Ron = 7;
        public const int A_Pon = 8;
        public const int A_Chi = 9;      // 引数: 順子の先頭の kind
        public const int A_Minkan = 10;
        public const int A_Pass = 11;
        // 卓の操作（rec* の操作の記録と QueueAction だけで使う。GetOptions には出ない）
        public const int A_Proceed = 12; // 局の結果から次の局へ（ProceedToNextRound）。席・引数は使わない（0）
        public const int A_EndNoPlayer = 13; // 卓の人が居なくなったので打ち切る（EndNoPlayer）。席・引数は使わない（0）

        // イベントの種類（evType）。各イベントは seat・a・b・c・d の 5 つの int を持つ
        public const int E_GameStart = 1;   // seat=起家 a=シード
        public const int E_RoundStart = 2;  // seat=親 a=局の番号(0 東1〜7 南4) b=本場 c=供託の本数
        public const int E_Dora = 3;        // a=ドラ表示牌の id b=何枚目(0〜)
        public const int E_Draw = 4;        // seat a=牌の id b=1 なら嶺上
        public const int E_Discard = 5;     // seat a=牌の id b=1 ならツモ切り c=1 ならリーチ宣言
        public const int E_Riichi = 6;      // seat a=1 ならダブル立直（宣言牌が通って成立した時。供託 1000）
        public const int E_Call = 7;        // seat a=副露の種類(MjCalls.C_*) b=先頭の kind c=鳴いた相手 d=鳴いた牌（加槓は足した牌）の id
        public const int E_Win = 8;         // seat=和了者 a=放銃者(-1 はツモ) b=和了牌の id c=翻 d=符
        public const int E_WinDetail = 9;   // seat a=MjYaku.L_* b=役満の倍数 c=基本点 d=和了者が受け取った点（本場・供託を含む）
        public const int E_Yaku = 10;       // seat a=役の番号(MjYaku.Y_*) b=翻（ドラ・赤・裏も 1 行ずつ）
        public const int E_Exhaustive = 11; // a=テンパイの席のビット（1<<席）
        public const int E_Abort = 12;      // seat=宣言者 a=1 九種九牌
        public const int E_Score = 13;      // seat a=増減 b=後の点 c=理由(1 和了 2 テンパイ料 3 リーチ 4 終局の供託 5 流し満貫)
        public const int E_RoundEnd = 14;   // seat=親 a=1 なら連荘 b=次の局の番号 c=次の本場
        public const int E_GameEnd = 15;    // a=理由(0 南 4 局の終わり 1 トビ 2 オーラスの和了止め 3 人が居なくなった打ち切り End_NoPlayer)
        public const int E_Rank = 16;       // seat a=順位(0 が 1 位) b=最終の点
        public const int E_Nagashi = 17;    // seat（流し満貫。荒牌流局の E_Exhaustive の直後。点は E_Score の理由 5）
        public const int E_Pao = 18;        // seat=鳴いた人 a=責任払いの人（鳴かせた人） b=役(MjYaku.Y_Daisangen / Y_Daisuushii)
        public const int E_Atamahane = 19;  // seat=ロンを選んだのに頭ハネで外れた人 a=上がった人（E_Win の直前）
        public const int E_ChiLost = 20;    // seat=チーを選んだのに、ほかの人のポン・カン・ロンが先になって無くなった人 a=その人 b=その操作（A_Pon・A_Minkan・A_Ron）。本人の画面だけに出す

        // 途中流局の理由（E_Abort の a）
        public const int Abort_Kyuushu = 1;      // 九種九牌
        public const int Abort_Suufon = 2;       // 四風連打
        public const int Abort_SuuchaRiichi = 3; // 四家立直
        public const int Abort_Suukaikan = 4;    // 四開槓（2 人以上で 4 回のカン）

        // 終局の理由
        public const int End_Normal = 0;
        public const int End_Tobi = 1;
        public const int End_AgariYame = 2;
        public const int End_NoPlayer = 3; // 対局の途中で、卓の人が全員居なくなった

        const int RiverMax = 32;
        const int OptMax = 64;

        // ---------------- 対局の状態 ----------------
        [System.NonSerialized] public int phase;
        [System.NonSerialized] public int gameSeed;
        [System.NonSerialized] public int startDealer;    // 起家
        [System.NonSerialized] public int[] scores;       // 4
        [System.NonSerialized] public int roundIndex;     // 0 東 1 局 … 7 南 4 局
        [System.NonSerialized] public int honba;
        [System.NonSerialized] public int kyotaku;        // 供託の本数（1 本 1000 点）
        [System.NonSerialized] public int roundCounter;   // 何局目か（山のシードに使う）
        [System.NonSerialized] public int endReason;      // 終局の理由（End_*）
        [System.NonSerialized] public int nextRoundIndex;
        [System.NonSerialized] public int nextHonba;

        // ---------------- 局の状態 ----------------
        [System.NonSerialized] public int dealer;
        [System.NonSerialized] public int[] hand;         // 席*14 + i。牌の id（手の中だけ。並びは入った順）
        [System.NonSerialized] public int[] handLen;      // 4
        [System.NonSerialized] public int[] meldType;     // 席*4 + m。MjCalls.C_*
        [System.NonSerialized] public int[] meldKind;     // 席*4 + m。チーは順子の先頭
        [System.NonSerialized] public int[] meldFrom;     // 席*4 + m。鳴いた相手（暗槓は自分）
        [System.NonSerialized] public int[] meldIds;      // 席*16 + m*4 + i。使わない所は -1
        [System.NonSerialized] public int[] meldCalledId; // 席*4 + m。鳴いた牌の id（暗槓は -1）
        [System.NonSerialized] public int[] meldCount;    // 4
        [System.NonSerialized] public int[] rvId;         // 席*32 + i。河の牌の id
        [System.NonSerialized] public bool[] rvCalled;    // 鳴かれた牌
        [System.NonSerialized] public bool[] rvTsumogiri;
        [System.NonSerialized] public bool[] rvRiichi;    // リーチの宣言牌
        [System.NonSerialized] public int[] rvLen;        // 4
        [System.NonSerialized] public bool[] riichi;      // 4。成立したリーチ
        [System.NonSerialized] public bool[] doubleRiichi;
        [System.NonSerialized] public bool[] ippatsu;
        [System.NonSerialized] public bool[] sameTurnMissed;  // 同巡の見逃し（自分のツモで消える）
        [System.NonSerialized] public bool[] riichiMissed;    // リーチ後の見逃し（局の終わりまで）
        [System.NonSerialized] public bool uninterrupted;     // まだ誰も鳴いていない（ダブル立直・天和・地和・九種九牌の条件）
        [System.NonSerialized] public int turnSeat;
        [System.NonSerialized] public int drawnId;            // 今ツモった牌（鳴いた直後は -1）
        [System.NonSerialized] public bool isRinshan;         // 今のツモは嶺上牌
        [System.NonSerialized] public bool[] forbidden;       // 34。鳴いた直後に切れない kind（喰い替え）
        [System.NonSerialized] public int riichiPendingSeat;  // 宣言牌が応答待ちのリーチ（-1 は無し）
        [System.NonSerialized] public bool riichiPendingDouble;
        [System.NonSerialized] public int pendingKanDora;     // 明槓・加槓のカンドラ（打牌の後にめくる）

        // 応答待ち
        [System.NonSerialized] public int respDiscarder;
        [System.NonSerialized] public int respTileId;
        [System.NonSerialized] public bool respChankan;       // 加槓への応答（ロンだけ）
        [System.NonSerialized] public bool[] respHas;         // 4。何かの操作ができる
        [System.NonSerialized] public bool[] respDone;        // 4。決めた
        [System.NonSerialized] public int[] respAct;          // 4。A_Ron / A_Pon / A_Chi / A_Minkan / A_Pass
        [System.NonSerialized] public int[] respArg;
        [System.NonSerialized] public bool[] respCanRon;
        [System.NonSerialized] public bool[] respIsWait;      // 待ちの牌だった（見逃しの印に使う）
        [System.NonSerialized] public bool[] respCanPon;
        [System.NonSerialized] public bool[] respCanMinkan;
        [System.NonSerialized] public int[] respChi;          // 席*3 + i。チーの先頭の kind
        [System.NonSerialized] public int[] respChiN;
        [System.NonSerialized] int kakanSeat;

        // 分けた段階（splitTicks）
        const int PS_Responses = 1; // 打牌（加槓）への応答の判定
        const int PS_Resolve = 2;   // 応答の決定（ロン・鳴き・途中流局・荒牌流局）
        const int PS_Draw = 3;      // 次の人のツモ
        [System.NonSerialized] int pendStage;
        [System.NonSerialized] int pendDiscarder;
        [System.NonSerialized] int pendTile;
        [System.NonSerialized] bool pendChankan;
        [System.NonSerialized] int pendDrawSeat;

        // 責任払い（包）。席ごと: 大三元・大四喜を確定させる鳴きをさせた人（-1 は無し）と、その役
        [System.NonSerialized] public int[] paoSeat;
        [System.NonSerialized] public int[] paoYaku;

        // 時間切れの既定の操作（GetDefaultAction の結果）
        [System.NonSerialized] public int defaultType;
        [System.NonSerialized] public int defaultArg;

        // ---------------- 操作の一覧（GetOptions の結果） ----------------
        [System.NonSerialized] public int optCount;
        [System.NonSerialized] public int optSeat;
        [System.NonSerialized] public int[] optType;      // A_*
        [System.NonSerialized] public int[] optArg;       // SubmitAction に渡す引数
        [System.NonSerialized] public int[] optReason;    // i*4 + j。手から使う牌の id（ポンなら同じ牌 2 枚・チーなら残りの 2 枚・カンなら 4 枚/1 枚）。無しは -1
        [System.NonSerialized] public int[] optInfoA;     // ロン・ツモ: 翻。九種九牌: 么九牌の種類の数。加槓: 副露の番号
        [System.NonSerialized] public int[] optInfoB;     // ロン・ツモ: 符
        [System.NonSerialized] public int[] optInfoC;     // ロン・ツモ: もらえる点（本場・供託を含む。裏ドラは含まない）
        [System.NonSerialized] public int[] optWaitStart; // リーチ: 宣言牌を切った後の待ち（optWaits の位置）。ロン: 今の待ち
        [System.NonSerialized] public int[] optWaitN;
        [System.NonSerialized] public int[] optWaits;     // kind の並び
        [System.NonSerialized] int optWaitUsed;
        [System.NonSerialized] public int optYakuCount;   // ロン・ツモの役（裏ドラを除く）
        [System.NonSerialized] public int[] optYakuId;
        [System.NonSerialized] public int[] optYakuHan;

        // ---------------- イベントの配列 ----------------
        [System.NonSerialized] public int evCount;
        [System.NonSerialized] public int[] evType;
        [System.NonSerialized] public int[] evSeat;
        [System.NonSerialized] public int[] evA;
        [System.NonSerialized] public int[] evB;
        [System.NonSerialized] public int[] evC;
        [System.NonSerialized] public int[] evD;

        // ---------------- 席の操作の記録（受け付けた物だけ）・再生用の記録 ----------------
        [System.NonSerialized] public int logCount;
        [System.NonSerialized] public int[] logSeat;
        [System.NonSerialized] public int[] logType;
        [System.NonSerialized] public int[] logArg;
        [System.NonSerialized] int qHead;
        [System.NonSerialized] int qCount;
        [System.NonSerialized] int[] qSeat;
        [System.NonSerialized] int[] qType;
        [System.NonSerialized] int[] qArg;
        [System.NonSerialized] public int queueRejected;  // 再生で合わなかった操作の数（0 でなければ食い違い）

        // ---------------- 全部の操作の記録（席の操作・卓の操作。同期で送る記録） ----------------
        // 受け付けた順。同じ StartGame の引数で、この記録を別の MjGame に QueueAction で入れると同じ進行になる。
        [System.NonSerialized] public int recCount;
        [System.NonSerialized] public int[] recSeat;
        [System.NonSerialized] public int[] recType;
        [System.NonSerialized] public int[] recArg;

        // ---------------- 計測 ----------------
        [System.NonSerialized] public int statBadWin;     // 和了の処理で MjYaku が役無しと判定した数（0 のはず）

        // 作業用
        [System.NonSerialized] int[] tc;
        [System.NonSerialized] int[] tMc;
        [System.NonSerialized] int[] tMt;
        [System.NonSerialized] int[] tMk;
        [System.NonSerialized] int[] tKinds;
        [System.NonSerialized] int[] tRiichiKinds;
        [System.NonSerialized] int[] deltas;
        [System.NonSerialized] bool inited;

        // =====================================================================
        // 初期化
        // =====================================================================

        public void Init()
        {
            if (inited) return;
            inited = true;
            scores = new int[4];
            hand = new int[56];
            handLen = new int[4];
            meldType = new int[16];
            meldKind = new int[16];
            meldFrom = new int[16];
            meldIds = new int[64];
            meldCalledId = new int[16];
            meldCount = new int[4];
            rvId = new int[4 * RiverMax];
            rvCalled = new bool[4 * RiverMax];
            rvTsumogiri = new bool[4 * RiverMax];
            rvRiichi = new bool[4 * RiverMax];
            rvLen = new int[4];
            riichi = new bool[4];
            doubleRiichi = new bool[4];
            ippatsu = new bool[4];
            sameTurnMissed = new bool[4];
            riichiMissed = new bool[4];
            forbidden = new bool[34];
            respHas = new bool[4];
            respDone = new bool[4];
            respAct = new int[4];
            respArg = new int[4];
            respCanRon = new bool[4];
            respIsWait = new bool[4];
            respCanPon = new bool[4];
            respCanMinkan = new bool[4];
            respChi = new int[12];
            respChiN = new int[4];
            optType = new int[OptMax];
            optArg = new int[OptMax];
            optReason = new int[OptMax * 4];
            optInfoA = new int[OptMax];
            optInfoB = new int[OptMax];
            optInfoC = new int[OptMax];
            optWaitStart = new int[OptMax];
            optWaitN = new int[OptMax];
            optWaits = new int[OptMax * 34];
            optYakuId = new int[32];
            optYakuHan = new int[32];
            evType = new int[1024];
            evSeat = new int[1024];
            evA = new int[1024];
            evB = new int[1024];
            evC = new int[1024];
            evD = new int[1024];
            logSeat = new int[256];
            logType = new int[256];
            logArg = new int[256];
            qSeat = new int[256];
            qType = new int[256];
            qArg = new int[256];
            recSeat = new int[1024];
            recType = new int[1024];
            recArg = new int[1024];
            tc = new int[34];
            tMc = new int[34];
            tMt = new int[4];
            tMk = new int[4];
            tKinds = new int[RiverMax];
            tRiichiKinds = new int[34];
            deltas = new int[4];
            paoSeat = new int[4];
            paoYaku = new int[4];
            agari.EnsureInit();
            calls.EnsureInit();
            yaku.EnsureInit();
            phase = P_Idle;
        }

        /// <summary>
        /// 対局を始める。4 席とも人の席。firstDealer は起家（0〜3）。同じ引数と同じ操作の記録なら同じ進行になる。
        /// </summary>
        public void StartGame(int seed, int firstDealer)
        {
            Init();
            gameSeed = seed;
            startDealer = firstDealer & 3;
            for (int s = 0; s < 4; s++) scores[s] = StartScore;
            roundIndex = 0;
            honba = 0;
            kyotaku = 0;
            roundCounter = 0;
            endReason = -1;
            evCount = 0;
            logCount = 0;
            recCount = 0;
            pendStage = 0;
            qHead = 0;
            qCount = 0;
            queueRejected = 0;
            statBadWin = 0;
            AddEv(E_GameStart, startDealer, seed, 0, 0, 0);
            StartRound();
        }

        /// <summary>局の結果（P_RoundEnd）から次の局へ進む。autoProceed なら Tick が呼ぶ。</summary>
        public void ProceedToNextRound()
        {
            if (phase != P_RoundEnd) return;
            AppendRec(0, A_Proceed, 0);
            roundIndex = nextRoundIndex;
            honba = nextHonba;
            StartRound();
        }

        /// <summary>
        /// 初心者卓のルール: トビ無し（点が 0 を割っても最後まで打つ）。表示側はヒントを多めに出す。StartGame の前に、全員のクライアントで同じ値を入れる（NetTable は同期した値を入れる）。
        /// </summary>
        [System.NonSerialized] public bool beginnerRules;

        /// <summary>最後の局の番号: 3 東風戦（東 4 局）・7 半荘（南 4 局）・15 一荘戦（北 4 局）。StartGame の前に入れる。</summary>
        [System.NonSerialized] public int lastRound = LastRoundIndex;
        /// <summary>トビ無し（初心者卓のほかの扱いは変えずに、トビ無しだけを入れたいときに使う）。</summary>
        [System.NonSerialized] public bool noTobi;

        public const int Len_Hanchan = 0, Len_Tonpu = 1, Len_Iichan = 2;
        public static int LastRoundOfLength(int len) { return len == Len_Tonpu ? 3 : (len == Len_Iichan ? 15 : LastRoundIndex); }

        /// <summary>
        /// 同期したルールの値を入れる。bit 0 初心者卓・bit 1〜2 局の数（0 半荘・1 東風戦・2 一荘戦）。
        /// StartGame の前に、全員のクライアントで同じ値を入れる。
        /// </summary>
        public void ApplyRules(int rules)
        {
            beginnerRules = (rules & 1) != 0;
            lastRound = LastRoundOfLength((rules >> 1) & 3);
        }

        void StartRound()
        {
            dealer = (startDealer + roundIndex) % 4;
            int wallSeed = gameSeed * 1000003 + roundCounter * 7919 + 1;
            wall.Init(wallSeed);
            roundCounter++;
            for (int s = 0; s < 4; s++)
            {
                handLen[s] = 0;
                meldCount[s] = 0;
                rvLen[s] = 0;
                riichi[s] = false;
                doubleRiichi[s] = false;
                ippatsu[s] = false;
                sameTurnMissed[s] = false;
                riichiMissed[s] = false;
                paoSeat[s] = -1;
                paoYaku[s] = -1;
            }
            for (int i = 0; i < 64; i++) meldIds[i] = -1;
            for (int k = 0; k < 34; k++) forbidden[k] = false;
            uninterrupted = true;
            riichiPendingSeat = -1;
            riichiPendingDouble = false;
            pendingKanDora = 0;
            drawnId = -1;
            isRinshan = false;
            // 配牌（親から 13 枚ずつ。1 枚ずつ順に配る）
            for (int r = 0; r < 13; r++)
                for (int j = 0; j < 4; j++)
                {
                    int s = (dealer + j) % 4;
                    AddToHand(s, wall.Draw());
                }
            int ind = wall.GetDoraIndicator(0);
            AddEv(E_RoundStart, dealer, roundIndex, honba, kyotaku, 0);
            AddEv(E_Dora, -1, ind, 0, 0, 0);
            DoDraw(dealer, false);
        }

        // =====================================================================
        // 毎フレーム
        // =====================================================================

        /// <summary>1 フレームに 1 回呼ぶ。QueueAction で積まれた操作を入れ、分けた段階を進める。席の手番では何もしない（SubmitAction を待つ）。</summary>
        public void Tick()
        {
            if (!inited) return;
            // 分けた段階（打牌の後の応答の判定・応答の決定・次のツモ）が残っていれば、1 回の Tick で 1 段階だけ進める。
            // 積まれた操作があるときは、残りの段階を全部済ませてから入れる（ApplyQueued の中）
            if (pendStage != 0 && qCount == 0) { RunPendingStep(); return; }
            ApplyQueued();
            if (pendStage != 0) return;
            if (phase == P_RoundEnd && autoProceed && qCount == 0) ProceedToNextRound();
            if (!splitTicks) FlushPending();
        }

        // ---------------- 分けた段階（splitTicks） ----------------

        /// <summary>まだ済んでいない段階があるか（splitTicks のとき、打牌の後の応答の判定・応答の決定・次のツモ）。あれば次の Tick で進む。</summary>
        public bool HasPendingSteps()
        {
            return pendStage != 0;
        }

        void PendResponses(int d, int id, bool chankan)
        {
            pendDiscarder = d;
            pendTile = id;
            pendChankan = chankan;
            pendStage = PS_Responses;
        }

        void PendResolve()
        {
            pendStage = PS_Resolve;
        }

        void PendDraw(int s)
        {
            pendDrawSeat = s;
            pendStage = PS_Draw;
        }

        /// <summary>残っている段階を 1 つ進める。</summary>
        void RunPendingStep()
        {
            int st = pendStage;
            pendStage = 0;
            if (st == PS_Responses) StartResponses(pendDiscarder, pendTile, pendChankan);
            else if (st == PS_Resolve) ResolveResponses();
            else if (st == PS_Draw) DoDraw(pendDrawSeat, false);
        }

        /// <summary>残っている段階を全部済ませる（分けない場合と同じ所まで進める）。</summary>
        void FlushPending()
        {
            int guard = 0;
            while (pendStage != 0 && guard < 8) { RunPendingStep(); guard++; }
        }

        /// <summary>その席の操作を待っているか（CanAct と同じ）。</summary>
        public bool IsWaitingFor(int seat)
        {
            return CanAct(seat);
        }

        /// <summary>その席の操作を今受け付けられるか（手番か、応答で何か選べてまだ決めていない）。</summary>
        public bool CanAct(int seat)
        {
            if (!inited || seat < 0 || seat > 3) return false;
            if (pendStage != 0) return false;
            if (phase == P_Turn || phase == P_AfterCall) return turnSeat == seat;
            if (phase == P_Respond) return respHas[seat] && !respDone[seat];
            return false;
        }

        /// <summary>
        /// 対局の途中で、卓の人が全員居なくなったので打ち切る（その時の点で順位を出す）。rec* に A_EndNoPlayer として積む。
        /// 人が居なくなったかは呼ぶ側（卓の Owner）が決める。対局中でなければ false。
        /// </summary>
        public bool EndNoPlayer()
        {
            if (!inited) return false;
            if (phase == P_Idle || phase == P_GameEnd) return false;
            FlushPending();
            if (phase == P_Idle || phase == P_GameEnd) return false;
            AppendRec(0, A_EndNoPlayer, 0);
            EndGame(End_NoPlayer);
            return true;
        }

        /// <summary>
        /// 時間切れのときの、その席の今の既定の操作を defaultType・defaultArg に入れて、種類を返す（無ければ A_None）。
        /// ツモの後（リーチ中を含む）: ツモ切り。鳴いた直後: 切れる牌のうち手の並びで最後の物。応答待ち: 何もしない。
        /// ツモ・ロンは選ばない（和了は人が選ぶ）。今の状態だけで決まるので、どのクライアントでも同じ結果になる。
        /// </summary>
        public int GetDefaultAction(int seat)
        {
            defaultType = A_None;
            defaultArg = -1;
            if (!inited || seat < 0 || seat > 3) return A_None;
            if (pendStage != 0) return A_None;
            if ((phase == P_Turn || phase == P_AfterCall) && turnSeat == seat)
            {
                if (phase == P_Turn && drawnId >= 0) { defaultType = A_Discard; defaultArg = drawnId; return A_Discard; }
                int b = seat * 14;
                for (int j = handLen[seat] - 1; j >= 0; j--)
                {
                    int id = hand[b + j];
                    if (forbidden[id / 4]) continue;
                    defaultType = A_Discard;
                    defaultArg = id;
                    return A_Discard;
                }
                return A_None;
            }
            if (phase == P_Respond && respHas[seat] && !respDone[seat])
            {
                defaultType = A_Pass;
                defaultArg = -1;
                return A_Pass;
            }
            return A_None;
        }

        /// <summary>
        /// 時間切れの操作をする: GetDefaultAction の操作を SubmitAction で入れる（rec* にふつうの操作として積まれる）。
        /// 受け付けられたら true。卓の Owner が呼ぶ（いつ呼ぶか・秒数は Net・Table の側で決める）。
        /// </summary>
        public bool SubmitDefaultAction(int seat)
        {
            int t = GetDefaultAction(seat);
            if (t == A_None) return false;
            return SubmitAction(seat, t, defaultArg);
        }

        /// <summary>QueueAction で積んで、まだ入っていない操作の数。</summary>
        public int QueuePending()
        {
            return qCount;
        }

        // =====================================================================
        // 人の操作
        // =====================================================================

        /// <summary>
        /// 人の操作を受ける。今その席が出せる操作（GetOptions の一覧）にあれば実行して true。
        /// 受け付けた操作は log* に積まれる（同期でほかのクライアントへ送る記録）。
        /// 引数が要らない操作（ツモ・ロン・ポン・明槓・九種九牌・何もしない）は arg を見ない。
        /// </summary>
        public bool SubmitAction(int seat, int type, int arg)
        {
            if (!inited || seat < 0 || seat > 3) return false;
            // 分けた段階が残っていれば先に済ませる（卓の Owner で、席の人の操作が届いたときなど）
            if (pendStage != 0) FlushPending();
            if (!CanAct(seat)) return false;
            // 確かめる操作の種類だけを数える。ほかの種類の重い計算（ツモ・ロンの役の評価、リーチの待ち）を省く。
            // 合う候補の探し方は同じなので結果は変わらない（門前のテンパイが続くと、再生の打牌ごとにリーチの待ちを数えて Udon で重くなるため）
            optOnly = type + 1;
            int n = GetOptions(seat);
            optOnly = 0;
            int hit = -1;
            for (int i = 0; i < n; i++)
            {
                if (optType[i] != type) continue;
                if (NeedsArg(type) && optArg[i] != arg) continue;
                hit = i;
                break;
            }
            if (hit < 0) return false;
            int useArg = optArg[hit];
            AppendLog(seat, type, useArg);
            AppendRec(seat, type, useArg);
            if (phase == P_Respond)
            {
                respAct[seat] = type;
                respArg[seat] = useArg;
                respDone[seat] = true;
                if (AllResponded()) PendResolve();
                if (!splitTicks) FlushPending();
                return true;
            }
            if (type == A_Discard) DoDiscard(seat, useArg, false);
            else if (type == A_Riichi) DoDiscard(seat, useArg, true);
            else if (type == A_Tsumo) Win(seat, -1, drawnId, false);
            else if (type == A_Ankan) DoAnkan(seat, useArg);
            else if (type == A_Kakan) DoKakan(seat, useArg);
            else if (type == A_Kyuushu) DoKyuushu(seat);
            if (!splitTicks) FlushPending();
            return true;
        }

        /// <summary>
        /// 見学者などの再生用。送られてきた人の操作をキューに積み、その席の手番が来たら Tick が SubmitAction する。
        /// 合わなかった操作は捨てて queueRejected を増やす。
        /// </summary>
        public void QueueAction(int seat, int type, int arg)
        {
            if (qHead + qCount >= qSeat.Length)
            {
                // 詰め直す・広げる
                int cap = qSeat.Length;
                if (qCount * 2 >= cap) cap = cap * 2;
                int[] ns = new int[cap]; int[] nt = new int[cap]; int[] na = new int[cap];
                for (int i = 0; i < qCount; i++) { ns[i] = qSeat[qHead + i]; nt[i] = qType[qHead + i]; na[i] = qArg[qHead + i]; }
                qSeat = ns; qType = nt; qArg = na; qHead = 0;
            }
            int p = qHead + qCount;
            qSeat[p] = seat; qType[p] = type; qArg[p] = arg;
            qCount++;
        }

        void ApplyQueued()
        {
            while (qCount > 0)
            {
                if (pendStage != 0) FlushPending();
                int s = qSeat[qHead];
                int t = qType[qHead];
                int a = qArg[qHead];
                if (t == A_Proceed)
                {
                    if (phase != P_RoundEnd) return;
                    qHead++;
                    qCount--;
                    ProceedToNextRound();
                    continue;
                }
                if (t == A_EndNoPlayer)
                {
                    qHead++;
                    qCount--;
                    if (!EndNoPlayer()) queueRejected++;
                    continue;
                }
                if (!CanAct(s)) return;
                qHead++;
                qCount--;
                if (!SubmitAction(s, t, a)) queueRejected++;
            }
        }

        void AppendRec(int seat, int type, int arg)
        {
            if (recCount >= recSeat.Length)
            {
                int n = recSeat.Length * 2;
                recSeat = Grow(recSeat, n);
                recType = Grow(recType, n);
                recArg = Grow(recArg, n);
            }
            recSeat[recCount] = seat;
            recType[recCount] = type;
            recArg[recCount] = arg;
            recCount++;
        }

        bool NeedsArg(int type)
        {
            return type == A_Discard || type == A_Riichi || type == A_Ankan || type == A_Kakan || type == A_Chi;
        }

        void AppendLog(int seat, int type, int arg)
        {
            if (logCount >= logSeat.Length)
            {
                int n = logSeat.Length * 2;
                logSeat = Grow(logSeat, n);
                logType = Grow(logType, n);
                logArg = Grow(logArg, n);
            }
            logSeat[logCount] = seat;
            logType[logCount] = type;
            logArg[logCount] = arg;
            logCount++;
        }

        // =====================================================================
        // 操作の一覧（表示と検証で共通）
        // =====================================================================

        /// <summary>
        /// 今その席が出せる操作の一覧を opt* に入れて、数を返す（出せなければ 0）。
        /// 操作ごとの付帯情報: optReason（ポンの 2 枚など）・optInfoA〜C（翻・符・点）・optWaits（リーチ後の待ち）・optYaku*（ロン・ツモの役）。
        /// </summary>
        [System.NonSerialized] int optOnly; // 0 は全部（表示用）。SubmitAction が確かめる操作の種類 + 1 を入れる（既定値 0 で全部になるように +1）

        public int GetOptions(int seat)
        {
            int optFor = optOnly - 1;
            optCount = 0;
            if (pendStage != 0) return 0;
            optSeat = seat;
            optWaitUsed = 0;
            optYakuCount = 0;
            if (!inited || seat < 0 || seat > 3) return 0;
            if ((phase == P_Turn || phase == P_AfterCall) && turnSeat == seat)
            {
                CountsOf(seat, tc);
                int b = seat * 14;
                int n = handLen[seat];
                if (phase == P_Turn)
                {
                    // ツモ
                    if ((optFor < 0 || optFor == A_Tsumo) && TsumoShapeOk(seat, tc))
                    {
                        SetupYaku(seat, drawnId, true, false, false);
                        if (yaku.Evaluate())
                        {
                            yaku.CalcPayments(seat, -1, dealer, honba, kyotaku, deltas);
                            int o = AddOpt(A_Tsumo, drawnId);
                            optInfoA[o] = yaku.outHan; optInfoB[o] = yaku.outFu; optInfoC[o] = deltas[seat];
                            CopyYakuToOpt();
                        }
                    }
                    // 九種九牌
                    if (uninterrupted && rvLen[seat] == 0 && !isRinshan && calls.IsKyuushu(tc))
                    {
                        int o = AddOpt(A_Kyuushu, -1);
                        optInfoA[o] = YaochuKinds(tc);
                    }
                    // カン
                    int mc = SeatMelds(seat);
                    int kn = (optFor >= 0 && optFor != A_Ankan && optFor != A_Kakan) ? 0 : calls.FindSelfKans(tc, drawnId >= 0 ? drawnId / 4 : -1, riichi[seat], wall.CanKan(), tMt, tMk, mc);
                    for (int i = 0; i < kn; i++)
                    {
                        int kk = calls.kanKinds[i];
                        int mi = calls.kanMeldIndex[i];
                        int o = AddOpt(mi < 0 ? A_Ankan : A_Kakan, kk);
                        optInfoA[o] = mi;
                        int r = 0;
                        for (int j = 0; j < n && r < 4; j++) if (hand[b + j] / 4 == kk) { optReason[o * 4 + r] = hand[b + j]; r++; }
                    }
                    // リーチ
                    if ((optFor < 0 || optFor == A_Riichi) && RiichiBaseOk(seat))
                    {
                        agari.MeldsToCounts(tMt, tMk, SeatMelds(seat), tMc);
                        int rn = calls.FindRiichiDiscardsWithMelds(tc, tMc);
                        for (int i = 0; i < rn; i++) tRiichiKinds[i] = calls.riichiDiscards[i];
                        for (int j = 0; j < n; j++)
                        {
                            int id = hand[b + j];
                            int k = id / 4;
                            bool ok = false;
                            for (int i = 0; i < rn; i++) if (tRiichiKinds[i] == k) ok = true;
                            if (!ok) continue;
                            int o = AddOpt(A_Riichi, id);
                            optReason[o * 4] = id;
                            if (optFor >= 0) continue; // 操作の確認（SubmitAction）では待ちの一覧は要らない
                            tc[k]--;
                            agari.CalcWaits(tc);
                            tc[k]++;
                            StoreWaits(o);
                        }
                    }
                }
                // 打牌
                for (int j = 0; j < n; j++)
                {
                    int id = hand[b + j];
                    if (phase == P_Turn && riichi[seat] && id != drawnId) continue;
                    if (phase == P_AfterCall && forbidden[id / 4]) continue;
                    int o = AddOpt(A_Discard, id);
                    optReason[o * 4] = id;
                }
                return optCount;
            }
            if (phase == P_Respond && respHas[seat] && !respDone[seat])
            {
                int id = respTileId;
                int k = id / 4;
                int b = seat * 14;
                int n = handLen[seat];
                if (respCanRon[seat] && (optFor < 0 || optFor == A_Ron))
                {
                    SetupYaku(seat, id, false, respChankan, false);
                    if (yaku.Evaluate())
                    {
                        yaku.CalcPayments(seat, respDiscarder, dealer, honba, kyotaku, deltas);
                        int o = AddOpt(A_Ron, id);
                        optInfoA[o] = yaku.outHan; optInfoB[o] = yaku.outFu; optInfoC[o] = deltas[seat];
                        CopyYakuToOpt();
                        if (optFor < 0)
                        {
                            CountsOf(seat, tc);
                            agari.CalcWaits(tc);
                            StoreWaits(o);
                        }
                    }
                }
                if (respCanPon[seat])
                {
                    int o = AddOpt(A_Pon, id);
                    int r = 0;
                    for (int j = 0; j < n && r < 2; j++) if (hand[b + j] / 4 == k) { optReason[o * 4 + r] = hand[b + j]; r++; }
                }
                if (respCanMinkan[seat])
                {
                    int o = AddOpt(A_Minkan, id);
                    int r = 0;
                    for (int j = 0; j < n && r < 3; j++) if (hand[b + j] / 4 == k) { optReason[o * 4 + r] = hand[b + j]; r++; }
                }
                for (int i = 0; i < respChiN[seat]; i++)
                {
                    int st = respChi[seat * 3 + i];
                    int o = AddOpt(A_Chi, st);
                    int r = 0;
                    for (int t = st; t <= st + 2; t++)
                    {
                        if (t == k) continue;
                        int pick = FindIdOfKind(seat, t, -1);
                        optReason[o * 4 + r] = pick;
                        r++;
                    }
                }
                AddOpt(A_Pass, -1);
                return optCount;
            }
            return 0;
        }

        int AddOpt(int type, int arg)
        {
            int o = optCount;
            if (o >= OptMax) o = OptMax - 1;
            optType[o] = type;
            optArg[o] = arg;
            for (int j = 0; j < 4; j++) optReason[o * 4 + j] = -1;
            optInfoA[o] = 0; optInfoB[o] = 0; optInfoC[o] = 0;
            optWaitStart[o] = optWaitUsed; optWaitN[o] = 0;
            if (optCount < OptMax) optCount++;
            return o;
        }

        void StoreWaits(int o)
        {
            optWaitStart[o] = optWaitUsed;
            int wn = agari.waitCount;
            for (int i = 0; i < wn; i++)
            {
                if (optWaitUsed >= optWaits.Length) break;
                optWaits[optWaitUsed] = agari.waitKinds[i];
                optWaitUsed++;
            }
            optWaitN[o] = optWaitUsed - optWaitStart[o];
        }

        void CopyYakuToOpt()
        {
            int n = yaku.outYakuCount;
            if (n > optYakuId.Length) n = optYakuId.Length;
            for (int i = 0; i < n; i++) { optYakuId[i] = yaku.outYakuId[i]; optYakuHan[i] = yaku.outYakuHan[i]; }
            optYakuCount = n;
        }

        int YaochuKinds(int[] c)
        {
            int n = 0;
            for (int k = 0; k < 34; k++)
            {
                if (c[k] <= 0) continue;
                if (k >= 27 || k % 9 == 0 || k % 9 == 8) n++;
            }
            return n;
        }

        bool RiichiBaseOk(int seat)
        {
            return !riichi[seat] && phase == P_Turn && IsMenzen(seat) && scores[seat] >= 1000 && wall.Remaining() >= 4;
        }

        // =====================================================================
        // 局の流れ
        // =====================================================================

        void DoDraw(int s, bool rinshan)
        {
            int id = rinshan ? wall.DrawRinshan() : wall.Draw();
            if (id < 0) { Exhaustive(); return; }
            AddToHand(s, id);
            drawnId = id;
            isRinshan = rinshan;
            turnSeat = s;
            sameTurnMissed[s] = false;
            phase = P_Turn;
            AddEv(E_Draw, s, id, rinshan ? 1 : 0, 0, 0);
        }

        void DoDiscard(int s, int id, bool declareRiichi)
        {
            bool tsumogiri = phase == P_Turn && id == drawnId;
            RemoveFromHand(s, id);
            // 同巡の見逃しは自分の打牌で消える（チー・ポンの後の打牌を含む）
            sameTurnMissed[s] = false;
            if (riichi[s]) ippatsu[s] = false; // リーチの後の自分の打牌で一発が消える
            riichiPendingSeat = declareRiichi ? s : -1;
            riichiPendingDouble = declareRiichi && uninterrupted && rvLen[s] == 0;
            int n = rvLen[s];
            if (n < RiverMax)
            {
                int i = s * RiverMax + n;
                rvId[i] = id;
                rvCalled[i] = false;
                rvTsumogiri[i] = tsumogiri;
                rvRiichi[i] = declareRiichi;
                rvLen[s] = n + 1;
            }
            for (int k = 0; k < 34; k++) forbidden[k] = false;
            drawnId = -1;
            isRinshan = false;
            AddEv(E_Discard, s, id, tsumogiri ? 1 : 0, declareRiichi ? 1 : 0, 0);
            // 明槓・加槓のカンドラは打牌の後にめくる（この打牌へのロンには数える）
            while (pendingKanDora > 0) { pendingKanDora--; RevealDora(); }
            PendResponses(s, id, false);
        }

        void StartResponses(int d, int id, bool chankan)
        {
            respDiscarder = d;
            respTileId = id;
            respChankan = chankan;
            int k = id / 4;
            bool last = wall.Remaining() == 0;
            bool any = false;
            for (int o = 0; o < 4; o++)
            {
                respHas[o] = false; respDone[o] = true; respAct[o] = A_Pass; respArg[o] = -1;
                respCanRon[o] = false; respIsWait[o] = false; respCanPon[o] = false; respCanMinkan[o] = false; respChiN[o] = 0;
                if (o == d) continue;
                respCanRon[o] = RonCheck(o, id, chankan);
                if (!chankan)
                {
                    CountsOf(o, tc);
                    respCanPon[o] = calls.CanPon(tc, k, riichi[o], last);
                    respCanMinkan[o] = calls.CanMinkan(tc, k, riichi[o], last, wall.CanKan());
                    int cn = calls.FindChi(o, d, tc, k, riichi[o], last);
                    if (cn > 3) cn = 3;
                    for (int i = 0; i < cn; i++) respChi[o * 3 + i] = calls.chiStarts[i];
                    respChiN[o] = cn;
                }
                respHas[o] = respCanRon[o] || respCanPon[o] || respCanMinkan[o] || respChiN[o] > 0;
                respDone[o] = !respHas[o];
                if (respHas[o]) any = true;
            }
            if (!any) { PendResolve(); return; }
            phase = P_Respond;
        }

        bool RonCheck(int o, int id, bool chankan)
        {
            CountsOf(o, tc);
            int k = id / 4;
            if (!agari.IsWait(tc, k)) return false;
            respIsWait[o] = true;
            int n = rvLen[o];
            for (int i = 0; i < n; i++) tKinds[i] = rvId[o * RiverMax + i] / 4;
            if (calls.IsFuriten(tc, tKinds, n, sameTurnMissed[o], riichiMissed[o])) return false;
            SetupYaku(o, id, false, chankan, false);
            return yaku.Evaluate();
        }

        bool AllResponded()
        {
            for (int o = 0; o < 4; o++) if (!respDone[o]) return false;
            return true;
        }

        /// <summary>チーを選んでいた人が、who の操作（ポン・カン・ロン）が先になって無くなったら知らせる（チーは打った人の下家だけ）</summary>
        void ChiLost(int who, int act)
        {
            int c = (respDiscarder + 1) % 4;
            if (c != who && respAct[c] == A_Chi) AddEv(E_ChiLost, c, who, act, 0, 0);
        }

        void ResolveResponses()
        {
            int d = respDiscarder;
            // ロン（頭ハネ: 放銃者の下家から順に最初の 1 人）
            for (int i = 1; i <= 3; i++)
            {
                int o = (d + i) % 4;
                if (respAct[o] == A_Ron)
                {
                    // ロンを選んだのに外れた人（頭ハネ）を知らせる
                    for (int j = i + 1; j <= 3; j++)
                    {
                        int q = (d + j) % 4;
                        if (respAct[q] == A_Ron) AddEv(E_Atamahane, q, o, 0, 0, 0);
                    }
                    ChiLost(o, A_Ron);
                    Win(o, d, respTileId, respChankan);
                    return;
                }
            }
            // 見逃しの印（respIsWait は上がれない理由の表示にも使う）
            for (int o = 0; o < 4; o++)
            {
                if (!respIsWait[o]) continue;
                sameTurnMissed[o] = true;
                if (riichi[o]) riichiMissed[o] = true;
            }
            if (respChankan) { FinishKakan(); return; }
            EstablishRiichi();
            // 途中流局（打牌が通った時点で決める。鳴きより先）
            int ab = AbortReasonAfterDiscard();
            if (ab > 0) { DoAbort(d, ab); return; }
            for (int o = 0; o < 4; o++)
            {
                if (respAct[o] == A_Pon || respAct[o] == A_Minkan) { ChiLost(o, respAct[o]); DoCall(o, respAct[o], respArg[o]); return; }
            }
            for (int o = 0; o < 4; o++)
            {
                if (respAct[o] == A_Chi) { DoCall(o, A_Chi, respArg[o]); return; }
            }
            if (wall.Remaining() <= 0) { Exhaustive(); return; }
            PendDraw((d + 1) % 4);
        }

        /// <summary>
        /// 打牌が通った（ロンが無かった）ときの途中流局の理由（無ければ 0）。
        /// 四風連打: 誰も鳴いていない 1 巡目に、4 人の 1 枚目が同じ風。四家立直: 4 人目のリーチが成立。
        /// 四開槓: カンが全員で 4 回になり、2 人以上がカンしている（1 人の 4 回は四槓子の目があるので続ける）。
        /// </summary>
        int AbortReasonAfterDiscard()
        {
            if (uninterrupted && rvLen[0] == 1 && rvLen[1] == 1 && rvLen[2] == 1 && rvLen[3] == 1)
            {
                int k0 = rvId[0] / 4;
                if (k0 >= 27 && k0 <= 30
                    && rvId[RiverMax] / 4 == k0 && rvId[2 * RiverMax] / 4 == k0 && rvId[3 * RiverMax] / 4 == k0)
                    return Abort_Suufon;
            }
            if (riichi[0] && riichi[1] && riichi[2] && riichi[3]) return Abort_SuuchaRiichi;
            int kans = 0;
            int kanSeats = 0;
            for (int s = 0; s < 4; s++)
            {
                int ks = 0;
                for (int m = 0; m < meldCount[s]; m++)
                {
                    int t = meldType[s * 4 + m];
                    if (t == MjCalls.C_Minkan || t == MjCalls.C_Ankan || t == MjCalls.C_Kakan) ks++;
                }
                kans += ks;
                if (ks > 0) kanSeats++;
            }
            if (kans >= 4 && kanSeats >= 2) return Abort_Suukaikan;
            return 0;
        }

        void DoAbort(int s, int reason)
        {
            AddEv(E_Abort, s, reason, 0, 0, 0);
            EndRound(true, true, false);
        }

        void EstablishRiichi()
        {
            int s = riichiPendingSeat;
            if (s < 0) return;
            riichiPendingSeat = -1;
            riichi[s] = true;
            doubleRiichi[s] = riichiPendingDouble;
            ippatsu[s] = true;
            scores[s] -= 1000;
            kyotaku++;
            AddEv(E_Riichi, s, riichiPendingDouble ? 1 : 0, 0, 0, 0);
            AddEv(E_Score, s, -1000, scores[s], 3, 0);
        }

        void BreakFirstTurn()
        {
            uninterrupted = false;
            for (int o = 0; o < 4; o++) ippatsu[o] = false;
        }

        void DoCall(int c, int act, int arg)
        {
            int d = respDiscarder;
            int id = respTileId;
            int k = id / 4;
            int n = rvLen[d];
            if (n > 0) rvCalled[d * RiverMax + n - 1] = true;
            BreakFirstTurn();
            int type;
            int head;
            int i0 = -1;
            int i1 = -1;
            int i2 = -1;
            if (act == A_Chi)
            {
                type = MjCalls.C_Chi;
                head = arg;
                for (int t = arg; t <= arg + 2; t++)
                {
                    if (t == k) continue;
                    int p = FindIdOfKind(c, t, -1);
                    RemoveFromHand(c, p);
                    if (i0 < 0) i0 = p; else i1 = p;
                }
            }
            else
            {
                type = act == A_Pon ? MjCalls.C_Pon : MjCalls.C_Minkan;
                head = k;
                int need = act == A_Pon ? 2 : 3;
                for (int j = 0; j < need; j++)
                {
                    int p = FindIdOfKind(c, k, -1);
                    RemoveFromHand(c, p);
                    if (j == 0) i0 = p; else if (j == 1) i1 = p; else i2 = p;
                }
            }
            int m = meldCount[c];
            int mi = c * 4 + m;
            meldType[mi] = type;
            meldKind[mi] = head;
            meldFrom[mi] = d;
            meldCalledId[mi] = id;
            int mb = c * 16 + m * 4;
            meldIds[mb] = i0; meldIds[mb + 1] = i1;
            if (act == A_Minkan) { meldIds[mb + 2] = i2; meldIds[mb + 3] = id; }
            else { meldIds[mb + 2] = id; meldIds[mb + 3] = -1; }
            meldCount[c] = m + 1;
            AddEv(E_Call, c, type, head, d, id);
            if (act != A_Chi) CheckPao(c, d, k);
            turnSeat = c;
            drawnId = -1;
            if (act == A_Minkan)
            {
                while (pendingKanDora > 0) { pendingKanDora--; RevealDora(); }
                pendingKanDora++;
                DoDraw(c, true);
                return;
            }
            int chiStart = act == A_Chi ? arg : k;
            for (int kk = 0; kk < 34; kk++) forbidden[kk] = calls.IsKuikae(type, k, chiStart, kk);
            phase = P_AfterCall;
        }

        void DoAnkan(int s, int k)
        {
            BreakFirstTurn();
            int m = meldCount[s];
            int mi = s * 4 + m;
            int mb = s * 16 + m * 4;
            for (int j = 0; j < 4; j++)
            {
                int p = FindIdOfKind(s, k, -1);
                RemoveFromHand(s, p);
                meldIds[mb + j] = p;
            }
            meldType[mi] = MjCalls.C_Ankan;
            meldKind[mi] = k;
            meldFrom[mi] = s;
            meldCalledId[mi] = -1;
            meldCount[s] = m + 1;
            AddEv(E_Call, s, MjCalls.C_Ankan, k, s, -1);
            drawnId = -1;
            // 暗槓のカンドラはすぐめくる（前の明槓の分が残っていれば先に）
            while (pendingKanDora > 0) { pendingKanDora--; RevealDora(); }
            RevealDora();
            DoDraw(s, true);
        }

        void DoKakan(int s, int k)
        {
            int m = -1;
            for (int j = 0; j < meldCount[s]; j++)
            {
                int mi0 = s * 4 + j;
                if (meldType[mi0] == MjCalls.C_Pon && meldKind[mi0] == k) { m = j; break; }
            }
            if (m < 0) return;
            int id = FindIdOfKind(s, k, -1);
            RemoveFromHand(s, id);
            int mi = s * 4 + m;
            meldType[mi] = MjCalls.C_Kakan;
            meldIds[s * 16 + m * 4 + 3] = id;
            AddEv(E_Call, s, MjCalls.C_Kakan, k, meldFrom[mi], id);
            drawnId = -1;
            kakanSeat = s;
            // 槍槓（ロンだけ）を聞く
            PendResponses(s, id, true);
        }

        void FinishKakan()
        {
            BreakFirstTurn();
            while (pendingKanDora > 0) { pendingKanDora--; RevealDora(); }
            pendingKanDora++;
            DoDraw(kakanSeat, true);
        }

        void RevealDora()
        {
            wall.RevealKanDora();
            int idx = wall.doraRevealed - 1;
            int ind = wall.GetDoraIndicator(idx);
            AddEv(E_Dora, -1, ind, idx, 0, 0);
        }

        void DoKyuushu(int s)
        {
            DoAbort(s, Abort_Kyuushu);
        }

        void Win(int w, int loser, int winId, bool chankan)
        {
            SetupYaku(w, winId, loser < 0, chankan, true);
            if (!yaku.Evaluate()) statBadWin++;
            yaku.CalcPayments(w, loser, dealer, honba, kyotaku, deltas);
            if (paoSeat[w] >= 0 && yaku.outYakuman > 0 && HasOutYaku(paoYaku[w])) PaoPayments(w, loser, paoSeat[w]);
            AddEv(E_Win, w, loser, winId, yaku.outHan, yaku.outFu);
            AddEv(E_WinDetail, w, yaku.outLimit, yaku.outYakuman, yaku.outBase, deltas[w]);
            for (int i = 0; i < yaku.outYakuCount; i++) AddEv(E_Yaku, w, yaku.outYakuId[i], yaku.outYakuHan[i], 0, 0);
            kyotaku = 0;
            riichiPendingSeat = -1;
            ApplyDeltas(1);
            EndRound(w == dealer, false, w == dealer);
        }

        bool HasOutYaku(int id)
        {
            for (int i = 0; i < yaku.outYakuCount; i++) if (yaku.outYakuId[i] == id) return true;
            return false;
        }

        /// <summary>
        /// 大三元・大四喜の確定の鳴き（ポン・明槓）を調べる。c が鳴いた人、d が鳴かせた人、k が鳴いた kind。
        /// 三元牌の 3 つ目・風牌の 4 つ目の面子がこの鳴きでできたら、d を責任払いの人にする。
        /// </summary>
        void CheckPao(int c, int d, int k)
        {
            if (k < 27 || paoSeat[c] >= 0) return;
            bool dragon = k >= 31;
            int n = 0;
            for (int m = 0; m < meldCount[c]; m++)
            {
                int mi = c * 4 + m;
                if (meldType[mi] == MjCalls.C_Chi) continue;
                int mk = meldKind[mi];
                if (dragon && mk >= 31) n++;
                if (!dragon && mk >= 27 && mk <= 30) n++;
            }
            if ((dragon && n == 3) || (!dragon && n == 4))
            {
                paoSeat[c] = d;
                paoYaku[c] = dragon ? MjYaku.Y_Daisangen : MjYaku.Y_Daisuushii;
                AddEv(E_Pao, c, d, paoYaku[c], 0, 0);
            }
        }

        /// <summary>
        /// 責任払いの点の移動を deltas に入れ直す。包の役満 1 倍分: ツモは責任払いの人が全額、ロンは放銃者と折半。
        /// ほかの役満の分（複合）は普通に払う。本場はツモなら責任払いの人、ロンなら放銃者。供託は和了者へ。和了者の受け取りは普通と同じ。
        /// </summary>
        void PaoPayments(int w, int loser, int p)
        {
            bool dw = w == dealer;
            int pBase = 8000;
            int restBase = yaku.outBase - pBase;
            if (restBase < 0) restBase = 0;
            for (int i = 0; i < 4; i++) deltas[i] = 0;
            int gain = 0;
            if (loser < 0)
            {
                for (int q = 0; q < 4; q++)
                {
                    if (q == w || restBase == 0) continue;
                    int pay = yaku.Ceil100(restBase * ((dw || q == dealer) ? 2 : 1));
                    deltas[q] -= pay;
                    gain += pay;
                }
                int pp = yaku.Ceil100(pBase * (dw ? 6 : 4)) + honba * 300;
                deltas[p] -= pp;
                gain += pp;
            }
            else
            {
                int r = yaku.Ceil100(pBase * (dw ? 6 : 4));
                int restR = restBase > 0 ? yaku.Ceil100(restBase * (dw ? 6 : 4)) : 0;
                int hb = honba * 300;
                if (p == loser) deltas[loser] -= r + restR + hb;
                else
                {
                    int half = r / 2;
                    deltas[p] -= half;
                    deltas[loser] -= r - half + restR + hb;
                }
                gain = r + restR + hb;
            }
            gain += kyotaku * 1000;
            deltas[w] += gain;
        }

        /// <summary>流し満貫か: 河が 1 枚以上で、すべて么九牌で、どれも鳴かれていない。</summary>
        public bool IsNagashi(int s)
        {
            int n = rvLen[s];
            if (n <= 0) return false;
            for (int i = 0; i < n; i++)
            {
                int j = s * RiverMax + i;
                if (rvCalled[j]) return false;
                int k = rvId[j] / 4;
                if (!(k >= 27 || k % 9 == 0 || k % 9 == 8)) return false;
            }
            return true;
        }

        void Exhaustive()
        {
            int mask = 0;
            int nt = 0;
            for (int s = 0; s < 4; s++)
            {
                CountsOf(s, tc);
                int mc = SeatMelds(s);
                agari.MeldsToCounts(tMt, tMk, mc, tMc);
                if (agari.IsTenpaiWithMelds(tc, tMc)) { mask |= 1 << s; nt++; }
            }
            AddEv(E_Exhaustive, -1, mask, 0, 0, 0);
            for (int s = 0; s < 4; s++) deltas[s] = 0;
            // 流し満貫: 満貫のツモと同じ払い（本場・供託は動かさない）。あればテンパイ料は無し
            int nagashi = 0;
            for (int s = 0; s < 4; s++)
            {
                if (!IsNagashi(s)) continue;
                nagashi++;
                AddEv(E_Nagashi, s, 0, 0, 0, 0);
                for (int q = 0; q < 4; q++)
                {
                    if (q == s) continue;
                    int pay = (s == dealer || q == dealer) ? 4000 : 2000;
                    deltas[q] -= pay;
                    deltas[s] += pay;
                }
            }
            if (nagashi > 0) ApplyDeltas(5);
            else
            {
                if (nt > 0 && nt < 4)
                {
                    int plus = 3000 / nt;
                    int minus = 3000 / (4 - nt);
                    for (int s = 0; s < 4; s++) deltas[s] = ((mask >> s) & 1) != 0 ? plus : -minus;
                }
                ApplyDeltas(2);
            }
            EndRound(((mask >> dealer) & 1) != 0, true, false);
        }

        void ApplyDeltas(int reason)
        {
            for (int s = 0; s < 4; s++)
            {
                if (deltas[s] == 0) continue;
                scores[s] += deltas[s];
                AddEv(E_Score, s, deltas[s], scores[s], reason, 0);
            }
        }

        void EndRound(bool renchan, bool isDraw, bool dealerWon)
        {
            phase = P_RoundEnd;
            if (renchan) { nextRoundIndex = roundIndex; nextHonba = honba + 1; }
            else { nextRoundIndex = roundIndex + 1; nextHonba = isDraw ? honba + 1 : 0; }
            AddEv(E_RoundEnd, dealer, renchan ? 1 : 0, nextRoundIndex, nextHonba, 0);
            int reason = -1;
            if (!beginnerRules && !noTobi) for (int s = 0; s < 4; s++) if (scores[s] < 0) reason = End_Tobi; // 初心者卓はトビ無し（点が 0 を割っても最後まで打つ）
            if (reason < 0 && roundIndex >= lastRound)
            {
                if (!renchan) reason = End_Normal;
                else if (dealerWon && RankOf(dealer) == 0) reason = End_AgariYame;
            }
            if (reason >= 0) EndGame(reason);
        }

        void EndGame(int reason)
        {
            endReason = reason;
            // 残った供託は 1 位へ
            if (kyotaku > 0)
            {
                int top = 0;
                for (int s = 0; s < 4; s++) if (RankOf(s) == 0) top = s;
                int g = kyotaku * 1000;
                kyotaku = 0;
                scores[top] += g;
                AddEv(E_Score, top, g, scores[top], 4, 0);
            }
            AddEv(E_GameEnd, -1, reason, 0, 0, 0);
            for (int s = 0; s < 4; s++) AddEv(E_Rank, s, RankOf(s), scores[s], 0, 0);
            phase = P_GameEnd;
        }

        /// <summary>今の点での順位（0 が 1 位）。同点は起家に近い席が上。</summary>
        public int RankOf(int seat)
        {
            int r = 0;
            int my = (seat - startDealer + 4) % 4;
            for (int o = 0; o < 4; o++)
            {
                if (o == seat) continue;
                if (scores[o] > scores[seat]) r++;
                else if (scores[o] == scores[seat] && (o - startDealer + 4) % 4 < my) r++;
            }
            return r;
        }

        // =====================================================================
        // 役の入力
        // =====================================================================

        void SetupYaku(int seat, int winId, bool tsumo, bool chankan, bool withUra)
        {
            yaku.ResetInput();
            int b = seat * 14;
            int n = handLen[seat];
            for (int i = 0; i < n; i++) yaku.AddHandId(hand[b + i]);
            if (!tsumo) yaku.AddHandId(winId);
            int mc = meldCount[seat];
            for (int m = 0; m < mc; m++)
            {
                int mi = seat * 4 + m;
                yaku.AddMeld(meldType[mi], meldKind[mi]);
                for (int j = 0; j < 4; j++)
                {
                    int id = meldIds[seat * 16 + m * 4 + j];
                    if (id >= 0) yaku.AddMeldId(id);
                }
            }
            int nd = wall.doraRevealed;
            for (int i = 0; i < nd; i++)
            {
                yaku.AddDoraIndicator(wall.GetDoraIndicator(i) / 4);
                if (withUra && riichi[seat]) yaku.AddUraIndicator(wall.GetUraIndicator(i) / 4);
            }
            yaku.inWinKind = winId / 4;
            yaku.inTsumo = tsumo;
            yaku.inSeatWind = (seat - dealer + 4) % 4;
            yaku.inRoundWind = roundIndex / 4;
            yaku.inRiichi = riichi[seat];
            yaku.inDoubleRiichi = doubleRiichi[seat];
            yaku.inIppatsu = ippatsu[seat];
            yaku.inRinshan = tsumo && isRinshan;
            yaku.inChankan = chankan;
            yaku.inHaitei = tsumo && !isRinshan && wall.Remaining() == 0;
            yaku.inHoutei = !tsumo && !chankan && wall.Remaining() == 0;
            bool first = tsumo && !isRinshan && uninterrupted && rvLen[seat] == 0;
            yaku.inTenhou = first && seat == dealer;
            yaku.inChiihou = first && seat != dealer;
        }

        // ツモの和了の形の前の判定
        bool TsumoShapeOk(int seat, int[] counts)
        {
            return agari.IsAgariShape(counts);
        }

        // =====================================================================
        // 小さなヘルパー
        // =====================================================================

        /// <summary>その席の手の中の kind ごとの枚数を dst[34] に入れる。</summary>
        public void CountsOf(int s, int[] dst)
        {
            for (int k = 0; k < 34; k++) dst[k] = 0;
            int b = s * 14;
            int n = handLen[s];
            for (int i = 0; i < n; i++) dst[hand[b + i] / 4]++;
        }

        int SeatMelds(int s)
        {
            int mc = meldCount[s];
            for (int m = 0; m < 4; m++)
            {
                if (m < mc) { tMt[m] = meldType[s * 4 + m]; tMk[m] = meldKind[s * 4 + m]; }
                else { tMt[m] = 0; tMk[m] = 0; }
            }
            return mc;
        }

        /// <summary>門前か（暗槓だけなら門前）。</summary>
        public bool IsMenzen(int s)
        {
            for (int m = 0; m < meldCount[s]; m++) if (meldType[s * 4 + m] != MjCalls.C_Ankan) return false;
            return true;
        }

        void AddToHand(int s, int id)
        {
            int n = handLen[s];
            if (n >= 14) return;
            hand[s * 14 + n] = id;
            handLen[s] = n + 1;
        }

        int IndexInHand(int s, int id)
        {
            int b = s * 14;
            for (int i = 0; i < handLen[s]; i++) if (hand[b + i] == id) return i;
            return -1;
        }

        void RemoveFromHand(int s, int id)
        {
            int i = IndexInHand(s, id);
            if (i < 0) return;
            int b = s * 14;
            int n = handLen[s];
            for (int j = i; j < n - 1; j++) hand[b + j] = hand[b + j + 1];
            hand[b + n - 1] = -1;
            handLen[s] = n - 1;
        }

        /// <summary>手の中の kind の牌を 1 枚（赤ドラでない物を先に）。無ければ -1。</summary>
        int FindIdOfKind(int s, int kind, int skipId)
        {
            int b = s * 14;
            int red = -1;
            for (int i = 0; i < handLen[s]; i++)
            {
                int id = hand[b + i];
                if (id / 4 != kind || id == skipId) continue;
                if (id == 16 || id == 52 || id == 88) { red = id; continue; }
                return id;
            }
            return red;
        }

        void AddEv(int t, int s, int a, int b, int c, int d)
        {
            if (evCount >= evType.Length)
            {
                int n = evType.Length * 2;
                evType = Grow(evType, n);
                evSeat = Grow(evSeat, n);
                evA = Grow(evA, n);
                evB = Grow(evB, n);
                evC = Grow(evC, n);
                evD = Grow(evD, n);
            }
            evType[evCount] = t;
            evSeat[evCount] = s;
            evA[evCount] = a;
            evB[evCount] = b;
            evC[evCount] = c;
            evD[evCount] = d;
            evCount++;
        }

        int[] Grow(int[] src, int n)
        {
            int[] r = new int[n];
            for (int i = 0; i < src.Length && i < n; i++) r[i] = src[i];
            return r;
        }
    }
}
