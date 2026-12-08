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
    /// 表示のための判定（ローカルのプレイヤー自身の手だけ）。進行（MjGame）の物とは別の MjAgari・MjYaku・MjCalls を使う
    /// （MjGame の判定の途中の状態を壊さないように、シーンに表示用を 1 組置く）。
    /// - 上がれない理由（形はできているのに、役が無い・フリテン）
    /// - 鳴くと役が無くなりそうか（近似。役牌・タンヤオ・染め・対々の見込みだけを見る）
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MjHint : UdonSharpBehaviour
    {
        public MjGame game;
        public MjAgari agari;
        public MjYaku yaku;
        public MjCalls calls;

        public const int R_None = 0;
        public const int R_NoYaku = 1;
        public const int R_Furiten = 2;   // 待ちの牌を自分で捨てている
        public const int R_Missed = 3;    // 待ちの牌を見逃した後（同巡・リーチ後）

        [System.NonSerialized] int[] tc;
        [System.NonSerialized] int[] rk;
        [System.NonSerialized] bool inited;

        void Init()
        {
            if (inited) return;
            inited = true;
            tc = new int[34];
            rk = new int[40];
            agari.EnsureInit();
            yaku.EnsureInit();
            calls.EnsureInit();
        }

        [System.NonSerialized] int[] mt, mk, mcnt;
        [System.NonSerialized] public int[] waitKinds;   // Waits の結果（kind の昇順）
        [System.NonSerialized] public int waitN;

        /// <summary>
        /// ローカルのプレイヤーの手の待ち（表示用。テンパイの時だけ waitN &gt; 0）。exceptId は手から外して数える牌
        /// （リーチ中のツモの後に、ツモった牌を外した 13 枚で見る。-1 なら外さない）。手が 3n+1 枚でなければ 0。
        /// </summary>
        public int Waits(int seat, int exceptId)
        {
            Init();
            if (mt == null) { mt = new int[4]; mk = new int[4]; mcnt = new int[34]; waitKinds = new int[34]; }
            waitN = 0;
            if (seat < 0 || seat > 3) return 0;
            game.CountsOf(seat, tc);
            if (exceptId >= 0) tc[exceptId / 4]--;
            int total = 0;
            for (int k = 0; k < 34; k++) total += tc[k];
            if (total % 3 != 1) return 0;
            int mc = game.meldCount[seat];
            for (int m = 0; m < 4; m++)
            {
                mt[m] = m < mc ? game.meldType[seat * 4 + m] : 0;
                mk[m] = m < mc ? game.meldKind[seat * 4 + m] : 0;
            }
            agari.MeldsToCounts(mt, mk, mc, mcnt);
            if (!agari.CalcWaitsWithMelds(tc, mcnt)) return 0;
            int n = agari.waitCount;
            for (int i = 0; i < n && i < 34; i++) waitKinds[i] = agari.waitKinds[i];
            waitN = n;
            return n;
        }

        /// <summary>Waits の直後に呼ぶ: 待ちの牌（waitKinds の先頭 n 個）のどれかを、自分の捨て牌に持っているか（捨てた牌のフリテン）。</summary>
        public bool WaitsInOwnRiver(int seat, int n)
        {
            if (seat < 0 || seat > 3) return false;
            int rl = game.rvLen[seat];
            if (rl > 32) rl = 32;
            for (int i = 0; i < rl; i++)
            {
                int k = game.rvId[seat * 32 + i] / 4;
                for (int j = 0; j < n && j < 34; j++) if (waitKinds[j] == k) return true;
            }
            return false;
        }

        /// <summary>自分の手番（ツモの後）で、形はできているのにツモのボタンが無いとき R_NoYaku。</summary>
        public int TsumoReason(int seat, bool hasTsumoOpt)
        {
            Init();
            if (hasTsumoOpt || seat < 0) return R_None;
            if (game.phase != MjGame.P_Turn || game.turnSeat != seat || game.drawnId < 0) return R_None;
            game.CountsOf(seat, tc);
            if (!agari.IsAgariShape(tc)) return R_None;
            return R_NoYaku;
        }

        /// <summary>
        /// 他の人の打牌（tileId）で、形はできていたのにロンできなかったときの理由。
        /// MjGame の respIsWait・respCanRon（その打牌の応答の判定）を読み、役の有無は表示用の MjYaku で確かめる。
        /// </summary>
        public int RonReason(int seat, int tileId)
        {
            Init();
            if (seat < 0 || seat > 3) return R_None;
            if (game.respTileId != tileId || game.respDiscarder == seat) return R_None;
            if (!game.respIsWait[seat] || game.respCanRon[seat]) return R_None;
            game.CountsOf(seat, tc);
            int k = tileId / 4;
            if (!agari.IsWait(tc, k)) return R_None;
            int n = game.rvLen[seat];
            if (n > 32) n = 32;
            for (int i = 0; i < n; i++) rk[i] = game.rvId[seat * 32 + i] / 4;
            if (calls.IsDiscardFuriten(tc, rk, n)) return R_Furiten;
            if (!RonHasYaku(seat, tileId)) return R_NoYaku;
            return R_Missed; // 役はあるのにロンできない＝同巡・リーチ後の見逃し
        }

        /// <summary>
        /// 待ちの kind で上がったときに役があるか（表示用。ドラは数えない）。門前ならツモ（門前清自摸和）で必ず役があるので true。
        /// 鳴いた手は、ロンの形（ハイテイ・リンシャンなどの偶然の役は見ない）で確かめる。手は 3n+1 枚のときだけ使う。
        /// </summary>
        public bool WaitHasYaku(int seat, int kind)
        {
            Init();
            if (game.IsMenzen(seat)) return true;
            yaku.ResetInput();
            int n = game.handLen[seat];
            for (int i = 0; i < n; i++) yaku.AddHandId(game.hand[seat * 14 + i]);
            yaku.AddHandId(kind * 4 + 1);
            int mc = game.meldCount[seat];
            for (int m = 0; m < mc; m++)
            {
                int mi = seat * 4 + m;
                yaku.AddMeld(game.meldType[mi], game.meldKind[mi]);
                for (int j = 0; j < 4; j++)
                {
                    int id = game.meldIds[seat * 16 + m * 4 + j];
                    if (id >= 0) yaku.AddMeldId(id);
                }
            }
            yaku.inWinKind = kind;
            yaku.inTsumo = false;
            yaku.inSeatWind = (seat - game.dealer + 4) % 4;
            yaku.inRoundWind = game.roundIndex / 4;
            yaku.inRiichi = false;
            yaku.inDoubleRiichi = false;
            yaku.inIppatsu = false;
            yaku.inChankan = false;
            yaku.inHoutei = false;
            return yaku.Evaluate();
        }

        bool RonHasYaku(int seat, int winId)
        {
            yaku.ResetInput();
            int n = game.handLen[seat];
            for (int i = 0; i < n; i++) yaku.AddHandId(game.hand[seat * 14 + i]);
            yaku.AddHandId(winId);
            int mc = game.meldCount[seat];
            for (int m = 0; m < mc; m++)
            {
                int mi = seat * 4 + m;
                yaku.AddMeld(game.meldType[mi], game.meldKind[mi]);
                for (int j = 0; j < 4; j++)
                {
                    int id = game.meldIds[seat * 16 + m * 4 + j];
                    if (id >= 0) yaku.AddMeldId(id);
                }
            }
            yaku.inWinKind = winId / 4;
            yaku.inTsumo = false;
            yaku.inSeatWind = (seat - game.dealer + 4) % 4;
            yaku.inRoundWind = game.roundIndex / 4;
            yaku.inRiichi = game.riichi[seat];
            yaku.inDoubleRiichi = game.doubleRiichi[seat];
            yaku.inIppatsu = game.ippatsu[seat];
            yaku.inChankan = game.respChankan;
            yaku.inHoutei = !game.respChankan && game.wall.Remaining() == 0;
            // ドラは役ではないので入れない（役の有無だけを見る）
            return yaku.Evaluate();
        }

        bool IsYakuhai(int k, int seat)
        {
            if (k >= 31) return true;
            if (k < 27) return false;
            int w = k - 27;
            return w == (seat - game.dealer + 4) % 4 || w == game.roundIndex / 4;
        }

        bool IsYao(int k)
        {
            if (k >= 27) return true;
            int n = k % 9;
            return n == 0 || n == 8;
        }

        /// <summary>
        /// 鳴いた後に役が残る見込みが無いか（近似）。callType は MjGame.A_Pon / A_Chi、kind は鳴く牌、chiStart はチーの先頭。
        /// r0・r1 は手から使う 2 枚の id。見込み: 役牌（鳴く面子・手の対子以上）・タンヤオ・染め（混一色・清一色）・対々和。
        /// </summary>
        public bool CallLosesYaku(int seat, int callType, int kind, int chiStart, int r0, int r1, int r2)
        {
            Init();
            if (seat < 0) return false;
            game.CountsOf(seat, tc);
            if (r0 >= 0) tc[r0 / 4]--;
            if (r1 >= 0) tc[r1 / 4]--;
            if (callType == MjGame.A_Minkan && r2 >= 0) tc[r2 / 4]--; // 明槓は手の 3 枚を使う（ポンと同じ見込みで見る）
            // 鳴いた面子の kind（3 枚）
            int m0, m1, m2;
            if (callType == MjGame.A_Chi) { m0 = chiStart; m1 = chiStart + 1; m2 = chiStart + 2; }
            else { m0 = kind; m1 = kind; m2 = kind; }
            // 1. 役牌
            if (callType != MjGame.A_Chi && IsYakuhai(kind, seat)) return false;
            int mc = game.meldCount[seat];
            for (int m = 0; m < mc; m++)
            {
                int t = game.meldType[seat * 4 + m];
                if (t != MjCalls.C_Chi && IsYakuhai(game.meldKind[seat * 4 + m], seat)) return false;
            }
            for (int k = 27; k < 34; k++) if (tc[k] >= 2 && IsYakuhai(k, seat)) return false;
            // 2. タンヤオ: 副露がすべて 2〜8、手の 1・9・字の牌が 2 枚以下
            bool tan = !IsYao(m0) && !IsYao(m2);
            for (int m = 0; m < mc && tan; m++)
            {
                int t = game.meldType[seat * 4 + m];
                int hk = game.meldKind[seat * 4 + m];
                if (IsYao(hk)) tan = false;
                if (t == MjCalls.C_Chi && IsYao(hk + 2)) tan = false;
            }
            if (tan)
            {
                int yao = 0;
                for (int k = 0; k < 34; k++) if (IsYao(k)) yao += tc[k];
                if (yao <= 2) return false;
            }
            // 3. 染め: 副露がすべて 1 色（か字の牌）で、手のほかの色の数牌が 2 枚以下
            int suit = m0 < 27 ? m0 / 9 : -1;
            bool same = true;
            for (int m = 0; m < mc; m++)
            {
                int hk = game.meldKind[seat * 4 + m];
                if (hk >= 27) continue;
                if (suit < 0) suit = hk / 9;
                else if (hk / 9 != suit) same = false;
            }
            if (same)
            {
                if (suit < 0)
                {
                    // 字の牌だけの副露: 手の一番多い色で数える
                    int best = 0, bestN = -1;
                    for (int s = 0; s < 3; s++)
                    {
                        int c = 0;
                        for (int k = s * 9; k < s * 9 + 9; k++) c += tc[k];
                        if (c > bestN) { bestN = c; best = s; }
                    }
                    suit = best;
                }
                int other = 0;
                for (int k = 0; k < 27; k++) if (k / 9 != suit) other += tc[k];
                if (other <= 2) return false;
            }
            // 4. 対々和: ポンだけで、手に対子が 3 つ以上
            if (callType == MjGame.A_Pon || callType == MjGame.A_Minkan)
            {
                bool allPon = true;
                for (int m = 0; m < mc; m++) if (game.meldType[seat * 4 + m] == MjCalls.C_Chi) allPon = false;
                if (allPon)
                {
                    int pairs = 0;
                    for (int k = 0; k < 34; k++) if (tc[k] >= 2) pairs++;
                    if (pairs >= 3) return false;
                }
            }
            return true;
        }
    }
}
