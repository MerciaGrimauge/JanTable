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

// Unity・UdonSharp・VRC の型の最小限のスタブ（.NET で Rules・Game・Net を動かすため）。
// RequestSerialization はシミュレーターの World へ知らせる。OnDeserialization は World が呼ぶ。
namespace UdonSharp
{
    public class UdonSharpBehaviour
    {
        public System.Action __onRequestSerialization;
        public void RequestSerialization() { if (__onRequestSerialization != null) __onRequestSerialization(); }
        public virtual void OnDeserialization() { }
        public virtual void OnPostSerialization(VRC.Udon.Common.SerializationResult result) { }
    }
    public enum BehaviourSyncMode { None, Manual, Continuous, NoVariableSync }
    public class UdonBehaviourSyncModeAttribute : System.Attribute { public UdonBehaviourSyncModeAttribute(BehaviourSyncMode m) { } }
    public class RecursiveMethodAttribute : System.Attribute { }
    [System.AttributeUsage(System.AttributeTargets.Field)]
    public class UdonSyncedAttribute : System.Attribute { }
}
namespace VRC.Udon.Common
{
    public struct SerializationResult { public bool success; public int byteCount; }
}
namespace JanTable
{
    // NetTable.mode の型（本物は Scripts/Table/JtMode.cs。Table はここでリンクしない）。
    // コンパイルのための宣言だけで、シミュレーターでは作らない（NetTable.mode は null のまま＝defaultRules を使う）。呼ばれたら例外にする。
    public class JtMode : UdonSharp.UdonSharpBehaviour
    {
        public int GetRules() { throw new System.InvalidOperationException("JtMode は模擬では使わない（NetTable.mode は null のはず）"); }
    }
}
namespace UnityEngine
{
    public static class Debug
    {
        public static bool verbose = false;
        public static int count = 0;
        public static void Log(object o) { count++; if (verbose) System.Console.WriteLine("    [log] " + o); }
    }
}
