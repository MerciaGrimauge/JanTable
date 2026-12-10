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
    /// 鳴きの可否（ポン・明槓・チー・暗槓・加槓）、喰い替えの禁止、フリテン、立直できる打牌、九種九牌。
    /// counts は手の中の牌（副露を除く）の kind ごとの枚数 int[34]。書き換えない（一時的に足し引きして戻す）。
    /// ロンは「待ちか（IsWait）＋フリテンでない＋役がある（MjYaku.Evaluate）」を対局を進める側で組み合わせる。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MjCalls : UdonSharpBehaviour
    {
        public MjAgari agari;

        public const int C_Chi = 0;
        public const int C_Pon = 1;
        public const int C_Minkan = 2;
        public const int C_Ankan = 3;
        public const int C_Kakan = 4;

        // ---- 結果 ----
        [System.NonSerialized] public int chiCount;
        [System.NonSerialized] public int[] chiStarts;     // チーでできる順子の先頭の kind
        [System.NonSerialized] public int kanCount;
        [System.NonSerialized] public int[] kanKinds;      // 暗槓・加槓の候補の kind
        [System.NonSerialized] public int[] kanMeldIndex;  // 加槓: どの副露（ポン）に足すか。暗槓は -1
        [System.NonSerialized] public int riichiCount;
        [System.NonSerialized] public int[] riichiDiscards; // 立直の宣言牌にできる kind
        [System.NonSerialized] public int riichiScanKind;   // 分けて回すときの次の kind

        [System.NonSerialized] public int[] tmpA;
        [System.NonSerialized] public int[] waitsA;
        [System.NonSerialized] public int waitsACount;
        [System.NonSerialized] public bool initialized;

        public void EnsureInit()
        {
            if (initialized) return;
            chiStarts = new int[3];
            kanKinds = new int[4];
            kanMeldIndex = new int[4];
            riichiDiscards = new int[14];
            tmpA = new int[34];
            waitsA = new int[34];
            initialized = true;
        }

        /// <summary>席 caller から見て、discarder が上家か（チーできる相手か）。</summary>
        public bool IsKamicha(int caller, int discarder)
        {
            return (discarder + 1) % 4 == caller;
        }

        /// <summary>
        /// 喰い替えで捨てられない牌か。callType は C_Chi か C_Pon、calledKind は鳴いた牌、chiStart はチーの順子の先頭。
        /// 現物（鳴いた牌と同じ kind）と、チーの両面の筋（123 を 1 で鳴いて 4、234 を 4 で鳴いて 1）を禁止する。
        /// </summary>
        public bool IsKuikae(int callType, int calledKind, int chiStart, int discardKind)
        {
            if (discardKind == calledKind) return true;
            if (callType != C_Chi) return false;
            int pos = calledKind - chiStart; // 0 下 1 中 2 上
            if (pos == 0 && calledKind % 9 <= 5 && discardKind == calledKind + 3) return true;
            if (pos == 2 && calledKind % 9 >= 3 && discardKind == calledKind - 3) return true;
            return false;
        }

        // 鳴いた後の手（counts から used を抜いた物）に、喰い替えにならない打牌が残るか
        private bool HasLegalDiscardAfter(int[] counts, int callType, int calledKind, int chiStart)
        {
            for (int k = 0; k < 34; k++)
            {
                if (counts[k] <= 0) continue;
                if (!IsKuikae(callType, calledKind, chiStart, k)) return true;
            }
            return false;
        }

        /// <summary>ポンできるか。riichi 中・河底（lastDiscard）は不可。鳴いた後に打牌がすべて喰い替えになるときも不可。</summary>
        public bool CanPon(int[] counts, int kind, bool riichi, bool lastDiscard)
        {
            if (riichi || lastDiscard) return false;
            if (counts[kind] < 2) return false;
            counts[kind] -= 2;
            bool ok = HasLegalDiscardAfter(counts, C_Pon, kind, kind);
            counts[kind] += 2;
            return ok;
        }

        /// <summary>明槓（大明槓）できるか。kanAllowed は MjWall.CanKan() の結果。</summary>
        public bool CanMinkan(int[] counts, int kind, bool riichi, bool lastDiscard, bool kanAllowed)
        {
            if (riichi || lastDiscard || !kanAllowed) return false;
            return counts[kind] >= 3;
        }

        /// <summary>
        /// チーの候補を chiStarts[0..chiCount-1] に入れる。上家の捨て牌だけ。数を返す。
        /// </summary>
        public int FindChi(int caller, int discarder, int[] counts, int kind, bool riichi, bool lastDiscard)
        {
            EnsureInit();
            chiCount = 0;
            if (riichi || lastDiscard) return 0;
            if (!IsKamicha(caller, discarder)) return 0;
            if (kind >= 27) return 0;
            int n = kind % 9;
            for (int s = kind - 2; s <= kind; s++)
            {
                int sn = n - (kind - s);
                if (sn < 0 || sn > 6) continue;
                int a = -1, b = -1;
                // 順子 s, s+1, s+2 のうち kind 以外の 2 枚
                for (int t = s; t <= s + 2; t++)
                {
                    if (t == kind) continue;
                    if (a < 0) a = t; else b = t;
                }
                if (counts[a] < 1 || counts[b] < 1) continue;
                counts[a]--; counts[b]--;
                bool ok = HasLegalDiscardAfter(counts, C_Chi, kind, s);
                counts[a]++; counts[b]++;
                if (!ok) continue;
                chiStarts[chiCount] = s;
                chiCount++;
            }
            return chiCount;
        }

        /// <summary>
        /// 暗槓・加槓の候補を kanKinds・kanMeldIndex に入れる（ツモの後、counts は 14-3n 枚）。数を返す。
        /// 立直中は暗槓だけで、ツモった牌（drawnKind）で 4 枚になり、待ちが変わらないときだけ。
        /// meldType・meldKind は自分の副露（ポンに加槓できるか見る）。
        /// </summary>
        public int FindSelfKans(int[] counts, int drawnKind, bool riichi, bool kanAllowed, int[] meldType, int[] meldKind, int meldCount)
        {
            EnsureInit();
            agari.EnsureInit();
            kanCount = 0;
            if (!kanAllowed) return 0;
            for (int k = 0; k < 34; k++)
            {
                if (counts[k] < 4) continue;
                if (riichi)
                {
                    if (k != drawnKind) continue;
                    if (!RiichiAnkanKeepsWaits(counts, k)) continue;
                }
                kanKinds[kanCount] = k;
                kanMeldIndex[kanCount] = -1;
                kanCount++;
            }
            if (!riichi)
            {
                for (int m = 0; m < meldCount; m++)
                {
                    if (meldType[m] != C_Pon) continue;
                    int k = meldKind[m];
                    if (counts[k] < 1) continue;
                    if (kanCount >= 4) break;
                    kanKinds[kanCount] = k;
                    kanMeldIndex[kanCount] = m;
                    kanCount++;
                }
            }
            return kanCount;
        }

        /// <summary>立直中の暗槓で待ちが変わらないか。counts は 14-3n 枚（ツモ後）。</summary>
        public bool RiichiAnkanKeepsWaits(int[] counts, int kind)
        {
            EnsureInit();
            // 前: ツモった kind を 1 枚除いた 13-3n 枚の待ち
            counts[kind]--;
            agari.CalcWaits(counts);
            waitsACount = agari.waitCount;
            for (int i = 0; i < waitsACount; i++) waitsA[i] = agari.waitKinds[i];
            counts[kind]++;
            // 後: 4 枚を抜いた 10-3n 枚の待ち
            counts[kind] -= 4;
            agari.CalcWaits(counts);
            counts[kind] += 4;
            if (agari.waitCount != waitsACount || waitsACount == 0) return false;
            for (int i = 0; i < waitsACount; i++) if (agari.waitKinds[i] != waitsA[i]) return false;
            return true;
        }

        /// <summary>
        /// 立直の宣言牌にできる kind を riichiDiscards に入れる（ツモ後の counts。門前・点数・残り枚数は対局を進める側で見る）。数を返す。
        /// </summary>
        public int FindRiichiDiscardsWithMelds(int[] counts, int[] meldCounts)
        {
            riichiMelds = meldCounts;
            int n = FindRiichiDiscards(counts);
            riichiMelds = null;
            return n;
        }

        /// <summary>RiichiScanStep が暗槓の枚数（kind ごと）として見る配列。null なら見ない</summary>
        [System.NonSerialized] public int[] riichiMelds;

        public int FindRiichiDiscards(int[] counts)
        {
            RiichiScanBegin();
            RiichiScanStep(counts, 34);
            return riichiCount;
        }

        /// <summary>
        /// FindRiichiDiscards を何回かに分けて回すときの始め。結果は riichiCount・riichiDiscards に足されていく。
        /// 分けている間は counts を変えないこと。
        /// </summary>
        public void RiichiScanBegin()
        {
            EnsureInit();
            riichiCount = 0;
            riichiScanKind = 0;
        }

        /// <summary>
        /// 手にある kind を最大 maxKinds 種まで試す（1 種につきテンパイの判定 1 回）。全部終わったら true。
        /// 例: 1 フレームに 4 種ずつなら、14 枚の手でも 4 フレームで終わる。
        /// </summary>
        public bool RiichiScanStep(int[] counts, int maxKinds)
        {
            EnsureInit();
            int done = 0;
            while (riichiScanKind < 34)
            {
                int k = riichiScanKind;
                if (counts[k] > 0)
                {
                    if (done >= maxKinds) return false;
                    counts[k]--;
                    // 暗槓の 4 枚も数える（待ちの牌をすべて自分で使っている空聴ではリーチできない。流局のテンパイの判定と同じ）
                    bool t = riichiMelds != null ? agari.IsTenpaiWithMelds(counts, riichiMelds) : agari.IsTenpai(counts);
                    counts[k]++;
                    if (t) { riichiDiscards[riichiCount] = k; riichiCount++; }
                    done++;
                }
                riichiScanKind++;
            }
            return true;
        }

        /// <summary>捨て牌のフリテン: 待ちのどれかを自分が捨てているか（鳴かれた牌も含めて渡す）。counts は 13-3n 枚。</summary>
        public bool IsDiscardFuriten(int[] counts, int[] discardKinds, int discardCount)
        {
            if (!agari.CalcWaits(counts)) return false;
            for (int w = 0; w < agari.waitCount; w++)
            {
                int k = agari.waitKinds[w];
                for (int i = 0; i < discardCount; i++) if (discardKinds[i] == k) return true;
            }
            return false;
        }

        /// <summary>
        /// フリテンか。sameTurnMissed は同巡の見逃し（自分のツモで解ける）、riichiMissed は立直後の見逃し（局の終わりまで）。
        /// 見逃しのフラグは対局を進める側が持つ: ロンできた（待ち＋役あり）のにしなかったら立てる。
        /// </summary>
        public bool IsFuriten(int[] counts, int[] discardKinds, int discardCount, bool sameTurnMissed, bool riichiMissed)
        {
            if (sameTurnMissed || riichiMissed) return true;
            return IsDiscardFuriten(counts, discardKinds, discardCount);
        }

        /// <summary>九種九牌か（配牌の 14 枚で、么九牌が 9 種以上）。</summary>
        public bool IsKyuushu(int[] counts)
        {
            int n = 0;
            for (int k = 0; k < 34; k++) if (counts[k] > 0 && agari.IsTerminalOrHonor(k)) n++;
            return n >= 9;
        }
    }
}
