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
    /// 卓のモード: 0 ふつうの卓・1 初心者卓（トビ無し・ヒント多め）。
    /// 決められるのは、インスタンスのオーナーが居ればその人、居なければ VRChat のマスター（マスターは VRChat が自動で付け替える）。
    /// 変えられるのは対局の前・終局の後だけ。対局のルールは、NetTable が始める時にこの値を対局の同期（sRules）にコピーする。
    /// </summary>
    [UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
    public class JtMode : UdonSharpBehaviour
    {
        public MjTable table;
        [UdonSynced] int sMode = 1;   // 既定は初心者卓
        [UdonSynced] int sLength = 0; // 局の数（MjGame.Len_*: 0 半荘・1 東風戦・2 一荘戦。既定は半荘）

        public float settleSec = 5f; // 入ってからこの秒数と、同期が落ち着くまでは、決める人を確かめない
        [System.NonSerialized] float startAt = -1f;

        [System.NonSerialized] bool settledShown;
        void Start() { startAt = Time.time; }
        void Update()
        {
            // 落ち着いた瞬間に 1 回だけ描き直す（「確認中…」を名前に替える）
            if (settledShown || !Settled()) return;
            settledShown = true;
            if (table != null) table.MarkDirty();
        }

        public const int Mode_Normal = 0, Mode_Beginner = 1;
        public int GetMode() { return sMode; }
        public int GetLength() { return sLength; }
        /// <summary>対局の同期にコピーする値（MjGame.ApplyRules）。bit 0 初心者卓・bit 1〜2 局の数。</summary>
        public int GetRules()
        {
            return (sMode == Mode_Beginner ? 1 : 0) | ((sLength & 3) << 1);
        }

        /// <summary>
        /// 同期が落ち着いたか。入った直後は、マスターやオーナーの情報が届く前に自分をマスターと取り違えることがある。
        /// 落ち着く前は、決める人を「確認中」として扱い、自分では決めない。
        /// </summary>
        public bool Settled()
        {
            if (startAt < 0f) return false;
            return Networking.IsNetworkSettled && Time.time - startAt >= settleSec;
        }

        /// <summary>今モードを決められる人（インスタンスのオーナー、居なければマスター）。</summary>
        public VRCPlayerApi Controller()
        {
            VRCPlayerApi[] ps = new VRCPlayerApi[VRCPlayerApi.GetPlayerCount()];
            VRCPlayerApi.GetPlayers(ps);
            VRCPlayerApi master = null;
            for (int i = 0; i < ps.Length; i++)
            {
                VRCPlayerApi p = ps[i];
                if (p == null || !p.IsValid()) continue;
                if (p.isInstanceOwner) return p;
                if (p.isMaster) master = p;
            }
            return master;
        }

        public bool LocalCanControl()
        {
            if (!Settled()) return false;
            VRCPlayerApi lp = Networking.LocalPlayer;
            VRCPlayerApi c = Controller();
            return lp != null && c != null && c.playerId == lp.playerId;
        }

        /// <summary>モードを ふつうの卓 ⇔ 初心者卓 で替える。</summary>
        public void Toggle() { SetMode((sMode + 1) % 2, sLength); }
        /// <summary>局の数を 半荘 → 東風戦 → 一荘戦 → 半荘 の順に替える。</summary>
        public void ToggleLength() { SetMode(sMode, (sLength + 1) % 3); }

        void SetMode(int m, int len)
        {
            if (!LocalCanControl()) return;
            if (table != null && table.Running()) return;
            VRCPlayerApi lp = Networking.LocalPlayer;
            if (!Networking.IsOwner(gameObject)) Networking.SetOwner(lp, gameObject);
            sMode = m;
            sLength = len;
            RequestSerialization();
            if (table != null) table.MarkDirty();
        }

        public override bool OnOwnershipRequest(VRCPlayerApi requestingPlayer, VRCPlayerApi requestedOwner)
        {
            VRCPlayerApi c = Controller();
            return c != null && requestedOwner != null && c.playerId == requestedOwner.playerId;
        }

        public override void OnDeserialization() { if (table != null) table.MarkDirty(); }
        public override void OnPlayerLeft(VRCPlayerApi player) { if (table != null) table.MarkDirty(); }
        public override void OnPlayerJoined(VRCPlayerApi player) { if (table != null) table.MarkDirty(); }
    }
}
