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
    /// 「始める」の頼み（1 つ置く）。進行役でない人が始めたいときに書く。押した人が Owner になる。
    /// 進行役は毎フレームこれを見て、新しい頼み（通し番号が卓の「受け取った番号」より大きい）なら始める（人が足りなければ始めない）。
    /// ネットワークのイベントと違い、進行役が替わっても頼みは残る（新しい進行役が読む）。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class NetStartRequest : UdonSharpBehaviour
    {
        public JtNetApi api;

        [UdonSynced] int sSerial = 0;     // 頼みの通し番号
        [UdonSynced] int sAfterGame = 0;  // どの対局の後の頼みか（卓の対局の番号）。違えば古い頼みとして捨てる

        public int GetSerial() { return sSerial; }
        public int GetAfterGame() { return sAfterGame; }

        /// <summary>頼みを書く（卓の RequestStart から呼ぶ）。</summary>
        public void Submit(int serial, int afterGame)
        {
            api.TakeOwner(this);
            sSerial = serial;
            sAfterGame = afterGame;
            RequestSerialization();
        }
    }
}
