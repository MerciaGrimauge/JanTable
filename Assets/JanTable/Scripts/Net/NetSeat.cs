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
    /// 席 1 つの同期オブジェクト（4 つ置く）。座った人が Owner。
    /// 同期する変数: 座っている人の番号・その人の最後の操作（対局の番号・通し番号・種類・引数・手番のキー）・バージョン番号。
    /// 操作は卓の Owner（NetTable の Owner）が読んで、検証してログに足す。通し番号が「卓の Owner が受け取った番号」より大きい物だけが新しい操作。
    /// バージョン番号: 書くたびに 1 増やす。前の Owner の古い状態が後から届いても（Owner が替わった直後など）、バージョン番号が小さければ捨てる。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class NetSeat : UdonSharpBehaviour
    {
        public NetTable table;
        public JtNetApi api;
        public int seatIndex;

        // 同期する変数（届いたら下の「受け付けた値」へ写す。読むのは受け付けた値）
        [UdonSynced] int sOccupant = 0; // 座っている人のプレイヤーの番号（0 は空き）
        [UdonSynced] int sGameNo = 0;   // 操作の対局の番号
        [UdonSynced] int sSeq = 0;      // 操作の通し番号（対局ごとに 1 から）
        [UdonSynced] int sType = 0;
        [UdonSynced] int sArg = 0;
        [UdonSynced] int sKey = -1;     // どの手番への操作か（卓の GetWaitKey。時間切れの後に遅れて届いた操作を、次の手番に当てないため）
        [UdonSynced] int sVer = 0;      // バージョン番号

        // 受け付けた値
        int aOccupant = 0;
        int aGameNo = 0;
        int aSeq = 0;
        int aType = 0;
        int aArg = 0;
        int aKey = -1;
        int aVer = -1;

        [System.NonSerialized] bool known;

        public int GetOccupant() { return aOccupant; }
        public int GetGameNo() { return aGameNo; }
        public int GetSeq() { return aSeq; }
        public int GetActType() { return aType; }
        public int GetActArg() { return aArg; }
        public int GetActKey() { return aKey; }

        /// <summary>この席の状態を一度でも受け取ったか（受け取る前の「空き」を、人が立ったと取り違えないため）。</summary>
        public bool IsKnown()
        {
            return known || api.IsOwner(this);
        }

        /// <summary>座っている人が居て、インスタンスに居て、このオブジェクトの Owner でもあるか。</summary>
        public bool OccupantValid()
        {
            if (aOccupant <= 0) return false;
            if (!api.PlayerExists(aOccupant)) return false;
            return api.OwnerId(this) == aOccupant;
        }

        /// <summary>
        /// 自分が座る。対局中は、立った自分の席に座り直すときと、抜けた人の空いた席に座るときだけ（NetTable.CanTakeSeat）。
        /// 他の人が座っている（居る）なら false。別の席に座っていたら、そちらを立つ。
        /// </summary>
        public bool Sit()
        {
            if (table == null || (!table.CanChangeSeats() && !table.CanTakeSeat(seatIndex))) return false;
            // 対局中は、席の状態を受け取るまで座らない（受け取る前に座ると、バージョン番号が古い物より小さくなり、卓の Owner に捨てられる）。
            // 対局中の席は 4 席とも一度は人が座って送っているので、後から来た人にも状態が届く。
            // 対局の前は待たない（一度も送っていない席は、受け取る物が無いため）。入った直後の同期が落ち着く前は、卓の状態も分からないので座らない
            if (!api.NetworkSettled()) return false;
            if (!table.CanChangeSeats() && !IsKnown()) return false;
            int me = api.LocalId();
            if (me <= 0) return false;
            if (aOccupant == me && api.IsOwner(this)) return true;
            if (OccupantValid() && aOccupant != me) return false;
            table.StandOtherSeats(seatIndex);
            api.TakeOwner(this);
            aOccupant = me;
            known = true;
            Send();
            return true;
        }

        /// <summary>自分が立つ。対局中なら、少し待ってから卓の Owner がこの席を「抜けた席」にし、既定の操作で進める。</summary>
        public bool Stand()
        {
            if (aOccupant != api.LocalId() || !api.IsOwner(this)) return false;
            aOccupant = 0;
            Send();
            return true;
        }

        /// <summary>自分が座っていて Owner か。</summary>
        public bool IsMine()
        {
            int me = api.LocalId();
            return me > 0 && aOccupant == me && api.IsOwner(this);
        }

        /// <summary>送った操作を、卓の Owner がまだ受け取っていないか。</summary>
        public bool HasPending()
        {
            if (table == null) return false;
            return aGameNo == table.GetGameNo() && aSeq > table.GetSeatSeq(seatIndex);
        }

        /// <summary>
        /// 自分の操作を送る（表示側の入力（MjTableInput）から NetTable.Submit 経由で呼ぶ）。
        /// 今その席の手番で、前の操作を卓の Owner が受け取り済みのときだけ送る。送ったら true（受け付けられたかは、ログに入ってから分かる）。
        /// </summary>
        public bool SubmitLocal(int type, int arg)
        {
            if (!IsMine()) return false;
            if (!table.CanLocalSubmit(seatIndex)) return false;
            if (HasPending()) return false;
            aGameNo = table.GetGameNo();
            aSeq = table.GetSeatSeq(seatIndex) + 1;
            aType = type;
            aArg = arg;
            aKey = table.GetWaitKey(seatIndex);
            Send();
            return true;
        }

        /// <summary>「次の局へ」のリクエストを送る（NetTable.RequestProceed から呼ぶ）。key は自分のログの件数（局の結果の後に何も積まれていないことの印）。</summary>
        public bool RequestProceedLocal(int key)
        {
            if (!IsMine()) return false;
            if (HasPending()) return false;
            aGameNo = table.GetGameNo();
            aSeq = table.GetSeatSeq(seatIndex) + 1;
            aType = MjGame.A_Proceed;
            aArg = 0;
            aKey = key;
            Send();
            return true;
        }

        void Send()
        {
            aVer = aVer + 1;
            sOccupant = aOccupant;
            sGameNo = aGameNo;
            sSeq = aSeq;
            sType = aType;
            sArg = aArg;
            sKey = aKey;
            sVer = aVer;
            RequestSerialization();
        }

        public override void OnDeserialization()
        {
            known = true;
            if (sVer < aVer) return; // 古い状態（前の Owner の遅れて届いた物）
            aOccupant = sOccupant;
            aGameNo = sGameNo;
            aSeq = sSeq;
            aType = sType;
            aArg = sArg;
            aKey = sKey;
            aVer = sVer;
        }
    }
}
