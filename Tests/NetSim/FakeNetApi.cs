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

// Scripts/Net/JtNetApi.cs のフェイク（同じ名前・同じメソッド）。シミュレーターの World の 1 クライアントとして答える。
using UdonSharp;

namespace JanTable
{
    public class JtNetApi : UdonSharpBehaviour
    {
        public NetSimWorld world;
        public NetSimClient client;

        public int LocalId() { return client.pid; }
        public bool NetworkSettled() { return true; }
        public bool IsOwner(UdonSharpBehaviour b) { return world.OwnerOf(world.ObjId(b)) == client.pid; }
        public int OwnerId(UdonSharpBehaviour b) { return world.OwnerOf(world.ObjId(b)); }
        public void TakeOwner(UdonSharpBehaviour b) { world.SetOwner(world.ObjId(b), client.pid); }
        public bool PlayerExists(int id) { return world.PlayerExists(id); }
        public void SendToOwner(UdonSharpBehaviour b, string method) { world.SendEvent(client, world.ObjId(b), method); }
        public float Now() { return (float)world.now; }
        public float RealMs() { return (float)(world.now * 1000.0); }
        public int ServerMs() { return (int)(world.now * 1000.0) + world.serverMsBase; } // 全員で同じ時計
        public int RandomSeed() { return world.rng.Next(1, 2000000000); }
    }
}
