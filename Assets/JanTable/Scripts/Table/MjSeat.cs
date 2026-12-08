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
using VRC.SDKBase;

namespace JanTable
{
    /// <summary>
    /// 椅子 1 脚。押すと座る（同じ GameObject の VRCStation）。座ったら MjTable にその席を知らせる。
    /// 対局中は、自分の席か、抜けた人の空いた席にだけ座れる（席の入れ替えは半荘の間だけ）。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class MjSeat : UdonSharpBehaviour
    {
        public int seat;
        public MjTable table;
        public VRCStation station;

        public override void Interact()
        {
            if (!table.CanSit(seat)) return;
            VRCPlayerApi lp = Networking.LocalPlayer;
            if (lp == null) return;
            station.UseStation(lp);
        }

        public override void OnStationEntered(VRCPlayerApi player)
        {
            if (player != null && player.isLocal) table.OnLocalSit(seat);
        }

        public override void OnStationExited(VRCPlayerApi player)
        {
            if (player != null && player.isLocal) table.OnLocalStand(seat);
        }
    }
}
