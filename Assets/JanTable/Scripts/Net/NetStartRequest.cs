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
    /// 「始める」のリクエスト（1 つ置く）。卓の Owner（NetTable の Owner）でない人が始めたいときに書く。押した人がこのオブジェクトの Owner になる。
    /// 卓の Owner は毎フレームこれを見て、新しいリクエスト（通し番号が卓の「受け取った番号」より大きい）なら始める（人が足りなければ始めない）。
    /// ネットワークのイベントと違い、卓の Owner が替わってもリクエストは残る（新しい卓の Owner が読む）。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class NetStartRequest : UdonSharpBehaviour
    {
        public JtNetApi api;

        [UdonSynced] int sSerial = 0;     // リクエストの通し番号
        [UdonSynced] int sAfterGame = 0;  // どの対局の後のリクエストか（卓の対局の番号）。違えば古いリクエストとして捨てる

        public int GetSerial() { return sSerial; }
        public int GetAfterGame() { return sAfterGame; }

        /// <summary>リクエストを書く（卓の RequestStart から呼ぶ）。</summary>
        public void Submit(int serial, int afterGame)
        {
            api.TakeOwner(this);
            sSerial = serial;
            sAfterGame = afterGame;
            RequestSerialization();
        }
    }
}
