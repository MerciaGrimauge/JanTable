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
    /// 人の操作を受けるクラス。パネルのボタンはすべてここを通す。
    /// 同期（Scripts/Net の NetTable）があれば、席の同期用のオブジェクトに書いて卓の Owner（NetTable の Owner）がキューに足す。
    /// 無ければローカルの MjGame.SubmitAction に直接渡す。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MjTableInput : UdonSharpBehaviour
    {
        public MjGame game;
        public MjTable table;
        public NetTable net;   // 同期（無ければ MjGame.SubmitAction に直接渡す）

        [System.NonSerialized] public int submitCount;
        [System.NonSerialized] public int rejectCount;

        /// <summary>席 seat の操作（MjGame.A_*）を出す。受け付けられたら true。</summary>
        public bool Submit(int seat, int type, int arg)
        {
            // 同期があれば、席の同期用のオブジェクトに書いて卓の Owner に送る（true は「送った」。受け付けはキューに入ってから分かる）
            bool ok = net != null ? net.Submit(seat, type, arg) : game.SubmitAction(seat, type, arg);
            if (ok) submitCount++;
            else rejectCount++;
            if (table != null) table.MarkDirty();
            return ok;
        }
    }
}
