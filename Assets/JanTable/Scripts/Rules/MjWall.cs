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
    /// 山（136 枚）。シードからシャッフルし、王牌 14 枚・ドラ表示牌・嶺上牌を管理する。
    /// 並び: tiles[0..] がツモ山の先頭。tiles[122..135] が王牌（14 枚）。
    /// 王牌の中: +0〜+3 嶺上牌、+4,+6,+8,+10,+12 ドラ表示牌、+5,+7,+9,+11,+13 裏ドラ表示牌。
    /// カンのたびにツモ山の末尾が 1 枚減る（王牌を 14 枚に保つ扱い）。
    /// Unity の API は使わない（Debug.Log も使わない）。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MjWall : UdonSharpBehaviour
    {
        public const int TileTotal = 136;
        public const int DeadWallSize = 14;
        public const int DeadStart = 122;

        [System.NonSerialized] public int[] tiles;
        [System.NonSerialized] public int drawPos;
        [System.NonSerialized] public int kanCount;
        [System.NonSerialized] public int rinshanUsed;
        [System.NonSerialized] public int doraRevealed;
        [System.NonSerialized] public int rngState;

        /// <summary>シードから山を作る。同じシードなら同じ並び（シードは負でもよい）。</summary>
        public void Init(int seed)
        {
            tiles = new int[TileTotal];
            for (int i = 0; i < TileTotal; i++) tiles[i] = i;
            rngState = seed;
            if (rngState == 0) rngState = 0x2545F491;
            // Fisher-Yates
            for (int i = TileTotal - 1; i > 0; i--)
            {
                int r = NextRandom();
                int j = r % (i + 1);
                int t = tiles[i];
                tiles[i] = tiles[j];
                tiles[j] = t;
            }
            drawPos = 0;
            kanCount = 0;
            rinshanUsed = 0;
            doraRevealed = 1;
        }

        /// <summary>
        /// xorshift32 を int だけで回す（UdonSharp の uint へのキャストは負の値で例外になり得るので避ける）。
        /// 論理右シフトは「算術右シフト＋上位ビットの消去」で書く。返す値は 0 以上。
        /// </summary>
        public int NextRandom()
        {
            int x = rngState;
            x ^= x << 13;
            x ^= (x >> 17) & 0x7FFF;
            x ^= x << 5;
            rngState = x;
            return x & 0x7FFFFFFF;
        }

        /// <summary>ツモ山の残り枚数（海底までに引ける枚数）。</summary>
        public int Remaining()
        {
            return (DeadStart - kanCount) - drawPos;
        }

        /// <summary>ツモ山から 1 枚引く（牌の id）。残りが無ければ -1。</summary>
        public int Draw()
        {
            if (Remaining() <= 0) return -1;
            int t = tiles[drawPos];
            drawPos++;
            return t;
        }

        /// <summary>嶺上牌を 1 枚引く（カンの後）。カンの回数が増え、ツモ山の末尾が 1 枚減る。4 回目より後は -1。
        /// カンドラは別に RevealKanDora を呼ぶ（暗槓はすぐ・明槓と加槓は打牌の後、など対局を進める側で決める）。</summary>
        public int DrawRinshan()
        {
            if (rinshanUsed >= 4) return -1;
            int t = tiles[DeadStart + rinshanUsed];
            rinshanUsed++;
            kanCount++;
            return t;
        }

        /// <summary>まだカンできるか（嶺上牌が残り、ツモ山に 1 枚以上ある）。4 人で合わせて 4 回まで。</summary>
        public bool CanKan()
        {
            return rinshanUsed < 4 && Remaining() > 0;
        }

        /// <summary>カンドラを 1 枚めくる。めくった後の枚数を返す（最大 5）。</summary>
        public int RevealKanDora()
        {
            if (doraRevealed < 5) doraRevealed++;
            return doraRevealed;
        }

        /// <summary>i 枚目のドラ表示牌（id）。i は 0 から doraRevealed-1。</summary>
        public int GetDoraIndicator(int i)
        {
            return tiles[DeadStart + 4 + i * 2];
        }

        /// <summary>i 枚目の裏ドラ表示牌（id）。</summary>
        public int GetUraIndicator(int i)
        {
            return tiles[DeadStart + 5 + i * 2];
        }

        /// <summary>表示牌の kind から、ドラの kind を返す。</summary>
        public int DoraFromIndicator(int indicatorKind)
        {
            if (indicatorKind < 27)
            {
                int suit = indicatorKind / 9;
                int n = indicatorKind % 9;
                return suit * 9 + (n + 1) % 9;
            }
            if (indicatorKind < 31) return 27 + (indicatorKind - 27 + 1) % 4;
            return 31 + (indicatorKind - 31 + 1) % 3;
        }
    }
}
