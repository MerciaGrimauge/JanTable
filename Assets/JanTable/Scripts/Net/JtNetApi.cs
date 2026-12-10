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
using VRC.Udon.Common.Interfaces;

namespace JanTable
{
    /// <summary>
    /// VRChat のネットワークの API の薄いラッパー。Net の他のスクリプトは、Networking・VRCPlayerApi・Time を直接使わず、これを通す。
    /// .NET のシミュレーター（Tests/NetSim）では、同じ名前と同じメソッドのスタブに差し替えて、Net の .cs をそのままコンパイルする。
    /// このファイルだけは .NET のシミュレーターに入れない。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class JtNetApi : UdonSharpBehaviour
    {
        /// <summary>自分のプレイヤーの番号（取れなければ 0）。</summary>
        public int LocalId()
        {
            VRCPlayerApi p = Networking.LocalPlayer;
            return Utilities.IsValid(p) ? p.playerId : 0;
        }

        /// <summary>
        /// 同期が落ち着いたか。入った直後は、マスターや Owner の情報が届く前に自分をマスター・Owner と取り違えることがある。
        /// 落ち着く前は Owner の処理をしない。
        /// </summary>
        public bool NetworkSettled() { return Networking.IsNetworkSettled; }

        public bool IsOwner(UdonSharpBehaviour b)
        {
            return Networking.IsOwner(b.gameObject);
        }

        /// <summary>そのオブジェクトの Owner のプレイヤーの番号（取れなければ 0）。</summary>
        public int OwnerId(UdonSharpBehaviour b)
        {
            VRCPlayerApi p = Networking.GetOwner(b.gameObject);
            return Utilities.IsValid(p) ? p.playerId : 0;
        }

        /// <summary>自分を Owner にする（もう Owner なら何もしない）。</summary>
        public void TakeOwner(UdonSharpBehaviour b)
        {
            VRCPlayerApi p = Networking.LocalPlayer;
            if (!Utilities.IsValid(p)) return;
            if (!Networking.IsOwner(b.gameObject)) Networking.SetOwner(p, b.gameObject);
        }

        /// <summary>その番号のプレイヤーがインスタンスに居るか。</summary>
        public bool PlayerExists(int id)
        {
            if (id <= 0) return false;
            return Utilities.IsValid(VRCPlayerApi.GetPlayerById(id));
        }

        /// <summary>そのオブジェクトの Owner のクライアントで、引数なしの public メソッドを呼ぶ（届かないこともある）。</summary>
        public void SendToOwner(UdonSharpBehaviour b, string method)
        {
            b.SendCustomNetworkEvent(NetworkEventTarget.Owner, method);
        }

        /// <summary>秒（ゲームの時間）。</summary>
        public float Now()
        {
            return Time.time;
        }

        /// <summary>ミリ秒（実時間。1 フレームの重さの制限に使う）。</summary>
        public float RealMs()
        {
            return Time.realtimeSinceStartup * 1000f;
        }

        /// <summary>サーバーの時刻（ミリ秒。全員で同じ時計。時間切れに使う）。</summary>
        public int ServerMs()
        {
            return Networking.GetServerTimeInMilliseconds();
        }

        /// <summary>対局のシード。</summary>
        public int RandomSeed()
        {
            return Random.Range(1, 2000000000);
        }
    }
}
