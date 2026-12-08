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

// Unity・UdonSharp の型の最小限の代わり（.NET でルールの処理を動かすため）
namespace UdonSharp
{
    public class UdonSharpBehaviour { }
    public enum BehaviourSyncMode { None, Manual, Continuous, NoVariableSync }
    public class UdonBehaviourSyncModeAttribute : System.Attribute { public UdonBehaviourSyncModeAttribute(BehaviourSyncMode m) { } }
    public class RecursiveMethodAttribute : System.Attribute { }
}
namespace UnityEngine
{
    public static class Debug { public static void Log(object o) { System.Console.WriteLine(o); } }
}
