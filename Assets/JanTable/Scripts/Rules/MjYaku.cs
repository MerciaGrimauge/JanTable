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
    /// 役・符・点数の計算。入力は in* のフィールドに入れてから Evaluate() を呼ぶ。結果は out* に入る。
    /// 複数の分解（と和了牌をどの面子に取るか）を全部試し、点の高い物を採る（同点なら翻、次に符）。
    /// 役満の複合はあり。ダブル役満の形（国士 13 面・四暗刻単騎・純正九蓮・大四喜）は 1 倍。数え役満あり。
    /// 切り上げ満貫なし。連風牌の雀頭は 4 符。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MjYaku : UdonSharpBehaviour
    {
        public MjAgari agari;

        // ---- 役の番号 ----
        public const int Y_Riichi = 0;
        public const int Y_Ippatsu = 1;
        public const int Y_MenzenTsumo = 2;
        public const int Y_Tanyao = 3;
        public const int Y_Pinfu = 4;
        public const int Y_Iipeikou = 5;
        public const int Y_SeatWind = 6;
        public const int Y_RoundWind = 7;
        public const int Y_Haku = 8;
        public const int Y_Hatsu = 9;
        public const int Y_Chun = 10;
        public const int Y_Rinshan = 11;
        public const int Y_Chankan = 12;
        public const int Y_Haitei = 13;
        public const int Y_Houtei = 14;
        public const int Y_DoubleRiichi = 15;
        public const int Y_Sanshoku = 16;
        public const int Y_Ittsu = 17;
        public const int Y_Chanta = 18;
        public const int Y_Chiitoi = 19;
        public const int Y_Toitoi = 20;
        public const int Y_Sanankou = 21;
        public const int Y_SanshokuDoukou = 22;
        public const int Y_Sankantsu = 23;
        public const int Y_Shousangen = 24;
        public const int Y_Honroutou = 25;
        public const int Y_Ryanpeikou = 26;
        public const int Y_Junchan = 27;
        public const int Y_Honitsu = 28;
        public const int Y_Chinitsu = 29;
        public const int Y_Tenhou = 30;
        public const int Y_Chiihou = 31;
        public const int Y_Kokushi = 32;
        public const int Y_Suuankou = 33;
        public const int Y_Daisangen = 34;
        public const int Y_Tsuuiisou = 35;
        public const int Y_Ryuuiisou = 36;
        public const int Y_Chinroutou = 37;
        public const int Y_Shousuushii = 38;
        public const int Y_Daisuushii = 39;
        public const int Y_Suukantsu = 40;
        public const int Y_Chuuren = 41;
        public const int Y_Dora = 42;
        public const int Y_Aka = 43;
        public const int Y_Ura = 44;
        public const int YakuKinds = 45;

        // 副露の種類
        public const int M_Chi = 0;
        public const int M_Pon = 1;
        public const int M_Minkan = 2;
        public const int M_Ankan = 3;
        public const int M_Kakan = 4;

        // 待ちの形
        public const int W_Ryanmen = 0;
        public const int W_Kanchan = 1;
        public const int W_Penchan = 2;
        public const int W_Tanki = 3;
        public const int W_Shanpon = 4;

        // 満貫以上の区分
        public const int L_None = 0;
        public const int L_Mangan = 1;
        public const int L_Haneman = 2;
        public const int L_Baiman = 3;
        public const int L_Sanbaiman = 4;
        public const int L_Yakuman = 5;

        public const int MaxYakuList = 24;

        // ---- 入力 ----
        [System.NonSerialized] public int[] inIds;          // 手の中の牌（和了牌を含む。14-3*副露数 枚）
        [System.NonSerialized] public int inIdCount;
        [System.NonSerialized] public int[] inMeldType;     // [4] M_*
        [System.NonSerialized] public int[] inMeldKind;     // [4] 先頭の kind（チーは順子の一番小さい kind）
        [System.NonSerialized] public int inMeldCount;
        [System.NonSerialized] public int[] inMeldIds;      // 副露の牌の id を全部並べた物（赤ドラを数えるため）
        [System.NonSerialized] public int inMeldIdCount;
        [System.NonSerialized] public int inWinKind;
        [System.NonSerialized] public bool inTsumo;
        [System.NonSerialized] public int inSeatWind;       // 0 東 1 南 2 西 3 北
        [System.NonSerialized] public int inRoundWind;
        [System.NonSerialized] public bool inRiichi;
        [System.NonSerialized] public bool inDoubleRiichi;
        [System.NonSerialized] public bool inIppatsu;
        [System.NonSerialized] public bool inRinshan;
        [System.NonSerialized] public bool inChankan;
        [System.NonSerialized] public bool inHaitei;
        [System.NonSerialized] public bool inHoutei;
        [System.NonSerialized] public bool inTenhou;
        [System.NonSerialized] public bool inChiihou;
        [System.NonSerialized] public int[] inDoraInd;      // [5] ドラ表示牌の kind
        [System.NonSerialized] public int inDoraCount;
        [System.NonSerialized] public int[] inUraInd;       // [5] 裏ドラ表示牌の kind（立直のときだけ数える）
        [System.NonSerialized] public int inUraCount;

        // ---- 出力 ----
        [System.NonSerialized] public bool outShape;        // 和了の形か
        [System.NonSerialized] public bool outValid;        // 役があって和了できるか
        [System.NonSerialized] public int outHan;           // ドラを含む翻（役満のときは 13×倍数）
        [System.NonSerialized] public int outFu;
        [System.NonSerialized] public int outYakuman;       // 役満の倍数（0 なら通常の役）
        [System.NonSerialized] public int outLimit;         // L_*
        [System.NonSerialized] public int outYakuCount;
        [System.NonSerialized] public int[] outYakuId;
        [System.NonSerialized] public int[] outYakuHan;
        [System.NonSerialized] public int outDora;
        [System.NonSerialized] public int outAka;
        [System.NonSerialized] public int outUra;
        [System.NonSerialized] public int outBase;          // 基本点
        [System.NonSerialized] public int outRon;           // ロンの点（本場を除く）
        [System.NonSerialized] public int outTsumoDealer;   // 子のツモで親が払う点（親のツモなら子 1 人の払い）
        [System.NonSerialized] public int outTsumoChild;    // 子のツモで子が払う点（親のツモなら子 1 人の払い）
        [System.NonSerialized] public int outWaitType;      // 採った解釈の待ちの形（七対子・国士は W_Tanki）

        // ---- 作業用 ----
        [System.NonSerialized] public int[] cc;     // 手の中の枚数
        [System.NonSerialized] public int[] full;   // 副露を含む枚数（槓子は 4）
        [System.NonSerialized] public bool closed;  // 門前（暗槓は門前のまま）
        [System.NonSerialized] public int doraN;
        [System.NonSerialized] public int akaN;
        [System.NonSerialized] public int uraN;
        [System.NonSerialized] public int[] mT;     // 0 順子 1 刻子 2 槓子
        [System.NonSerialized] public int[] mK;
        [System.NonSerialized] public bool[] mConcealed; // 暗刻・暗槓・手の中の順子
        [System.NonSerialized] public bool[] mCalled;    // 鳴いた面子（暗槓は false）
        [System.NonSerialized] public bool[] wUsed;      // 一盃口を数える作業用 [4]
        [System.NonSerialized] public bool[] wSeqHas;    // 順子の先頭 [27]
        [System.NonSerialized] public bool[] wTripHas;   // 刻子・槓子 [34]
        [System.NonSerialized] public int mN;
        [System.NonSerialized] public int[] cYakuId;
        [System.NonSerialized] public int[] cYakuHan;
        [System.NonSerialized] public int cYakuCount;
        [System.NonSerialized] public int cHan;
        [System.NonSerialized] public int cFu;
        [System.NonSerialized] public int cYakuman;
        [System.NonSerialized] public int cWait;
        [System.NonSerialized] public int bestBase;
        [System.NonSerialized] public int bestHan;
        [System.NonSerialized] public int bestFu;
        [System.NonSerialized] public bool initialized;

        public void EnsureInit()
        {
            if (initialized) return;
            inIds = new int[18];
            inMeldType = new int[4];
            inMeldKind = new int[4];
            inMeldIds = new int[16];
            inDoraInd = new int[5];
            inUraInd = new int[5];
            outYakuId = new int[MaxYakuList];
            outYakuHan = new int[MaxYakuList];
            cc = new int[34];
            full = new int[34];
            mT = new int[4];
            mK = new int[4];
            mConcealed = new bool[4];
            mCalled = new bool[4];
            wUsed = new bool[4];
            wSeqHas = new bool[27];
            wTripHas = new bool[34];
            cYakuId = new int[MaxYakuList];
            cYakuHan = new int[MaxYakuList];
            initialized = true;
        }

        /// <summary>入力を空にする（毎回の Evaluate の前に呼んで、要る物だけ入れる）。</summary>
        public void ResetInput()
        {
            EnsureInit();
            inIdCount = 0;
            inMeldCount = 0;
            inMeldIdCount = 0;
            inWinKind = 0;
            inTsumo = false;
            inSeatWind = 0;
            inRoundWind = 0;
            inRiichi = false;
            inDoubleRiichi = false;
            inIppatsu = false;
            inRinshan = false;
            inChankan = false;
            inHaitei = false;
            inHoutei = false;
            inTenhou = false;
            inChiihou = false;
            inDoraCount = 0;
            inUraCount = 0;
        }

        /// <summary>副露を 1 つ入力に足す（type は M_*、headKind は先頭の kind）。赤ドラを数えるには牌の id を AddMeldId で足す。</summary>
        public void AddMeld(int type, int headKind)
        {
            EnsureInit();
            if (inMeldCount >= 4) return;
            inMeldType[inMeldCount] = type;
            inMeldKind[inMeldCount] = headKind;
            inMeldCount++;
        }

        public void AddMeldId(int id)
        {
            EnsureInit();
            if (inMeldIdCount >= 16) return;
            inMeldIds[inMeldIdCount] = id;
            inMeldIdCount++;
        }

        public void AddHandId(int id)
        {
            EnsureInit();
            if (inIdCount >= 18) return;
            inIds[inIdCount] = id;
            inIdCount++;
        }

        public void AddDoraIndicator(int kind)
        {
            EnsureInit();
            if (inDoraCount >= 5) return;
            inDoraInd[inDoraCount] = kind;
            inDoraCount++;
        }

        public void AddUraIndicator(int kind)
        {
            EnsureInit();
            if (inUraCount >= 5) return;
            inUraInd[inUraCount] = kind;
            inUraCount++;
        }

        // ================= 判定 =================

        public bool IsYao(int k)
        {
            if (k >= 27) return true;
            int n = k % 9;
            return n == 0 || n == 8;
        }

        public bool IsGreen(int k)
        {
            return k == 19 || k == 20 || k == 21 || k == 23 || k == 25 || k == 32;
        }

        public int DoraOf(int ind)
        {
            if (ind < 27) return (ind / 9) * 9 + (ind % 9 + 1) % 9;
            if (ind < 31) return 27 + (ind - 27 + 1) % 4;
            return 31 + (ind - 31 + 1) % 3;
        }

        public bool IsAkaId(int id)
        {
            return id == 16 || id == 52 || id == 88;
        }

        /// <summary>入力から和了を評価する。和了できる（役がある）なら true。</summary>
        [System.NonSerialized] public int statEvals; // Evaluate を呼んだ回数（計測用）

        public bool Evaluate()
        {
            EnsureInit();
            statEvals++;
            agari.EnsureInit();
            outShape = false;
            outValid = false;
            outHan = 0; outFu = 0; outYakuman = 0; outLimit = L_None; outYakuCount = 0;
            outDora = 0; outAka = 0; outUra = 0; outBase = 0; outRon = 0; outTsumoDealer = 0; outTsumoChild = 0;
            outWaitType = 0;
            bestBase = -1; bestHan = -1; bestFu = -1;

            for (int i = 0; i < 34; i++) { cc[i] = 0; full[i] = 0; }
            for (int i = 0; i < inIdCount; i++) cc[inIds[i] / 4]++;
            for (int i = 0; i < 34; i++) full[i] = cc[i];
            closed = true;
            for (int m = 0; m < inMeldCount; m++)
            {
                int t = inMeldType[m];
                int k = inMeldKind[m];
                if (t == M_Chi) { full[k]++; full[k + 1]++; full[k + 2]++; }
                else if (t == M_Pon) full[k] += 3;
                else full[k] += 4;
                if (t != M_Ankan) closed = false;
            }

            akaN = 0;
            for (int i = 0; i < inIdCount; i++) if (IsAkaId(inIds[i])) akaN++;
            for (int i = 0; i < inMeldIdCount; i++) if (IsAkaId(inMeldIds[i])) akaN++;
            doraN = 0;
            for (int i = 0; i < inDoraCount; i++) doraN += full[DoraOf(inDoraInd[i])];
            uraN = 0;
            if (inRiichi || inDoubleRiichi)
            {
                for (int i = 0; i < inUraCount; i++) uraN += full[DoraOf(inUraInd[i])];
            }

            if (!agari.Decompose(cc)) return false;
            outShape = true;

            if (agari.isKokushi) EvalKokushi();
            if (agari.isChiitoi) EvalChiitoi();
            int n = agari.decompMeldN;
            for (int d = 0; d < agari.decompCount; d++)
            {
                int pair = agari.decompPair[d];
                if (pair == inWinKind) EvalNormal(d, -1);
                for (int i = 0; i < n; i++)
                {
                    int t = agari.decompMeldType[d * 4 + i];
                    int k = agari.decompMeldKind[d * 4 + i];
                    bool contains = (t == MjAgari.MeldTrip) ? (k == inWinKind) : (inWinKind >= k && inWinKind <= k + 2);
                    if (!contains) continue;
                    // 同じ面子が前にあれば同じ結果なので飛ばす
                    bool dup = false;
                    for (int j = 0; j < i; j++)
                    {
                        if (agari.decompMeldType[d * 4 + j] == t && agari.decompMeldKind[d * 4 + j] == k) { dup = true; break; }
                    }
                    if (dup) continue;
                    EvalNormal(d, i);
                }
            }
            if (outValid) CalcPointsFromBase();
            return outValid;
        }

        private void ClearCand()
        {
            cYakuCount = 0;
            cHan = 0;
            cFu = 0;
            cYakuman = 0;
            cWait = W_Tanki;
        }

        private void AddYaku(int id, int han)
        {
            if (cYakuCount >= MaxYakuList) return;
            cYakuId[cYakuCount] = id;
            cYakuHan[cYakuCount] = han;
            cYakuCount++;
            cHan += han;
        }

        private void AddYakuman(int id)
        {
            if (cYakuCount >= MaxYakuList) return;
            cYakuId[cYakuCount] = id;
            cYakuHan[cYakuCount] = 13;
            cYakuCount++;
            cYakuman++;
        }

        // 天和・地和（どの形にも付く）
        private void AddTenChiihou()
        {
            if (inTsumo && inTenhou) AddYakuman(Y_Tenhou);
            if (inTsumo && inChiihou) AddYakuman(Y_Chiihou);
        }

        // 状況の役（立直・一発・ツモ・嶺上・槍槓・海底・河底）
        private void AddSituational()
        {
            if (inDoubleRiichi) AddYaku(Y_DoubleRiichi, 2);
            else if (inRiichi) AddYaku(Y_Riichi, 1);
            if (inIppatsu && (inRiichi || inDoubleRiichi)) AddYaku(Y_Ippatsu, 1);
            if (closed && inTsumo) AddYaku(Y_MenzenTsumo, 1);
            if (inRinshan && inTsumo) AddYaku(Y_Rinshan, 1);
            if (inChankan && !inTsumo) AddYaku(Y_Chankan, 1);
            if (inHaitei && inTsumo && !inRinshan) AddYaku(Y_Haitei, 1);
            if (inHoutei && !inTsumo) AddYaku(Y_Houtei, 1);
        }

        // 断么九・混一色・清一色（全体の枚数で決まる物）
        private void AddColorYaku()
        {
            bool tanyao = true;
            for (int i = 0; i < 34; i++) if (full[i] > 0 && IsYao(i)) { tanyao = false; break; }
            if (tanyao) AddYaku(Y_Tanyao, 1);
            int suitMask = 0;
            bool honor = false;
            for (int i = 0; i < 34; i++)
            {
                if (full[i] == 0) continue;
                if (i >= 27) honor = true;
                else suitMask |= 1 << (i / 9);
            }
            bool oneSuit = suitMask == 1 || suitMask == 2 || suitMask == 4;
            if (oneSuit && !honor) AddYaku(Y_Chinitsu, closed ? 6 : 5);
            else if (oneSuit && honor) AddYaku(Y_Honitsu, closed ? 3 : 2);
        }

        private bool AllHonors()
        {
            for (int i = 0; i < 27; i++) if (full[i] > 0) return false;
            return true;
        }

        private bool AllGreen()
        {
            for (int i = 0; i < 34; i++) if (full[i] > 0 && !IsGreen(i)) return false;
            return true;
        }

        private bool AllTerminals()
        {
            for (int i = 0; i < 34; i++)
            {
                if (full[i] == 0) continue;
                if (i >= 27) return false;
                int n = i % 9;
                if (n != 0 && n != 8) return false;
            }
            return true;
        }

        private bool AllYao()
        {
            for (int i = 0; i < 34; i++) if (full[i] > 0 && !IsYao(i)) return false;
            return true;
        }

        private bool IsChuuren()
        {
            if (inMeldCount > 0) return false;
            int suit = -1;
            for (int i = 0; i < 34; i++)
            {
                if (cc[i] == 0) continue;
                if (i >= 27) return false;
                int s = i / 9;
                if (suit < 0) suit = s;
                else if (suit != s) return false;
            }
            if (suit < 0) return false;
            int b = suit * 9;
            if (cc[b] < 3 || cc[b + 8] < 3) return false;
            for (int i = 1; i < 8; i++) if (cc[b + i] < 1) return false;
            return true;
        }

        private void EvalKokushi()
        {
            ClearCand();
            AddYakuman(Y_Kokushi);
            AddTenChiihou();
            cFu = 0;
            cWait = W_Tanki;
            Consider();
        }

        private void EvalChiitoi()
        {
            ClearCand();
            cWait = W_Tanki;
            AddTenChiihou();
            if (AllHonors()) AddYakuman(Y_Tsuuiisou);
            if (cYakuman > 0) { cFu = 25; Consider(); return; }
            AddYaku(Y_Chiitoi, 2);
            AddSituational();
            AddColorYaku();
            if (AllYao()) AddYaku(Y_Honroutou, 2);
            cFu = 25;
            Consider();
        }

        // d 番目の分解。winPos は和了牌を取る面子（-1 は雀頭＝単騎）。
        private void EvalNormal(int d, int winPos)
        {
            ClearCand();
            int n = agari.decompMeldN;
            int pair = agari.decompPair[d];
            mN = 0;
            for (int i = 0; i < n; i++)
            {
                mT[mN] = agari.decompMeldType[d * 4 + i] == MjAgari.MeldTrip ? 1 : 0;
                mK[mN] = agari.decompMeldKind[d * 4 + i];
                mConcealed[mN] = true;
                mCalled[mN] = false;
                mN++;
            }
            for (int m = 0; m < inMeldCount; m++)
            {
                int t = inMeldType[m];
                mK[mN] = inMeldKind[m];
                if (t == M_Chi) { mT[mN] = 0; mConcealed[mN] = false; mCalled[mN] = true; }
                else if (t == M_Pon) { mT[mN] = 1; mConcealed[mN] = false; mCalled[mN] = true; }
                else if (t == M_Ankan) { mT[mN] = 2; mConcealed[mN] = true; mCalled[mN] = false; }
                else { mT[mN] = 2; mConcealed[mN] = false; mCalled[mN] = true; }
                mN++;
            }

            // 待ちの形
            int wait = W_Tanki;
            if (winPos >= 0)
            {
                if (mT[winPos] == 1)
                {
                    wait = W_Shanpon;
                    if (!inTsumo) mConcealed[winPos] = false; // ロンで完成した刻子は明刻
                }
                else
                {
                    int s = mK[winPos];
                    int r = inWinKind - s;
                    if (r == 1) wait = W_Kanchan;
                    else if (r == 0) wait = (s % 9 == 6) ? W_Penchan : W_Ryanmen;
                    else wait = (s % 9 == 0) ? W_Penchan : W_Ryanmen;
                }
            }
            cWait = wait;

            int seqN = 0, tripN = 0, kanN = 0, anN = 0, dragonTrip = 0, windTrip = 0;
            for (int i = 0; i < mN; i++)
            {
                if (mT[i] == 0) { seqN++; continue; }
                tripN++;
                if (mT[i] == 2) kanN++;
                if (mConcealed[i]) anN++;
                if (mK[i] >= 31) dragonTrip++;
                else if (mK[i] >= 27) windTrip++;
            }

            // ---- 役満 ----
            AddTenChiihou();
            if (anN == 4) AddYakuman(Y_Suuankou);
            if (dragonTrip == 3) AddYakuman(Y_Daisangen);
            if (windTrip == 4) AddYakuman(Y_Daisuushii);
            else if (windTrip == 3 && pair >= 27 && pair <= 30) AddYakuman(Y_Shousuushii);
            if (AllHonors()) AddYakuman(Y_Tsuuiisou);
            if (AllGreen()) AddYakuman(Y_Ryuuiisou);
            if (AllTerminals()) AddYakuman(Y_Chinroutou);
            if (kanN == 4) AddYakuman(Y_Suukantsu);
            if (IsChuuren()) AddYakuman(Y_Chuuren);
            if (cYakuman > 0) { cFu = 0; Consider(); return; }

            // ---- 通常の役 ----
            AddSituational();
            AddColorYaku();

            bool pairValue = pair >= 31 || pair == 27 + inSeatWind || pair == 27 + inRoundWind;
            bool pinfu = closed && seqN == 4 && !pairValue && wait == W_Ryanmen;
            if (pinfu) AddYaku(Y_Pinfu, 1);

            if (closed)
            {
                int peiko = 0;
                bool[] used = wUsed;
                for (int i = 0; i < 4; i++) used[i] = false;
                for (int i = 0; i < mN; i++)
                {
                    if (mT[i] != 0 || used[i]) continue;
                    for (int j = i + 1; j < mN; j++)
                    {
                        if (mT[j] == 0 && !used[j] && mK[j] == mK[i]) { used[i] = true; used[j] = true; peiko++; break; }
                    }
                }
                if (peiko == 2) AddYaku(Y_Ryanpeikou, 3);
                else if (peiko == 1) AddYaku(Y_Iipeikou, 1);
            }

            for (int i = 0; i < mN; i++)
            {
                if (mT[i] == 0) continue;
                int k = mK[i];
                if (k == 31) AddYaku(Y_Haku, 1);
                else if (k == 32) AddYaku(Y_Hatsu, 1);
                else if (k == 33) AddYaku(Y_Chun, 1);
                if (k == 27 + inSeatWind) AddYaku(Y_SeatWind, 1);
                if (k == 27 + inRoundWind) AddYaku(Y_RoundWind, 1);
            }

            // 三色同順・一気通貫
            bool[] seqHas = wSeqHas;
            bool[] tripHas = wTripHas;
            for (int i = 0; i < 27; i++) seqHas[i] = false;
            for (int i = 0; i < 34; i++) tripHas[i] = false;
            for (int i = 0; i < mN; i++)
            {
                if (mT[i] == 0) seqHas[mK[i]] = true;
                else tripHas[mK[i]] = true;
            }
            bool sanshoku = false;
            for (int s = 0; s < 7; s++) if (seqHas[s] && seqHas[s + 9] && seqHas[s + 18]) sanshoku = true;
            if (sanshoku) AddYaku(Y_Sanshoku, closed ? 2 : 1);
            bool ittsu = false;
            for (int b = 0; b < 27; b += 9) if (seqHas[b] && seqHas[b + 3] && seqHas[b + 6]) ittsu = true;
            if (ittsu) AddYaku(Y_Ittsu, closed ? 2 : 1);
            bool doukou = false;
            for (int k = 0; k < 9; k++) if (tripHas[k] && tripHas[k + 9] && tripHas[k + 18]) doukou = true;
            if (doukou) AddYaku(Y_SanshokuDoukou, 2);

            // 混全帯么九・純全帯么九・混老頭
            bool allYaoMeld = IsYao(pair);
            for (int i = 0; i < mN && allYaoMeld; i++)
            {
                if (mT[i] == 0) { int r = mK[i] % 9; if (r != 0 && r != 6) allYaoMeld = false; }
                else if (!IsYao(mK[i])) allYaoMeld = false;
            }
            if (allYaoMeld)
            {
                bool honor = false;
                for (int i = 27; i < 34; i++) if (full[i] > 0) honor = true;
                if (seqN > 0)
                {
                    if (honor) AddYaku(Y_Chanta, closed ? 2 : 1);
                    else AddYaku(Y_Junchan, closed ? 3 : 2);
                }
                else AddYaku(Y_Honroutou, 2);
            }

            if (seqN == 0) AddYaku(Y_Toitoi, 2);
            if (anN == 3) AddYaku(Y_Sanankou, 2);
            if (kanN == 3) AddYaku(Y_Sankantsu, 2);
            if (dragonTrip == 2 && pair >= 31) AddYaku(Y_Shousangen, 2);

            // ---- 符 ----
            int fu;
            if (pinfu && inTsumo) fu = 20;
            else if (pinfu) fu = 30;
            else
            {
                fu = 20;
                if (closed && !inTsumo) fu += 10;
                if (inTsumo) fu += 2;
                for (int i = 0; i < mN; i++)
                {
                    if (mT[i] == 0) continue;
                    int f = 2;
                    if (mT[i] == 2) f = 8;
                    if (mConcealed[i]) f *= 2;
                    if (IsYao(mK[i])) f *= 2;
                    fu += f;
                }
                if (pair >= 31) fu += 2;
                if (pair == 27 + inSeatWind) fu += 2;
                if (pair == 27 + inRoundWind) fu += 2;
                if (wait == W_Kanchan || wait == W_Penchan || wait == W_Tanki) fu += 2;
                if (fu == 20) fu = 30; // 喰い平和の形のロン
                fu = ((fu + 9) / 10) * 10;
            }
            cFu = fu;
            Consider();
        }

        // 今の候補を、それまでの最良と比べる
        private void Consider()
        {
            int han;
            int bse;
            int limit;
            if (cYakuman > 0)
            {
                han = 13 * cYakuman;
                bse = 8000 * cYakuman;
                limit = L_Yakuman;
            }
            else
            {
                if (cYakuCount == 0) return; // 役なし
                han = cHan + doraN + akaN + uraN;
                bse = BasePoints(han, cFu);
                limit = LimitOf(han, cFu);
            }
            bool better = bse > bestBase || (bse == bestBase && (han > bestHan || (han == bestHan && cFu > bestFu)));
            if (!better) return;
            bestBase = bse; bestHan = han; bestFu = cFu;
            outValid = true;
            outBase = bse;
            outHan = han;
            outFu = cFu;
            outYakuman = cYakuman;
            outLimit = limit;
            outWaitType = cWait;
            outYakuCount = 0;
            for (int i = 0; i < cYakuCount; i++)
            {
                outYakuId[i] = cYakuId[i];
                outYakuHan[i] = cYakuHan[i];
            }
            outYakuCount = cYakuCount;
            if (cYakuman == 0)
            {
                outDora = doraN; outAka = akaN; outUra = uraN;
                if (doraN > 0 && outYakuCount < MaxYakuList) { outYakuId[outYakuCount] = Y_Dora; outYakuHan[outYakuCount] = doraN; outYakuCount++; }
                if (akaN > 0 && outYakuCount < MaxYakuList) { outYakuId[outYakuCount] = Y_Aka; outYakuHan[outYakuCount] = akaN; outYakuCount++; }
                if (uraN > 0 && outYakuCount < MaxYakuList) { outYakuId[outYakuCount] = Y_Ura; outYakuHan[outYakuCount] = uraN; outYakuCount++; }
            }
            else { outDora = 0; outAka = 0; outUra = 0; }
        }

        /// <summary>翻と符から基本点。13 翻以上は数え役満（8000）。</summary>
        public int BasePoints(int han, int fu)
        {
            if (han >= 13) return 8000;
            if (han >= 11) return 6000;
            if (han >= 8) return 4000;
            if (han >= 6) return 3000;
            if (han >= 5) return 2000;
            int b = fu;
            for (int i = 0; i < han + 2; i++) b *= 2;
            if (b > 2000) b = 2000;
            return b;
        }

        public int LimitOf(int han, int fu)
        {
            if (han >= 13) return L_Yakuman;
            if (han >= 11) return L_Sanbaiman;
            if (han >= 8) return L_Baiman;
            if (han >= 6) return L_Haneman;
            if (han >= 5) return L_Mangan;
            int b = fu;
            for (int i = 0; i < han + 2; i++) b *= 2;
            if (b >= 2000) return L_Mangan;
            return L_None;
        }

        public int Ceil100(int x)
        {
            return ((x + 99) / 100) * 100;
        }

        private void CalcPointsFromBase()
        {
            bool dealer = inSeatWind == 0;
            if (dealer)
            {
                outRon = Ceil100(outBase * 6);
                outTsumoDealer = Ceil100(outBase * 2);
                outTsumoChild = outTsumoDealer;
            }
            else
            {
                outRon = Ceil100(outBase * 4);
                outTsumoDealer = Ceil100(outBase * 2);
                outTsumoChild = Ceil100(outBase);
            }
        }

        /// <summary>
        /// 点の移動を deltas[4] に入れる（Evaluate の後に呼ぶ）。loser が -1 ならツモ。
        /// 本場は 1 本につきロン 300・ツモ各 100。供託は 1 本 1000 を和了者へ。
        /// </summary>
        public void CalcPayments(int winner, int loser, int dealerSeat, int honba, int kyoutaku, int[] deltas)
        {
            for (int i = 0; i < 4; i++) deltas[i] = 0;
            if (!outValid) return;
            int gain = 0;
            if (loser < 0)
            {
                for (int p = 0; p < 4; p++)
                {
                    if (p == winner) continue;
                    int pay;
                    if (winner == dealerSeat || p == dealerSeat) pay = Ceil100(outBase * 2);
                    else pay = Ceil100(outBase);
                    pay += honba * 100;
                    deltas[p] -= pay;
                    gain += pay;
                }
            }
            else
            {
                int pay = Ceil100(outBase * (winner == dealerSeat ? 6 : 4)) + honba * 300;
                deltas[loser] -= pay;
                gain += pay;
            }
            gain += kyoutaku * 1000;
            deltas[winner] += gain;
        }

        /// <summary>役の名前（表示用）。</summary>
        public string GetYakuName(int id)
        {
            switch (id)
            {
                case Y_Riichi: return "立直";
                case Y_Ippatsu: return "一発";
                case Y_MenzenTsumo: return "門前清自摸和";
                case Y_Tanyao: return "断么九";
                case Y_Pinfu: return "平和";
                case Y_Iipeikou: return "一盃口";
                case Y_SeatWind: return "自風牌";
                case Y_RoundWind: return "場風牌";
                case Y_Haku: return "白";
                case Y_Hatsu: return "發";
                case Y_Chun: return "中";
                case Y_Rinshan: return "嶺上開花";
                case Y_Chankan: return "槍槓";
                case Y_Haitei: return "海底摸月";
                case Y_Houtei: return "河底撈魚";
                case Y_DoubleRiichi: return "ダブル立直";
                case Y_Sanshoku: return "三色同順";
                case Y_Ittsu: return "一気通貫";
                case Y_Chanta: return "混全帯么九";
                case Y_Chiitoi: return "七対子";
                case Y_Toitoi: return "対々和";
                case Y_Sanankou: return "三暗刻";
                case Y_SanshokuDoukou: return "三色同刻";
                case Y_Sankantsu: return "三槓子";
                case Y_Shousangen: return "小三元";
                case Y_Honroutou: return "混老頭";
                case Y_Ryanpeikou: return "二盃口";
                case Y_Junchan: return "純全帯么九";
                case Y_Honitsu: return "混一色";
                case Y_Chinitsu: return "清一色";
                case Y_Tenhou: return "天和";
                case Y_Chiihou: return "地和";
                case Y_Kokushi: return "国士無双";
                case Y_Suuankou: return "四暗刻";
                case Y_Daisangen: return "大三元";
                case Y_Tsuuiisou: return "字一色";
                case Y_Ryuuiisou: return "緑一色";
                case Y_Chinroutou: return "清老頭";
                case Y_Shousuushii: return "小四喜";
                case Y_Daisuushii: return "大四喜";
                case Y_Suukantsu: return "四槓子";
                case Y_Chuuren: return "九蓮宝燈";
                case Y_Dora: return "ドラ";
                case Y_Aka: return "赤ドラ";
                case Y_Ura: return "裏ドラ";
            }
            return "?";
        }

        /// <summary>出力の役に id があるか（テスト・表示用）。</summary>
        public bool HasYaku(int id)
        {
            for (int i = 0; i < outYakuCount; i++) if (outYakuId[i] == id) return true;
            return false;
        }
    }
}
