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
    /// 和了の形の判定（副露を除いた手）。4 面子 1 雀頭の全分解・七対子・国士無双。
    /// テンパイの判定と待ちの kind の一覧（34 種を足して試す）。
    /// 再帰は使わず、自前のスタックで深さ優先に分解する。
    /// 結果はこのコンポーネントのフィールド（decomp*・isChiitoi・isKokushi・waitKinds など）に入る。
    ///
    /// 速くするための枝刈り（Udon は .NET の 100 倍ほど遅いため）:
    /// - 色ごとの枚数の合計を 3 で割った余り: 通常の形なら、雀頭のある色だけが 2、ほかは 0。
    ///   字牌は 1 種ごとに 0・2・3 枚だけ（2 枚の種は雀頭で、全体で 1 つまで）。これで雀頭を探す範囲を絞る。
    /// - 分解の各深さで「一番小さい残りの牌」を、一つ浅い深さの位置から探す（前より小さい牌は残っていない）。
    /// - 待ちの計算では、上の条件を 1 枚足した場合について差分で見て、満たさない kind は分解しない。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MjAgari : UdonSharpBehaviour
    {
        public const int MeldSeq = 0;   // 順子（先頭の kind）
        public const int MeldTrip = 1;  // 刻子
        public const int MaxDecomp = 64;

        // ---- 分解の結果 ----
        [System.NonSerialized] public int decompCount;
        [System.NonSerialized] public int decompMeldN;     // 手の中の面子の数（=(枚数-2)/3）
        [System.NonSerialized] public int[] decompPair;     // [d]
        [System.NonSerialized] public int[] decompMeldType; // [d*4+i] MeldSeq / MeldTrip
        [System.NonSerialized] public int[] decompMeldKind; // [d*4+i]
        [System.NonSerialized] public bool isChiitoi;
        [System.NonSerialized] public bool isKokushi;

        // ---- 待ちの結果 ----
        [System.NonSerialized] public int waitCount;
        [System.NonSerialized] public int[] waitKinds;

        // ---- 作業用 ----
        [System.NonSerialized] public int[] work;
        [System.NonSerialized] public int[] stOpt;
        [System.NonSerialized] public int[] stKind;
        [System.NonSerialized] public int[] stType;
        [System.NonSerialized] public int[] stStart;
        [System.NonSerialized] public int[] zero34;
        [System.NonSerialized] public int pairLo;   // 雀頭を探す範囲（PrecheckNormal が決める）
        [System.NonSerialized] public int pairHi;
        [System.NonSerialized] public bool initialized;

        public void EnsureInit()
        {
            if (initialized) return;
            decompPair = new int[MaxDecomp];
            decompMeldType = new int[MaxDecomp * 4];
            decompMeldKind = new int[MaxDecomp * 4];
            waitKinds = new int[34];
            work = new int[34];
            stOpt = new int[5];
            stKind = new int[5];
            stType = new int[5];
            stStart = new int[6];
            zero34 = new int[34];
            initialized = true;
        }

        public bool IsTerminalOrHonor(int k)
        {
            if (k >= 27) return true;
            int n = k % 9;
            return n == 0 || n == 8;
        }

        public int CountTiles(int[] counts)
        {
            int s = 0;
            for (int i = 0; i < 34; i++) s += counts[i];
            return s;
        }

        /// <summary>
        /// counts（3n+2 枚）を分解する。結果は decomp* と isChiitoi・isKokushi。
        /// 和了の形なら true。七対子・国士は 14 枚（副露なし）のときだけ見る。
        /// </summary>
        public bool Decompose(int[] counts)
        {
            EnsureInit();
            decompCount = 0;
            isChiitoi = false;
            isKokushi = false;
            int total = CountTiles(counts);
            decompMeldN = 0;
            if (total % 3 != 2) return false;
            decompMeldN = (total - 2) / 3;
            if (PrecheckNormal(counts))
            {
                for (int i = 0; i < 34; i++) work[i] = counts[i];
                RunDecompose(false, decompMeldN);
            }
            if (total == 14)
            {
                isChiitoi = CheckChiitoi(counts);
                isKokushi = CheckKokushi(counts);
            }
            return decompCount > 0 || isChiitoi || isKokushi;
        }

        /// <summary>和了の形か（記録しないで速く見る）。counts は 3n+2 枚。</summary>
        public bool IsAgariShape(int[] counts)
        {
            EnsureInit();
            int total = CountTiles(counts);
            if (total % 3 != 2) return false;
            if (total == 14)
            {
                if (CheckChiitoi(counts)) return true;
                if (CheckKokushi(counts)) return true;
            }
            return IsNormalShape(counts, total);
        }

        /// <summary>4 面子 1 雀頭（副露の分を引いた数）の形か。total は counts の枚数（呼ぶ側が知っていれば数え直さない）。</summary>
        public bool IsNormalShape(int[] counts, int total)
        {
            EnsureInit();
            if (total % 3 != 2) return false;
            if (!PrecheckNormal(counts)) return false;
            // 色ごとに独立に見る（字牌は PrecheckNormal で 0・2・3 枚と分かっているので、そのまま面子か雀頭）
            for (int s = 0; s < 3; s++)
            {
                if (!SuitShape(counts, s, SuitSum(counts, s))) return false;
            }
            return true;
        }

        /// <summary>色 s（0 萬 1 筒 2 索）の枚数の合計。</summary>
        public int SuitSum(int[] c, int s)
        {
            int b = s * 9;
            return c[b] + c[b + 1] + c[b + 2] + c[b + 3] + c[b + 4] + c[b + 5] + c[b + 6] + c[b + 7] + c[b + 8];
        }

        /// <summary>
        /// 色 s の牌だけで「面子だけ」（合計が 3 の倍数）か「雀頭 1 つ＋面子」（余り 2）に分けられるか。余り 1 は false。
        /// 他の色・字牌は見ない。sum は SuitSum の値。
        /// </summary>
        public bool SuitShape(int[] c, int s, int sum)
        {
            int m = sum % 3;
            if (m == 1) return false;
            if (sum == 0) return true;
            int b = s * 9;
            int e = b + 8;
            for (int i = b; i <= e; i++) work[i] = c[i];
            if (m == 0) return SuitDfs(b, e, sum / 3);
            int need = (sum - 2) / 3;
            for (int p = b; p <= e; p++)
            {
                if (work[p] < 2) continue;
                work[p] -= 2;
                bool ok = SuitDfs(b, e, need);
                work[p] += 2;
                if (ok) return true;
            }
            return false;
        }

        // work[b..e]（1 色）を need 個の面子に分けられるか。work は元に戻して返す。
        private bool SuitDfs(int b, int e, int need)
        {
            if (need == 0) return true;
            int depth = 0;
            stOpt[0] = 0;
            stStart[0] = b;
            while (depth >= 0)
            {
                if (depth == need)
                {
                    for (int d = depth - 1; d >= 0; d--) UndoMeld(d);
                    return true;
                }
                int k = -1;
                for (int i = stStart[depth]; i <= e; i++) { if (work[i] > 0) { k = i; break; } }
                if (k >= 0 && stOpt[depth] == 0)
                {
                    if (work[k] >= 3)
                    {
                        work[k] -= 3;
                        stType[depth] = MeldTrip;
                        stKind[depth] = k;
                        depth++;
                        stOpt[depth] = 0;
                        stStart[depth] = k;
                        continue;
                    }
                    stOpt[depth] = 1;
                }
                if (k >= 0 && stOpt[depth] == 1)
                {
                    if (k + 2 <= e && work[k + 1] > 0 && work[k + 2] > 0)
                    {
                        work[k]--; work[k + 1]--; work[k + 2]--;
                        stType[depth] = MeldSeq;
                        stKind[depth] = k;
                        depth++;
                        stOpt[depth] = 0;
                        stStart[depth] = k;
                        continue;
                    }
                    stOpt[depth] = 2;
                }
                depth--;
                if (depth >= 0) { UndoMeld(depth); stOpt[depth]++; }
            }
            return false;
        }

        /// <summary>
        /// 通常の形になり得るかを 1 回の走査で見て、雀頭を探す範囲（pairLo..pairHi）を決める。
        /// 色の合計の余りが「1 色だけ 2・ほかは 0」、字牌は各 0・2・3 枚（2 枚は全体で雀頭の 1 つだけ）。
        /// </summary>
        public bool PrecheckNormal(int[] c)
        {
            int honorPair = -1;
            for (int k = 27; k < 34; k++)
            {
                int n = c[k];
                if (n == 1 || n == 4) return false;
                if (n == 2)
                {
                    if (honorPair >= 0) return false;
                    honorPair = k;
                }
            }
            int pairSuit = -1;
            for (int s = 0; s < 3; s++)
            {
                int b = s * 9;
                int sum = c[b] + c[b + 1] + c[b + 2] + c[b + 3] + c[b + 4] + c[b + 5] + c[b + 6] + c[b + 7] + c[b + 8];
                int m = sum % 3;
                if (m == 1) return false;
                if (m == 2)
                {
                    if (pairSuit >= 0 || honorPair >= 0) return false;
                    pairSuit = s;
                }
            }
            if (honorPair >= 0) { pairLo = honorPair; pairHi = honorPair; return true; }
            if (pairSuit < 0) return false;
            pairLo = pairSuit * 9;
            pairHi = pairLo + 8;
            return true;
        }

        // work[] を分解する（雀頭は pairLo..pairHi から）。stopAtFirst なら 1 つ見つけたら true を返し、記録しない。
        private bool RunDecompose(bool stopAtFirst, int need)
        {
            bool found = false;
            int lo = pairLo;
            int hi = pairHi;
            for (int p = lo; p <= hi; p++)
            {
                if (work[p] < 2) continue;
                work[p] -= 2;
                int depth = 0;
                stOpt[0] = 0;
                stStart[0] = 0;
                while (depth >= 0)
                {
                    if (depth == need)
                    {
                        if (stopAtFirst)
                        {
                            for (int d = depth - 1; d >= 0; d--) UndoMeld(d);
                            work[p] += 2;
                            return true;
                        }
                        found = true;
                        if (decompCount < MaxDecomp)
                        {
                            int b = decompCount * 4;
                            decompPair[decompCount] = p;
                            for (int i = 0; i < 4; i++)
                            {
                                if (i < need)
                                {
                                    decompMeldType[b + i] = stType[i];
                                    decompMeldKind[b + i] = stKind[i];
                                }
                                else
                                {
                                    decompMeldType[b + i] = -1;
                                    decompMeldKind[b + i] = -1;
                                }
                            }
                            decompCount++;
                        }
                        depth--;
                        if (depth >= 0) { UndoMeld(depth); stOpt[depth]++; }
                        continue;
                    }
                    // 一番小さい残りの牌（一つ浅い深さで取った牌より小さい物は残っていない）
                    int k = -1;
                    for (int i = stStart[depth]; i < 34; i++) { if (work[i] > 0) { k = i; break; } }
                    if (k < 0)
                    {
                        depth--;
                        if (depth >= 0) { UndoMeld(depth); stOpt[depth]++; }
                        continue;
                    }
                    if (stOpt[depth] == 0)
                    {
                        if (work[k] >= 3)
                        {
                            work[k] -= 3;
                            stType[depth] = MeldTrip;
                            stKind[depth] = k;
                            depth++;
                            stOpt[depth] = 0;
                            stStart[depth] = k;
                            continue;
                        }
                        stOpt[depth] = 1;
                    }
                    if (stOpt[depth] == 1)
                    {
                        if (k < 27 && k % 9 <= 6 && work[k + 1] > 0 && work[k + 2] > 0)
                        {
                            work[k]--; work[k + 1]--; work[k + 2]--;
                            stType[depth] = MeldSeq;
                            stKind[depth] = k;
                            depth++;
                            stOpt[depth] = 0;
                            stStart[depth] = k;
                            continue;
                        }
                        stOpt[depth] = 2;
                    }
                    // 選択肢が尽きた
                    depth--;
                    if (depth >= 0) { UndoMeld(depth); stOpt[depth]++; }
                }
                work[p] += 2;
            }
            return found;
        }

        private void UndoMeld(int d)
        {
            int k = stKind[d];
            if (stType[d] == MeldTrip) work[k] += 3;
            else { work[k]++; work[k + 1]++; work[k + 2]++; }
        }

        /// <summary>七対子の形か（14 枚・7 種がそれぞれ 2 枚。同じ牌 4 枚は 2 対子と数えない）。</summary>
        public bool CheckChiitoi(int[] counts)
        {
            int pairs = 0;
            for (int i = 0; i < 34; i++)
            {
                if (counts[i] == 2) pairs++;
                else if (counts[i] != 0) return false;
            }
            return pairs == 7;
        }

        /// <summary>国士無双の形か（14 枚）。</summary>
        public bool CheckKokushi(int[] counts)
        {
            bool hasPair = false;
            int total = 0;
            for (int i = 0; i < 34; i++)
            {
                int c = counts[i];
                total += c;
                if (IsTerminalOrHonor(i))
                {
                    if (c == 0) return false;
                    if (c == 2) { if (hasPair) return false; hasPair = true; }
                    else if (c > 2) return false;
                }
                else if (c != 0) return false;
            }
            return hasPair && total == 14;
        }

        /// <summary>
        /// 3n+1 枚の手の待ちを数える（34 種を 1 枚ずつ足して和了の形か試す）。
        /// 手に 4 枚ある kind は待ちに入れない（副露の分も外すなら CalcWaitsWithMelds）。
        /// 結果は waitKinds[0..waitCount-1]（kind の昇順）。テンパイなら true。
        /// counts は書き換えない（中で一時的に足して戻す）。
        /// </summary>
        public bool CalcWaits(int[] counts)
        {
            EnsureInit();
            return WaitsCore(counts, zero34, false);
        }

        /// <summary>
        /// CalcWaits と同じだが、自分の副露にある枚数（meldCounts[34]、MeldsToCounts で作る）も足して
        /// 4 枚になる kind を待ちに入れない（副露の 4 枚目を待つ空テンパイを外す）。
        /// </summary>
        public bool CalcWaitsWithMelds(int[] counts, int[] meldCounts)
        {
            EnsureInit();
            return WaitsCore(counts, meldCounts, false);
        }

        /// <summary>3n+1 枚でテンパイか（待ちを 1 つ見つけたら止める。waitKinds は途中までしか入らない）。</summary>
        public bool IsTenpai(int[] counts)
        {
            EnsureInit();
            return WaitsCore(counts, zero34, true);
        }

        /// <summary>IsTenpai と同じだが、副露の枚数も見る（流局のテンパイの判定はこちら）。</summary>
        public bool IsTenpaiWithMelds(int[] counts, int[] meldCounts)
        {
            EnsureInit();
            return WaitsCore(counts, meldCounts, true);
        }

        /// <summary>副露（種類 0 チー 1 ポン 2 明槓 3 暗槓 4 加槓・先頭の kind）から、kind ごとの枚数を dst[34] に作る。</summary>
        public void MeldsToCounts(int[] meldType, int[] meldKind, int meldCount, int[] dst)
        {
            for (int i = 0; i < 34; i++) dst[i] = 0;
            for (int m = 0; m < meldCount; m++)
            {
                int t = meldType[m];
                int k = meldKind[m];
                if (t == 0) { dst[k]++; dst[k + 1]++; dst[k + 2]++; }
                else if (t == 1) dst[k] += 3;
                else dst[k] += 4;
            }
        }

        // 待ちの本体。stopAtFirst なら 1 つ見つけたら true。
        private bool WaitsCore(int[] counts, int[] meldCounts, bool stopAtFirst)
        {
            waitCount = 0;
            // 1 回の走査で、色の合計・字牌の状態・七対子と国士の見込みを数える
            int s0 = 0, s1 = 0, s2 = 0;
            int hBad = 0, hPair = 0;
            int pairs = 0, singles = 0, others = 0;
            int yaoKinds = 0, nonYaoTiles = 0;
            for (int i = 0; i < 34; i++)
            {
                int n = counts[i];
                if (n == 0) continue;
                if (i < 9) s0 += n;
                else if (i < 18) s1 += n;
                else if (i < 27) s2 += n;
                else
                {
                    if (n == 1 || n == 4) hBad++;
                    else if (n == 2) hPair++;
                }
                if (n == 2) pairs++; else if (n == 1) singles++; else others++;
                if (IsTerminalOrHonor(i)) yaoKinds++; else nonYaoTiles += n;
            }
            int total = s0 + s1 + s2;
            for (int i = 27; i < 34; i++) total += counts[i];
            if (total % 3 != 1) return false;
            bool chiiPossible = total == 13 && pairs == 6 && singles == 1 && others == 0;
            bool kokuPossible = total == 13 && nonYaoTiles == 0 && yaoKinds >= 12;
            int m0 = s0 % 3, m1 = s1 % 3, m2 = s2 % 3;
            // 今の 3n+1 枚で、色ごとに分けられるか（余り 1 の色は false。待ちの牌はその色に入る）
            bool ok0 = SuitShape(counts, 0, s0);
            bool ok1 = SuitShape(counts, 1, s1);
            bool ok2 = SuitShape(counts, 2, s2);

            for (int k = 0; k < 34; k++)
            {
                int c = counts[k];
                if (c + meldCounts[k] >= 4) continue;
                bool ok = false;
                // 通常の形の見込み（1 枚足した後の余り・字牌の状態を差分で見る）
                bool quick;
                if (k < 27)
                {
                    int a0 = m0, a1 = m1, a2 = m2;
                    if (k < 9) a0 = (a0 + 1) % 3; else if (k < 18) a1 = (a1 + 1) % 3; else a2 = (a2 + 1) % 3;
                    int twos = hPair;
                    if (a0 == 2) twos++;
                    if (a1 == 2) twos++;
                    if (a2 == 2) twos++;
                    quick = hBad == 0 && a0 != 1 && a1 != 1 && a2 != 1 && twos == 1;
                    // 孤立した数牌（同じ牌も ±2 の範囲も手に無い）は待ちにならない
                    if (quick && c == 0)
                    {
                        int r = k % 9;
                        int b = k - r;
                        int lo = r - 2; if (lo < 0) lo = 0;
                        int hi = r + 2; if (hi > 8) hi = 8;
                        bool near = false;
                        for (int i = lo; i <= hi; i++) if (counts[b + i] > 0) { near = true; break; }
                        if (!near) quick = false;
                    }
                }
                else
                {
                    int bad = hBad;
                    int hp = hPair;
                    if (c == 1) bad--; else if (c == 2) hp--;
                    int c2 = c + 1;
                    if (c2 == 1 || c2 == 4) bad++; else if (c2 == 2) hp++;
                    int twos = hp;
                    if (m0 == 2) twos++;
                    if (m1 == 2) twos++;
                    if (m2 == 2) twos++;
                    quick = bad == 0 && m0 != 1 && m1 != 1 && m2 != 1 && twos == 1;
                }
                if (quick)
                {
                    // 足した牌の色だけを分け直し、ほかの色は最初に見た結果を使う
                    if (k < 27)
                    {
                        int s = k / 9;
                        bool restOk = (s == 0 || ok0) && (s == 1 || ok1) && (s == 2 || ok2);
                        if (restOk)
                        {
                            int sum = s == 0 ? s0 : (s == 1 ? s1 : s2);
                            counts[k]++;
                            ok = SuitShape(counts, s, sum + 1);
                            counts[k]--;
                        }
                    }
                    else ok = ok0 && ok1 && ok2;
                }
                // 七対子: 6 対子＋1 枚で、その 1 枚の kind が待ち
                if (!ok && chiiPossible && c == 1) ok = true;
                if (!ok && kokuPossible && IsTerminalOrHonor(k))
                {
                    counts[k]++;
                    ok = CheckKokushi(counts);
                    counts[k]--;
                }
                if (ok)
                {
                    waitKinds[waitCount] = k;
                    waitCount++;
                    if (stopAtFirst) return true;
                }
            }
            return waitCount > 0;
        }

        /// <summary>3n+1 枚の手に kind を足すと和了の形になるか（待ちか）。</summary>
        public bool IsWait(int[] counts, int kind)
        {
            EnsureInit();
            if (counts[kind] >= 4) return false;
            counts[kind]++;
            bool ok = IsAgariShape(counts);
            counts[kind]--;
            return ok;
        }
    }
}
