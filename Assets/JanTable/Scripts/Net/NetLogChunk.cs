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
    /// ログの、埋まった 1 チャンク（NetTable.ChunkSize 件）を持つ同期オブジェクト。一度書いたら、その対局の間は変えない。
    /// 書くのは卓の Owner（欠けていれば、その分を再生済みの他のクライアントが書き直す）。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class NetLogChunk : UdonSharpBehaviour
    {
        public NetTable table;

        [UdonSynced] int cGameNo = 0;
        [UdonSynced] int cIndex = -1;
        [UdonSynced] int[] cData = new int[NetTable.ChunkSize];

        /// <summary>その対局のその番号のチャンクを持っているか。</summary>
        public bool Has(int gameNo, int index)
        {
            return gameNo > 0 && cGameNo == gameNo && cIndex == index && cData != null && cData.Length >= NetTable.ChunkSize;
        }

        public int Get(int i)
        {
            return cData[i];
        }

        public int GetGameNo() { return cGameNo; }
        public int GetIndex() { return cIndex; }

        /// <summary>書く（呼ぶ前に Owner になっておく）。src の先頭 ChunkSize 件を写す。</summary>
        public void Write(int gameNo, int index, int[] src)
        {
            if (cData == null || cData.Length != NetTable.ChunkSize) cData = new int[NetTable.ChunkSize];
            for (int i = 0; i < NetTable.ChunkSize; i++) cData[i] = src[i];
            cGameNo = gameNo;
            cIndex = index;
            RequestSerialization();
        }

        /// <summary>今の中身をもう一度送る（呼ぶ前に Owner になっておく）。届かなかった人がいるとき。</summary>
        public void Resend()
        {
            RequestSerialization();
        }

        public override void OnDeserialization()
        {
            if (table != null) table.OnChunkArrived(this);
        }
    }
}
